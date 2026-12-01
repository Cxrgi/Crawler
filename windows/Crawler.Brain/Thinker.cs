namespace Crawler.Brain;

/// <summary>
/// Denkt im Hintergrund: lädt das Sprachmodell (direkt aus der EXE eingeblendet), nimmt
/// Anfragen entgegen (die neueste gewinnt) und meldet fertige Sätze zurück. Läuft mit
/// niedriger Priorität auf der Hälfte der Prozessorkerne.
/// </summary>
public sealed class Thinker : IDisposable
{
    readonly string system;
    readonly Func<(string path, long offset, long length)?> locate;
    readonly Func<(string path, long offset, long length)?> locateEyes;
    readonly Thread thread;
    readonly AutoResetEvent signal = new(false);
    readonly object gate = new();
    (object tag, string user, Func<string, string> accept, Func<byte[]> look)? pending;
    volatile bool stop;
    bool hasPending;
    Model model;
    Gguf gguf, eyesFile;
    Eyes eyes;
    readonly Random rnd = new();

    public volatile bool Ready;
    /// <summary>Die Augen (Bildmodell) sind geladen: Request mit Bild ist möglich.</summary>
    public volatile bool CanSee;
    public volatile string Status = "lädt …";
    public volatile string EyesStatus = "–";
    /// <summary>Seitenlänge des Bildes, das die Augen erwarten (quadratisch, RGB).</summary>
    public const int ImageSize = 896;
    public double LastSeconds;
    public event Action<object, string> Done;

    public Thinker(string system, Func<(string, long, long)?> locate, Func<(string, long, long)?> locateEyes = null)
    {
        this.system = system;
        this.locate = locate;
        this.locateEyes = locateEyes;
        thread = new Thread(Loop) { IsBackground = true, Name = "crawler-think", Priority = ThreadPriority.BelowNormal };
        thread.Start();
    }

    /// <summary>Neue Anfrage. Eine noch wartende ältere wird ersetzt.</summary>
    /// <param name="look">Liefert bei Bedarf ein Bildschirmfoto (ImageSize², RGB) – dann schaut das Modell hin.</param>
    public bool Request(object tag, string user, Func<string, string> accept = null, Func<byte[]> look = null)
    {
        if (!Ready || look != null && !CanSee) return false;
        lock (gate)
        {
            pending = (tag, user, accept, look);
            hasPending = true;
        }
        signal.Set();
        return true;
    }

    void Loop()
    {
        try
        {
            if (!Kernels.Fast)
            {
                Status = "aus (Prozessor ohne AVX2 – feste Sprüche)";
                return;
            }
            var where = locate();
            if (where == null)
            {
                Status = "kein Modell gefunden – feste Sprüche";
                return;
            }
            var (path, off, len) = where.Value;
            var eyesAt = locateEyes?.Invoke();
            gguf = new Gguf(path, off, len);
            // mit Augen braucht der Kontext Platz für 256 Bild-Token
            model = new Model(gguf, eyesAt != null ? 1024 : 640, Math.Max(1, Environment.ProcessorCount - 1));
            // Systemtext einmal vorrechnen (und dabei das Modell in den Speicher holen)
            var t0 = DateTime.Now;
            model.Generate(model.Chat(system, "Was gerade passiert: Nichts.\nDein Gedanke:"), 1, 0, 1, rnd, () => stop);
            Status = $"bereit ({gguf.MetaStr("general.name")}, Start {(DateTime.Now - t0).TotalSeconds:0} s)";
            Ready = true;
            if (eyesAt == null) EyesStatus = "keine Augen-Datei neben der EXE";
            else if (model.Arch != "gemma3") EyesStatus = "passen nicht zum Sprachmodell";
            else
                try
                {
                    var (ep, eo, el) = eyesAt.Value;
                    EyesStatus = "lädt …";
                    eyesFile = new Gguf(ep, eo, el);
                    eyes = new Eyes(eyesFile, model.Pool);
                    if (eyes.OutDim != model.Dim) throw new InvalidDataException("Augen passen nicht zum Sprachmodell");
                    EyesStatus = "bereit";
                    CanSee = true;
                }
                catch (Exception e)
                {
                    EyesStatus = "Fehler: " + e.Message;
                    eyes = null;
                    eyesFile?.Dispose();
                    eyesFile = null;
                }
        }
        catch (Exception e)
        {
            Status = "Fehler: " + e.Message;
            return;
        }
        while (!stop)
        {
            signal.WaitOne();
            (object tag, string user, Func<string, string> accept, Func<byte[]> look)? job;
            lock (gate)
            {
                job = pending;
                pending = null;
                hasPending = false;
            }
            if (stop || job == null) continue;
            string text = null;
            try
            {
                var t0 = DateTime.Now;
                var prompt = model.Chat(system, job.Value.user);
                // Hinschauen in zwei Schritten im selben Gespräch: erst nüchtern beschreiben, was auf dem
                // Foto ist, dann daraus wie gewohnt einen Gedanken machen (so bleibt sie beim Bild und im Ton).
                int mark = -1;
                string follow = null;
                if (job.Value.look != null)
                {
                    var seen = Describe(job.Value.look, out mark);
                    // zweite Runde: Persona + Steckbrief (das Beschreiben selbst lief ohne Persona – so bleibt es genauer)
                    if (seen != null)
                        follow = seen + "<end_of_turn>\n<start_of_turn>user\n" + system + "\n\nWas du auf dem Bildschirm siehst: " + seen + "\n"
                            + job.Value.user + "<end_of_turn>\n<start_of_turn>model\n";
                }
                if (job.Value.look != null && follow == null) text = null;
                // passt die Antwort nicht (Wiederholung, Thema verfehlt): einmal neu würfeln
                else foreach (float temp in new[] { 0.9f, 1.1f })
                {
                    var raw = follow != null
                        ? model.Extend(mark, follow, 36, temp, 0.92f, rnd, cancel: () => stop, stopAt: s => s.Contains('\n'))
                        : model.Generate(prompt, 36, temp, 0.92f, rnd, cancel: () => stop, stopAt: s => s.Contains('\n'));
                    text = job.Value.accept == null ? raw : job.Value.accept(raw);
                    if (text != null || stop) break;
                    lock (gate) if (pending != null) break; // inzwischen ist Neues passiert
                }
                LastSeconds = (DateTime.Now - t0).TotalSeconds;
                Status = $"bereit ({gguf.MetaStr("general.name")}, letzter Gedanke {LastSeconds:0.0} s)";
            }
            catch (Exception e)
            {
                Status = "Fehler: " + e.Message;
            }
            if (!stop) Done?.Invoke(job.Value.tag, text);
        }
    }

