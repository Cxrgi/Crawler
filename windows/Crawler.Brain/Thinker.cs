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
    readonly Thread thread;
    readonly AutoResetEvent signal = new(false);
    readonly object gate = new();
    (object tag, string user, Func<string, string> accept)? pending;
    volatile bool stop;
    Model model;
    Gguf gguf;
    readonly Random rnd = new();

    public volatile bool Ready;
    public volatile string Status = "lädt …";
    public double LastSeconds;
    public event Action<object, string> Done;

    public Thinker(string system, Func<(string, long, long)?> locate)
    {
        this.system = system;
        this.locate = locate;
        thread = new Thread(Loop) { IsBackground = true, Name = "crawler-think", Priority = ThreadPriority.BelowNormal };
        thread.Start();
    }

    /// <summary>Neue Anfrage. Eine noch wartende ältere wird ersetzt.</summary>
    public bool Request(object tag, string user, Func<string, string> accept = null)
    {
        if (!Ready) return false;
        lock (gate) pending = (tag, user, accept);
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
            gguf = new Gguf(path, off, len);
            model = new Model(gguf, 640, Math.Max(1, Environment.ProcessorCount - 1));
            // Systemtext einmal vorrechnen (und dabei das Modell in den Speicher holen)
            var t0 = DateTime.Now;
            model.Generate(model.Chat(system, "Was gerade passiert: Nichts.\nDein Gedanke:"), 1, 0, 1, rnd, () => stop);
            Status = $"bereit ({gguf.MetaStr("general.name")}, Start {(DateTime.Now - t0).TotalSeconds:0} s)";
            Ready = true;
        }
        catch (Exception e)
        {
            Status = "Fehler: " + e.Message;
            return;
        }
        while (!stop)
        {
            signal.WaitOne();
            (object tag, string user, Func<string, string> accept)? job;
            lock (gate)
            {
                job = pending;
                pending = null;
            }
            if (stop || job == null) continue;
            string text = null;
            try
            {
                var t0 = DateTime.Now;
                var prompt = model.Chat(system, job.Value.user);
                // passt die Antwort nicht (Wiederholung, Thema verfehlt): einmal neu würfeln
                foreach (float temp in new[] { 0.9f, 1.1f })
                {
                    var raw = model.Generate(prompt, 36, temp, 0.92f, rnd, cancel: () => stop, stopAt: s => s.Contains('\n'));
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
        if (!thread.IsAlive) gguf?.Dispose();
    }
}
