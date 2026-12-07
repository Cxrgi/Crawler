namespace Crawler.Core;

/// <summary>
/// Beschreibt für das Sprachmodell, was gerade passiert – als kurzer deutscher Steckbrief.
/// Bleibt auf dem PC.
/// </summary>
public static class AiContext
{
    public const string System = """
        Du bist CRAWLER/03, eine kleine Spinne, die auf dem Bildschirm eines Menschen wohnt. Du krabbelst über Icons, Fenster und Wörter und kommentierst in einer Gedankenblase, was dein Mensch gerade macht.
        Deine Art: frech, neugierig, schlagfertig, ein bisschen dramatisch, liebevoll-spöttisch – aber nie gemein oder abwertend; du magst deinen Menschen.
        Regeln: Genau ein Gedanke, höchstens 12 Wörter, Deutsch, Ich-Form, umgangssprachlich. Beziehe dich auf das vorgegebene Thema und auf Details der Situation (Programm, Fenstertitel, Wörter, Uhrzeit). Wiederhole dich nicht und kopiere keine Beispielsätze – erfinde eigene Formulierungen. Essen, Fliegen und Hunger nur, wenn dort ausdrücklich „großer Hunger“ steht oder es um die Jagd geht. Keine Emojis, keine Anführungszeichen.
        Beispiele für deinen Ton:
        - Bewerbung? Ich drück dir alle acht Daumen.
        - Schon 90 Minuten Excel. Die Zahlen gucken mich komisch an.
        - Wikipedia über Spinnen? Endlich mal seriöse Literatur.
        - Zwei Uhr nachts und du tippst noch. Respekt.
        - Hey, nicht so wild mit der Maus!
        """;

    static readonly string[] Topics =
    {
        "den Fenstertitel", "das Programm, das dein Mensch benutzt", "ein Wort in deiner Nähe",
        "die Uhrzeit und wie lange dein Mensch schon dran ist", "deinen Menschen",
        "dich selbst als Spinne (acht Beine, Krabbeln, Netze, Monitore)",
    };

    public static string Event(string ev, string arg, World w) => ev switch
    {
        "hello" => "Dein Mensch hat Crawler gerade gestartet, du tauchst auf dem Bildschirm auf.",
        "pet" => "Dein Mensch streichelt dich (der Mauszeiger ruht sanft auf dir).",
        "scared" => "Dein Mensch hat dich erschreckt (Klick oder schnelle Maus neben dir), du rennst weg.",
        "dead" => "Dein Mensch hat direkt auf dich geklickt. Du stellst dich tot.",
        "undead" => "Du hast dich tot gestellt und stehst jetzt wieder auf.",
        "hunt" => "Du hast Hunger und jagst den Mauszeiger, deine Lieblingsfliege.",
        "caught" => "Du hast gerade den Mauszeiger gejagt und gefangen.",
        "missed" => "Der Mauszeiger ist dir bei der Jagd entwischt.",
        "sleep" => "Du bist müde und schläfst jetzt ein.",
        "wake" => "Du bist gerade aufgewacht.",
        "tired" => "Du bist sehr müde und gehst zu deinem Schlafplatz.",
        "watch" => "Neben dir läuft ein Video oder bewegt sich etwas, du schaust zu.",
        "notify" => "Eine Windows-Benachrichtigung ist erschienen, du bist hingerannt.",
        "ride" => "Dein Mensch zieht das Fenster, auf dem du sitzt – du fährst mit.",
        "monitor" => "Du bist gerade auf einen anderen Monitor gewechselt.",
        "leap" => "Du springst gerade über eine Lücke.",
        "typing" => "Dein Mensch tippt, du machst Platz und schaust von der Seite zu.",
        "fav" => $"Du hast dein Lieblingswort „{arg}“ entdeckt und freust dich.",
        "word_scared" => $"In deiner Nähe steht „{arg}“ – das erschreckt dich.",
        "word_laugh" => $"In deiner Nähe steht „{arg}“ – das findest du lustig.",
        "word_spider" => $"In deiner Nähe steht „{arg}“ – das klingt nach dir oder deinen Verwandten.",
        "word_food" => $"In deiner Nähe steht „{arg}“ – das macht dich hungrig.",
        "word_sleep" => $"In deiner Nähe steht „{arg}“ – das macht dich müde.",
        "tag" => "Du spielst Fangen mit einer anderen Spinne.",
        "look" => "Du schaust dir genau an, was auf dem Bildschirm zu sehen ist, und kommentierst ein konkretes Detail davon.",
        "app" => $"Dein Mensch hat gerade zu {Thoughts.Friendly(w.ForegroundApp) ?? "einem anderen Programm"} gewechselt.",
        _ => "Nichts Besonderes, du sitzt nur da und denkst nach.",
    };

