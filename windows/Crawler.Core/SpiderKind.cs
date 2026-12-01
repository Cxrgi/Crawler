namespace Crawler.Core;

/// <summary>
/// Die verfügbaren Spinnen. Die Versionsnummer steht im blauen Schild: CRAWLER/01, /02, /03 …
/// Varianten (z.B. "V2 Shade") sind dieselbe Version mit einem Extra. Der Glitch-Look ist kein
/// eigenes Modell mehr, sondern ein Skin für alle (World.GlitchSkin).
/// </summary>
public sealed class SpiderKind
{
    public readonly int Id, Version;
    public readonly string Variant, Code, Label, Title, Tagline, Desc;
    public readonly bool Extra;
    /// <summary>Launen aus V2: Benachrichtigungen, Schlafen, Lieblingswörter.</summary>
    public readonly bool V2;
    public readonly bool Silk;     // Fäden und Netze
    public readonly bool Rappel;   // Abseilen beim Scrollen
    public readonly bool KeyHop;   // hüpft beim Tippen über den Text
    public readonly bool Adaptive; // hell/dunkel je nach Hintergrund
    public readonly bool Smart;    // V3: Wege, Sprünge, Maus, Laune, Gedächtnis, Gedanken

    private SpiderKind(int id, int version, string variant, string tagline, string desc, bool extra,
                       bool v2, bool silk, bool rappel, bool keyHop, bool adaptive, bool smart)
    {
        Id = id;
        Version = version;
        Variant = variant;
        Code = version.ToString("00");
        Label = "CRAWLER/" + Code + (variant == null ? "" : " " + variant.ToUpperInvariant());
        Title = "Crawler V" + version + (variant == null ? "" : " " + variant);
        Tagline = tagline;
        Desc = desc;
        Extra = extra;
        V2 = v2;
        Silk = silk;
        Rappel = rappel;
        KeyHop = keyHop;
        Adaptive = adaptive;
        Smart = smart;
    }

    public static readonly SpiderKind[] All =
    {
        new SpiderKind(1, 1, null, "Das Original",
            "Krabbelt über alles und hält sich mit acht Beinen an Icons, Buttons und Wörtern fest.",
            false, false, false, false, false, false, false),
        new SpiderKind(2, 2, null, "Spinnt Fäden & hat Launen",
            "Alles von V1 + spinnt Fäden und kleine Netze, seilt sich beim Scrollen ab, tanzt beim Tippen "
            + "über den Text, rennt bei Benachrichtigungen hin, schläft ein, wenn du nichts machst, und "
            + "bleibt an Lieblingswörtern hängen.",
            false, true, true, true, true, false, false),
        new SpiderKind(5, 3, null, "Smart",
            "Plant ihre Wege und springt über Lücken, fährt auf Fenstern mit, schleicht und jagt den "
            + "Mauszeiger, lässt sich streicheln, stellt sich tot, liest mit und reagiert auf Wörter, schaut "
            + "Videos zu, hat Laune und Gedächtnis – und denkt laut, wenn du willst. Ohne Netze, Fäden und Abseilen.",
            false, true, false, false, false, false, true),
        new SpiderKind(3, 2, "Shade", "Hell ↔ Dunkel",
            "Eine V2, die ihre Farbe dem Hintergrund anpasst wie ein Chamäleon: schwarz auf hellen "
            + "Fenstern, weiß auf dunklen.",
            true, true, true, true, true, true, false),
    };

    public static SpiderKind ById(int id) => All.FirstOrDefault(k => k.Id == id);
}
