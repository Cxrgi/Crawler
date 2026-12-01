namespace Crawler.Core;

/// <summary>
/// Die verfügbaren Spinnen. Die Versionsnummer steht im blauen Schild: CRAWLER/01, CRAWLER/02 …
/// Varianten (z.B. "V2 Glitch") sind dieselbe Version mit einem Extra.
/// </summary>
public sealed class SpiderKind
{
    public readonly int Id, Version;
    public readonly string Variant, Code, Label, Title, Tagline, Desc;
    public readonly bool Extra, V2, Adaptive, Jointed, Glitch;

    private SpiderKind(int id, int version, string variant, string tagline, string desc, bool extra,
                       bool v2, bool adaptive, bool jointed, bool glitch)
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
        Adaptive = adaptive;
        Jointed = jointed;
        Glitch = glitch;
    }

    public static readonly SpiderKind[] All =
    {
        new SpiderKind(1, 1, null, "Das Original",
            "Krabbelt über alles und hält sich mit acht Beinen an Desktop-Icons, Buttons und Wörtern fest.",
            false, false, false, false, false),
        new SpiderKind(2, 2, null, "Spinnt Fäden & hat Launen",
            "Alles von V1 + spinnt Fäden und kleine Netze, seilt sich beim Scrollen ab, tanzt beim Tippen "
            + "über den Text, rennt bei Benachrichtigungen hin, schläft ein, wenn du nichts machst, und "
            + "bleibt an Lieblingswörtern hängen.",
            false, true, false, false, false),
        new SpiderKind(3, 2, "Shade", "Hell ↔ Dunkel",
            "Eine V2, die ihre Farbe dem Hintergrund anpasst wie ein Chamäleon: schwarz auf hellen "
            + "Fenstern, weiß auf dunklen.",
            true, true, true, false, false),
        new SpiderKind(4, 2, "Glitch", "Kaputt schön",
            "Eine V2 mit einem Gelenk mehr in jedem Bein, Glitch-Look und zufälligen Glitches im "
            + "Comic-Stil: Farbgeister, Pixel-Zerfall, Rasterpunkte und Teleport-Sprünge.",
            true, true, false, true, true),
    };

    public static SpiderKind ById(int id) => All.FirstOrDefault(k => k.Id == id);
}
