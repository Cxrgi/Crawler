namespace Crawler.Core;

/// <summary>
/// Offline-Gedankenblasen für V3. Kein Internet, keine KI: Die Sprüche entstehen aus dem, was
/// die Spinne wirklich mitbekommt – Programm vorne, wie lange schon, Uhrzeit, gelesene Wörter,
/// ihre Laune und ihr Gedächtnis – und werden aus vielen Varianten zusammengesetzt.
/// </summary>
public sealed class Thoughts
{
    readonly World w;
    readonly Random rnd = new();
    readonly Queue<string> recent = new();

    public Thoughts(World w) => this.w = w;

    static readonly Dictionary<string, string> AppNames = new()
    {
        ["chrome"] = "Chrome", ["msedge"] = "Edge", ["firefox"] = "Firefox", ["opera"] = "Opera", ["brave"] = "Brave",
        ["discord"] = "Discord", ["spotify"] = "Spotify", ["steam"] = "Steam", ["steamwebhelper"] = "Steam",
        ["code"] = "VS Code", ["devenv"] = "Visual Studio", ["idea64"] = "IntelliJ", ["pycharm64"] = "PyCharm",
        ["winword"] = "Word", ["excel"] = "Excel", ["powerpnt"] = "PowerPoint", ["outlook"] = "Outlook",
        ["olk"] = "Outlook", ["explorer"] = "den Explorer", ["notepad"] = "den Editor", ["obs64"] = "OBS",
        ["teams"] = "Teams", ["ms-teams"] = "Teams", ["zoom"] = "Zoom", ["whatsapp"] = "WhatsApp",
        ["telegram"] = "Telegram", ["javaw"] = "Minecraft", ["minecraft"] = "Minecraft",
        ["valorant"] = "Valorant", ["leagueclient"] = "League", ["league of legends"] = "League",
        ["fortniteclient-win64-shipping"] = "Fortnite", ["cs2"] = "CS2", ["robloxplayerbeta"] = "Roblox",
        ["vlc"] = "VLC", ["photoshop"] = "Photoshop", ["blender"] = "Blender", ["windowsterminal"] = "das Terminal",
        ["cmd"] = "die Konsole", ["powershell"] = "PowerShell", ["notion"] = "Notion", ["obsidian"] = "Obsidian",
        ["slack"] = "Slack", ["epicgameslauncher"] = "Epic", ["battle.net"] = "Battle.net", ["crawler"] = "mich",
    };

    static readonly HashSet<string> Browsers = new() { "chrome", "msedge", "firefox", "opera", "brave" };
    static readonly HashSet<string> Games = new()
    {
        "javaw", "minecraft", "valorant", "leagueclient", "league of legends", "fortniteclient-win64-shipping", "cs2",
        "robloxplayerbeta", "steam", "steamwebhelper", "epicgameslauncher", "battle.net",
    };
    static readonly HashSet<string> Code = new() { "code", "devenv", "idea64", "pycharm64", "windowsterminal", "cmd", "powershell" };
    static readonly HashSet<string> Office = new() { "winword", "excel", "powerpnt", "outlook", "olk", "notion", "obsidian" };
    static readonly HashSet<string> Chat = new() { "discord", "whatsapp", "telegram", "teams", "ms-teams", "slack", "zoom" };

    public static string Friendly(string app) =>
        string.IsNullOrEmpty(app) ? null : AppNames.TryGetValue(app, out var n) ? n : char.ToUpper(app[0]) + app[1..];

    string Pick(params string[] options)
    {
        var fresh = options.Where(o => !recent.Contains(o)).ToArray();
        var pool = fresh.Length > 0 ? fresh : options;
        var s = pool[rnd.Next(pool.Length)];
        recent.Enqueue(s);
        while (recent.Count > 24) recent.Dequeue();
        return s;
    }