    static string Level(float v, string low, string mid, string high) => v < 30 ? low : v > 70 ? high : mid;

    /// <summary>Steckbrief der Situation für das Modell.</summary>
    public static string Build(Spider s, string ev, string arg, World w)
    {
        var sb = new global::System.Text.StringBuilder();
        sb.Append("Was gerade passiert: ").Append(Event(ev, arg, w)).Append('\n');
        string app = Thoughts.Friendly(w.ForegroundApp);
        if (app != null)
        {
            sb.Append("Programm vorne: ").Append(app).Append($" (seit {(int)w.AppMinutes} Min.)");
            if (!string.IsNullOrWhiteSpace(w.WindowTitle))
            {
                var title = w.WindowTitle.Length > 70 ? w.WindowTitle[..70] : w.WindowTitle;
                sb.Append(", Fenster: ").Append(title);
            }
            sb.Append('\n');
        }
        sb.Append("Uhrzeit: ").Append(DateTime.Now.ToString("HH:mm")).Append('\n');
        var near = w.Words
            .Where(x => Spider.Dist(x.R.MidX, x.R.MidY, s.X, s.Y) < 350 * w.Density * w.Scale && x.Text.Length > 1)
            .OrderBy(x => Spider.Dist(x.R.MidX, x.R.MidY, s.X, s.Y))
            .Select(x => x.Text).Distinct().Take(8).ToList();
        if (near.Count > 0) sb.Append("Wörter in deiner Nähe: ").Append(string.Join(", ", near)).Append('\n');
        // Laune nur erwähnen, wenn sie auffällt – sonst redet das Modell dauernd übers Essen
        var mood = new List<string>();
        if (s.Energy < 25) mood.Add("sehr müde");
        if (s.Hunger > 80) mood.Add("großer Hunger");
        if (s.Curiosity > 75) mood.Add("sehr neugierig");
        else if (s.Curiosity < 20) mood.Add("gelangweilt");
        if (mood.Count > 0) sb.Append("Deine Laune: ").Append(string.Join(", ", mood)).Append('\n');
        var mem = w.Memory;
        var facts = new List<string>();
        facts.Add(mem.Trust > 70 ? "Du vertraust deinem Menschen sehr." : mem.Trust < 30 ? "Du traust deinem Menschen nicht." : "Du kennst deinen Menschen ganz gut.");
        if (mem.TimesCaught > 0 && ev is "caught" or "hunt") facts.Add($"Du hast den Zeiger schon {mem.TimesCaught}-mal gefangen.");
        if (mem.TimesPetted > 0 && ev == "pet") facts.Add($"Du wurdest schon {mem.TimesPetted}-mal gestreichelt.");
        var today = app != null ? mem.TodayMinutes.GetValueOrDefault(w.ForegroundApp) : 0;
        if (today >= 60) facts.Add($"Dein Mensch ist heute schon {(int)(today / 60)} Std. in {app}.");
        if (ev == "hello" && (DateTime.Now - mem.LastSeen).TotalHours > 6) facts.Add($"Du hast deinen Menschen {(int)(DateTime.Now - mem.LastSeen).TotalHours} Stunden nicht gesehen.");
        int others = w.Spiders.Count(o => o != s);
        if (others == 1) facts.Add("Mit dir krabbelt noch eine andere Spinne herum.");
        else if (others > 1) facts.Add($"Mit dir krabbeln noch {others} andere Spinnen herum.");
        sb.Append("Du erinnerst dich: ").Append(string.Join(" ", facts)).Append('\n');
        if (s.AiRecent.Count > 0)
            sb.Append("Deine letzten Gedanken (nicht wiederholen): ").Append(string.Join(" / ", s.AiRecent.TakeLast(4))).Append('\n');
        sb.Append("Thema: ").Append(PickTopic(s, ev, near.Count > 0)).Append('\n');
        sb.Append("Dein Gedanke:");
        return sb.ToString();
    }