    const string LookQuestion = "Was ist das auffälligste konkrete Detail auf diesem Bildschirm (z. B. eine Fehlermeldung, "
        + "eine Überschrift, ein Name, ein Bild)? Antworte in einem kurzen Satz auf Deutsch und nenne auch das Programm oder die Webseite.";

    /// <summary>Zuletzt Gesehenes (für die Anzeige in den Einstellungen).</summary>
    public volatile string LastSeen;

    /// <summary>Foto → kurze sachliche Beschreibung (oder null, wenn abgebrochen/nicht möglich).</summary>
    string Describe(Func<byte[]> look, out int mark)
    {
        mark = -1;
        if (eyes == null) return null;
        var rgb = look();
        if (rgb == null) return null;
        // eine neuere Anfrage (echtes Ereignis) hat Vorrang vor dem langen Hinschauen
        Func<bool> cancel = () => stop || Volatile.Read(ref hasPending);
        var image = eyes.Encode(rgb, ImageSize, 16, out _, cancel);
        if (image == null) return null;
        var desc = model.GenerateWithImage("<start_of_turn>user\n<start_of_image>", image,
            "<end_of_image>\n" + LookQuestion + "<end_of_turn>\n<start_of_turn>model\n", 44, 0, 1, rnd, cancel, s => s.Contains("\n\n"));
        mark = model.PromptEnd;
        if (string.IsNullOrWhiteSpace(desc)) return null;
        desc = System.Text.RegularExpressions.Regex.Replace(desc.Replace("*", "").Replace("`", ""), @"\s+", " ").Trim();
        // unvollständigen letzten Satz abschneiden (Punkt + Leerzeichen, nicht „main.py“)
        var ends = System.Text.RegularExpressions.Regex.Matches(desc + " ", @"[.!?](?=\s)");
        if (ends.Count > 0 && ends[^1].Index > 20) desc = desc[..(ends[^1].Index + 1)];
        LastSeen = desc;
        return desc;
    }

    /// <summary>
    /// Sucht ein an die Datei angehängtes Modell: [Modell][Offset 8][Länge 8]["CRWLGGUF"].
    /// </summary>
    public static (string, long, long)? FindAppended(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < 32) return null;
            fs.Seek(-24, SeekOrigin.End);
            var buf = new byte[24];
            fs.ReadExactly(buf);
            if (System.Text.Encoding.ASCII.GetString(buf, 16, 8) != "CRWLGGUF") return null;
            long off = BitConverter.ToInt64(buf, 0), len = BitConverter.ToInt64(buf, 8);
            if (off <= 0 || off + len > fs.Length - 24) return null;
            return (path, off, len);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        stop = true;
        signal.Set();
        thread.Join(3000);
        if (!thread.IsAlive)
        {
            gguf?.Dispose();
            eyesFile?.Dispose();
        }
    }
}
