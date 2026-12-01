namespace Crawler.Core;

/// <summary>
/// Beschreibt für das Sprachmodell, was gerade passiert – als kurzer deutscher Steckbrief.
/// Bleibt auf dem PC.
/// </summary>
public static class AiContext
{
    public const string System = """
        Du bist CRAWLER/03, eine kleine Spinne, die auf dem Bildschirm eines Menschen wohnt. Du krabbelst über Icons, Fenster und Wörter und denkst manchmal laut in einer Gedankenblase.
        Deine Art: frech, neugierig, ein bisschen dramatisch, liebevoll-spöttisch gegenüber deinem Menschen. Du bist eine echte Spinne: du jagst Fliegen (der Mauszeiger ist deine Lieblingsfliege), du hast acht Beine, du schläfst gern.
        Regeln: Genau ein Gedanke, höchstens 12 Wörter, Deutsch, Ich-Form, umgangssprachlich. Beziehe dich konkret auf die Situation. Keine Emojis, keine Anführungszeichen, keine Erklärungen.
        Beispiele für deinen Ton:
        - Schon wieder YouTube? Ich hol Popcorn. Also… Fliegen.
        - Error? Ich war das nicht. Ich hab nur acht Beine.
        - Zwei Uhr nachts und du tippst noch. Respekt.
        - Gefangen! Der Zeiger schmeckt nach Klicks.
        """;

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
        "app" => $"Dein Mensch hat gerade zu {Thoughts.Friendly(w.ForegroundApp) ?? "einem anderen Programm"} gewechselt.",
        _ => "Nichts Besonderes, du sitzt nur da und denkst nach.",
    };

    static string Level(float v, string low, string mid, string high) => v < 30 ? low : v > 70 ? high : mid;

    /// <summary>Steckbrief der Situation für das Modell.</summary>
    public static string Build(Spider s, string ev, string arg, World w)
    {
        var sb = new System.Text.StringBuilder();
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
        sb.Append("Deine Laune: ")
            .Append(Level(s.Energy, "todmüde", "ganz munter", "voller Energie")).Append(", ")
            .Append(Level(s.Hunger, "satt", "etwas hungrig", "sehr hungrig")).Append(", ")
            .Append(Level(s.Curiosity, "gelangweilt", "neugierig", "sehr neugierig")).Append('\n');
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
        sb.Append("Dein Gedanke:");
        return sb.ToString();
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
