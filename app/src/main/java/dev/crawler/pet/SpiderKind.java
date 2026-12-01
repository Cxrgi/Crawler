package dev.crawler.pet;

/**
 * Die verfügbaren Spinnen. Die Versionsnummer steht im blauen Schild: CRAWLER/01, CRAWLER/02 …
 * Varianten (z.B. "V2 Glitch") sind dieselbe Version mit einem Extra – eine neue Nummer gibt es
 * erst, wenn eine neue Hauptversion alles Bisherige übernimmt.
 */
final class SpiderKind {
    final int id;           // interne Nummer (Einstellungen)
    final int version;      // Hauptversion
    final String variant;   // null oder z.B. "Glitch"
    final String code;      // "02"
    final String label;     // "CRAWLER/02 GLITCH" (blaues Schild)
    final String title;     // "Crawler V2 Glitch"
    final String tagline;   // kurz
    final String desc;      // was sie einzigartig macht
    final boolean extra;    // Variante statt Hauptversion
    final boolean v2;       // Fäden, Abseilen, Tastatur, Benachrichtigungen, Schlafen, Lieblingswörter
    final boolean adaptive; // hell/dunkel je nach Hintergrund
    final boolean jointed;  // ein Gelenk mehr pro Bein
    final boolean glitch;   // Glitch-Look

    private SpiderKind(int id, int version, String variant, String tagline, String desc, boolean extra,
                       boolean v2, boolean adaptive, boolean jointed, boolean glitch) {
        this.id = id;
        this.version = version;
        this.variant = variant;
        this.code = String.format(java.util.Locale.ROOT, "%02d", version);
        this.label = "CRAWLER/" + code
                + (variant == null ? "" : " " + variant.toUpperCase(java.util.Locale.ROOT));
        this.title = "Crawler V" + version + (variant == null ? "" : " " + variant);
        this.tagline = tagline;
        this.desc = desc;
        this.extra = extra;
        this.v2 = v2;
        this.adaptive = adaptive;
        this.jointed = jointed;
        this.glitch = glitch;
    }

    static final SpiderKind[] ALL = {
            new SpiderKind(1, 1, null, "Das Original",
                    "Krabbelt über alles und hält sich mit acht Beinen an App-Icons, Buttons "
                            + "und einzelnen Wörtern fest.",
                    false, false, false, false, false),
            new SpiderKind(2, 2, null, "Spinnt Fäden & hat Launen",
                    "Alles von V1 + spinnt Fäden und kleine Netze, seilt sich beim Scrollen ab, "
                            + "tanzt beim Tippen über die Tastatur, rennt bei Benachrichtigungen zur "
                            + "Statusleiste, schläft ein, wenn du nichts machst, und bleibt an "
                            + "Lieblingswörtern hängen.",
                    false, true, false, false, false),
            new SpiderKind(3, 2, "Shade", "Hell \u2194 Dunkel",
                    "Eine V2, die ihre Farbe dem Hintergrund anpasst wie ein Chamäleon: "
                            + "schwarz auf hellen Apps, weiß auf dunklen.",
                    true, true, true, false, false),
            new SpiderKind(4, 2, "Glitch", "Kaputt schön",
                    "Eine V2 mit einem Gelenk mehr in jedem Bein und kaputtem Glitch-Look: "
                            + "Farbversatz, Pixelrauschen und Bildfehler.",
                    true, true, false, true, true),
    };

    static SpiderKind byId(int id) {
        for (SpiderKind k : ALL) if (k.id == id) return k;
        return null;
    }
}