    /// <summary>Erzeugt einen Gedanken zu einem Ereignis (oder null, wenn ihr nichts einfällt).</summary>
    public string Make(Spider s, string ev, string arg)
    {
        string app = w.ForegroundApp;
        string name = Friendly(app);
        int min = (int)w.AppMinutes;
        var now = DateTime.Now;
        string time = now.ToString("HH:mm");
        var mem = w.Memory;

        switch (ev)
        {
            case "hello":
                if ((now - mem.LastSeen).TotalHours > 8)
                    return now.Hour < 11 ? Pick("Guten Morgen! Ich hab dich vermisst.", "Morgen! Kaffee? Ich nehm eine Fliege.")
                        : Pick("Da bist du ja wieder!", "Endlich! Mir war langweilig.");
                if ((now - mem.FirstMet).TotalMinutes < 2) return "Hi! Ich bin " + s.Kind.Label + ".";
                return Pick("Bin wieder da.", "Na, was machen wir?", "Ich bin wach.");
            case "pet":
                return mem.TimesPetted > 20 ? Pick("Mehr davon.", "Du bist mein Lieblingsmensch.", "Prrrr…")
                    : Pick("Oh… das ist schön.", "Hehe, kitzelt!", "Prrr… (Spinnen schnurren doch, oder?)");
            case "scared":
                return mem.Trust < 30 ? Pick("Lass mich!", "Immer klickst du nach mir…", "Nicht schon wieder!")
                    : Pick("Huch!", "Erschreck mich nicht so!", "Woah, langsam!");
            case "dead":
                return Pick("Ich bin tot. Wirklich.", "…", "Hier gibt's nichts zu sehen.");
            case "undead":
                return Pick("Reingelegt!", "Ich lebe noch!", "Ha, war nur Spaß.");
            case "hunt":
                return Pick("Da ist eine Fliege!", "Hunger…", "Gleich hab ich dich, Mauszeiger.");
            case "caught":
                return mem.TimesCaught > 10 ? Pick("Schon wieder gefangen. Zu einfach.", "Mampf.", $"Nummer {mem.TimesCaught}!")
                    : Pick("Hab dich!", "Lecker!", "Gefangen!");
            case "missed":
                return Pick("Zu schnell…", "Die Fliege ist mir entwischt.", "Na gut, dann nicht.");
            case "sleep":
                if (now.Hour >= 23 || now.Hour < 5) return Pick($"Es ist {time}. Geh auch schlafen.", "Gute Nacht…");
                return Pick("Ich mach kurz die Augen zu.", "Müde… bis gleich.", "Nickerchen.");
            case "wake":
                return Pick("Hm? Was hab ich verpasst?", "*gähn*", "Ausgeschlafen!");
            case "tired":
                return Pick("Ich bin so müde…", "Ich geh mal nach Hause.", "Zeit für mein Bett.");
            case "watch":
                return Browsers.Contains(app) ? Pick("Was guckst du da?", "Ist das YouTube? Ich will auch!", "Ui, ein Video.")
                    : Pick("Da bewegt sich was…", "Spannend.", "Ich schau mal mit.");
            case "notify":
                return Pick("Du hast Post!", "Da wollte jemand was von dir.", "Ping! Ich hab's gesehen.");
            case "ride":
                return Pick("Wuiii!", "Nimm mich mit!", "Fahrstuhl!");
            case "monitor":
                return Pick("Der andere Bildschirm ist auch schön.", "Rüber gemacht!", "Neues Revier.");
            case "leap":
                return Pick("Hopp!", "Und… Sprung!", "Abflug!");
            case "typing":
                return w.TypingRate > 200 ? Pick("Du tippst ja wie verrückt.", "Schreibst du einen Roman?")
                    : Pick("Ich lese mit…", "Was schreibst du?", "Tippfehler gefunden. War Spaß.");
            case "fav":
                return Pick($"„{arg}“! Mein Lieblingswort.", $"{arg}! {arg}!", $"Ich liebe „{arg}“.");
            case "word_scared":
                return Pick($"„{arg}“?! Ich war's nicht!", "Oh oh…", $"{arg}… das klingt gefährlich.");
            case "word_laugh":
                return Pick("Hehe.", "Hahaha!", "Was ist so lustig?");
            case "word_spider":
                return arg.ToLowerInvariant().StartsWith("spinne") || arg.ToLowerInvariant().StartsWith("spider")
                    ? Pick("Da steht Spinne! Bin ich berühmt?", "Reden die über mich?") : Pick($"„{arg}“? Freunde von mir?", "Interessant…");
            case "word_food":
                return Pick($"{arg}? Ich hätte auch gern was.", "Jetzt hab ich Hunger.", "Gib mir was ab!");
            case "word_sleep":
                return Pick("Müde… ich auch.", "Schlafen klingt gut.");
            case "tag":
                return Pick("Fang mich doch!", "Du bist dran!", "Wer zuerst da ist!");
            case "app":
                return AppThought(app, name, min);
            case "idle":
                return IdleThought(s, app, name, min, now, time);
        }
        return null;
    }