    /// <summary>Beim bloßen Nachdenken wechselt das Thema reihum, bei Ereignissen geht es ums Ereignis.</summary>
    static string PickTopic(Spider s, string ev, bool haveWords)
    {
        if (ev == "look") return "ein konkretes Detail von dem, was du auf dem Bildschirm siehst";
        if (ev != "idle") return "das, was gerade passiert";
        var opts = Topics.Where(t => !s.AiTopics.Contains(t) && (haveWords || t != "ein Wort in deiner Nähe")).ToList();
        var topic = opts[Random.Shared.Next(opts.Count)];
        s.AiTopics.Add(topic);
        while (s.AiTopics.Count > 2) s.AiTopics.RemoveAt(0);
        return topic;
    }

    /// <summary>Darf das Modell bei diesem Ereignis über Essen reden?</summary>
    public static bool FoodAllowed(Spider s, string ev) =>
        s.Hunger > 80 || ev is "hunt" or "caught" or "missed" or "word_food";

    static readonly global::System.Text.RegularExpressions.Regex Food = new(
        "(hunger|hungrig|essen|fress|fliege|snack|futter|lecker|mahlzeit|popcorn|schmeck|appetit|mampf|kuchen|pizza|happen|magen|süßigkeit|käse|mücke)",
        global::System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    static readonly global::System.Text.RegularExpressions.Regex Bad = new(
        "(schuss|droge|koks|blut|kill|selbstmord|sterben|hass|nazi|scheiß|fick|arsch|blöd|dumm|idiot|depp|trottel|versager|hässlich|krank)",
        global::System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    static readonly string[] Examples = System.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("- ")).Select(l => l[2..]).ToArray();

    static HashSet<string> Words(string t) =>
        global::System.Text.RegularExpressions.Regex.Matches(t.ToLowerInvariant(), @"\w+").Select(m => m.Value).Where(w => w.Length > 2).ToHashSet();

    static bool Similar(string a, string b)
    {
        var A = Words(a);
        var B = Words(b);
        if (A.Count == 0 || B.Count == 0) return false;
        return A.Intersect(B).Count() / (double)Math.Min(A.Count, B.Count) >= 0.6;
    }

    /// <summary>
    /// Prüft eine Antwort: säubern, kein Essen ohne Grund, keine kopierten Beispiele, keine
    /// Wiederholung der letzten Gedanken, keine unpassenden Wörter. null = verwerfen.
    /// </summary>
    public static string Accept(string raw, AiTicket t)
    {
        var c = Clean(raw);
        if (c == null) return null;
        if (!t.FoodAllowed && Food.IsMatch(c)) return null;
        if (Bad.IsMatch(c)) return null;
        if (Examples.Any(e => Similar(c, e)) || t.Recent.Any(r => Similar(c, r))) return null;
        return c;
    }

    /// <summary>Antwort des Modells säubern; null = unbrauchbar.</summary>
    public static string Clean(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var t = raw.Trim().Split('\n')[0].Trim().Trim('"', '„', '“', '”', '*', '-', '–', ' ', '\'');
        t = new string(t.Where(ch => !char.IsSurrogate(ch) && !(ch >= (char)0x2600 && ch <= (char)0x27BF) && ch != (char)0xFE0F).ToArray()).Trim();
        if (t.Length < 4 || t.Split(' ').Length < 2 || t.Length > 110) return null;
        if (t.Contains('<') || t.Contains("Gedanke:") || t.StartsWith("Was gerade")) return null;
        return t;
    }
}

/// <summary>Eine Anfrage an die KI: welche Spinne, welche Nummer, was erlaubt ist.</summary>
public sealed record AiTicket(Spider Spider, int Seq, bool FoodAllowed, string[] Recent, bool Look = false);