    string AppThought(string app, string name, int min)
    {
        if (name == null) return null;
        if (Games.Contains(app)) return Pick($"{name}! Darf ich mitspielen?", "Viel Glück!", "Ich halt mich zurück, versprochen.");
        if (Code.Contains(app)) return Pick("Bug gefunden? Ich bin der Bug.", "Ich helf beim Debuggen.", "Kompiliert's?");
        if (Chat.Contains(app)) return Pick($"Wer schreibt dir auf {name}?", "Sag schöne Grüße!", "Psst, bin ich im Bild?");
        if (Office.Contains(app)) return Pick("Arbeit, Arbeit…", $"{name}. Klingt nach Pflicht.", "Ich sortier die Buchstaben.");
        if (app == "spotify") return Pick("Mach lauter, ich tanze!", "Guter Song?", "Ich hab acht Beine zum Tanzen.");
        if (app == "obs64") return Pick("Bin ich auf Stream?!", "Hallo Chat!");
        if (app == "explorer") return Pick("Aufräumen? Ich helfe nicht.", "So viele Ordner…");
        if (Browsers.Contains(app)) return Pick("Was suchen wir?", "So viele Tabs…", "Ich surf mit.");
        return null;
    }

    string IdleThought(Spider s, string app, string name, int min, DateTime now, string time)
    {
        var mem = w.Memory;
        var opts = new List<string>();
        if (now.Hour >= 1 && now.Hour < 5) opts.Add($"Es ist {time}… solltest du nicht schlafen?");
        if (now.Hour >= 12 && now.Hour < 14) opts.Add("Mittagszeit. Was gibt's zu essen?");
        if (name != null && min >= 30)
        {
            opts.Add($"Schon {min} Minuten {name}…");
            if (Games.Contains(app)) opts.Add($"Noch eine Runde {name}? Na gut.");
        }
        double today = name != null ? mem.TodayMinutes.GetValueOrDefault(app) : 0;
        if (today >= 120) opts.Add($"Heute schon {(int)(today / 60)} Stunden {name}. Respekt.");
        var top = mem.TopApp();
        if (top != null && top == app && mem.AppMinutes[top] > 300) opts.Add($"{Friendly(top)} ist echt dein Ding, oder?");
        if (s.Hunger > 80) opts.Add(Pick("Ich hab Hunger…", "Ist hier irgendwo eine Fliege?", "Mein Magen knurrt."));
        if (s.Energy < 35) opts.Add(Pick("*gähn*", "Ich bin müde.", "Gleich schlaf ich ein."));
        if (s.Curiosity > 75) opts.Add(Pick("Was ist da drüben?", "Ich will alles sehen!"));
        if (s.Curiosity < 20) opts.Add(Pick("Langweilig…", "Mach mal was Spannendes."));
        if (mem.Trust > 80) opts.Add(Pick("Ich mag dich.", "Gut, dass du da bist."));
        if (mem.Trust < 25) opts.Add(Pick("Ich trau dir nicht.", "Ich behalt dich im Auge."));
        if (w.Spiders.Count(o => o.Kind.Smart) > 1) opts.Add(Pick("Wir sind eine Gang.", "Wer spielt Fangen?"));
        var a = AppThought(app, name, min);
        if (a != null) opts.Add(a);
        opts.Add(Pick("Hmm…", "Ich krabbel mal.", "Schöner Bildschirm.", "Acht Beine und nichts zu tun."));
        return opts[rnd.Next(opts.Count)];
    }
}
