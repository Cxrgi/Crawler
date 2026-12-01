# CRAWLER

Bildschirm-Haustiere für Android: schwarze Spinnen mit acht Beinen, die über alles drüber krabbeln
(Startbildschirm, Browser, jede App). Ihre Füße halten sich an echten Dingen auf dem Bildschirm fest:
an **App-Icons**, **Buttons** und an **einzelnen Wörtern**.

![Vorschau](docs/preview.png)

## Spinnen

Im Menü lassen sich eine oder mehrere Spinnen gleichzeitig einschalten. Im blauen Schild steht die Version.

![Spinnen](docs/spiders.png)

| Spinne | Schild | Was sie besonders macht |
|---|---|---|
| **Crawler V1** | `CRAWLER/01` | Das Original: krabbelt und hält sich an Icons, Buttons und Wörtern fest. |
| **Crawler V2** | `CRAWLER/02` | V1 + spinnt Fäden und kleine Netze, seilt sich beim Scrollen ab, tanzt beim Tippen über die Tastatur, rennt bei Benachrichtigungen zur Statusleiste, schläft ein, wenn du nichts machst, und liebt bestimmte Wörter. |
| **Crawler V2 Shade** | `CRAWLER/02 SHADE` | V2, die je nach Hintergrund schwarz oder weiß wird. |
| **Crawler V2 Glitch** | `CRAWLER/02 GLITCH` | V2 mit einem Gelenk mehr pro Bein und Glitch-Look. Zufällige Glitches im Comic-/Multiversum-Stil: ruckelt „auf Zweien“, Farbgeister in Cyan/Magenta/Gelb, zerschnittene und verschobene Blöcke, Pixel-Zerfall, Invertier-Blitze, Comic-Rasterpunkte. Springt beim Laufen manchmal per Glitch ein Stück nach vorne und teleportiert sich weg, wenn man sie erschreckt. |

Varianten sind dieselbe Version mit einem Extra – eine neue Nummer (V3 …) gibt es erst, wenn eine neue
Hauptversion alles Bisherige übernimmt.

Für alle Spinnen einstellbar: Größe, Tempo, Schild, Markierung der gegriffenen Wörter und
**„Reagiert aufs Tippen“** (in der Nähe getippt → sie flüchtet, weiter weg → sie schaut manchmal neugierig nach).

![V2 Launen](docs/v2-moods.png)

![V2 Glitch](docs/glitch.png)

## Akku

- Bewegung mit höchstens ~60 Bildern/s (auch auf 120-Hz-Displays).
- Ruhen alle Spinnen, schaltet die Schleife auf einen 10-Hz-Takt und zeichnet nur noch neu, wenn sich etwas ändert.
- Schlafen alle Spinnen, ruht auch die Wort-/Icon-Erkennung; nur Fenster werden noch angesehen.
- Bei Vollbild (Videos, Spiele) und in ausgewählten Apps („Apps ohne Spinnen“) werden sie versteckt.
- Bildschirm aus → alles pausiert.

## Windows 10 / 11 (aktuelle Version 5.0)

**Download: [GitHub-Releases](../../releases)** – `Crawler-Windows-<Version>.exe` (2 GB, mit eingebauter KI)
oder `Crawler-Windows-<Version>-ohne-KI.exe` (60 MB, feste Sprüche). Optional dazu **`Crawler-Augen.gguf`**
(850 MB) in denselben Ordner legen – dann kann V3 den Bildschirm sehen (siehe unten). Einfach starten – keine Installation, nichts wird
heruntergeladen oder entpackt. Löschst du die EXE, ist alles weg (bis auf Einstellungen/Gedächtnis in
`%APPDATA%\Crawler`).

- Beim ersten Start evtl. **„Der Computer wurde durch Windows geschützt“** (EXE nicht signiert):
  *Weitere Informationen → Trotzdem ausführen*.
- Crawler sitzt im **Infobereich der Taskleiste** (Spinnen-Symbol, evtl. unter ^). Linksklick = Einstellungen,
  Rechtsklick = Spinnen an/aus, Glitch-Skin, Krabbeln, Beenden.
- Die Spinnen laufen über **alle angeschlossenen Monitore**.

### KI-Gedanken (V3)

In der großen EXE steckt ein kleines Sprachmodell (**Gemma 3 4B**, 3-Bit, 1,9 GB). Es wird direkt aus der EXE
eingeblendet und mit einer eigenen, in C# geschriebenen Rechen-Engine ausgeführt (AVX2, keine Zusatzprogramme, keine
Grafikkarte nötig). Bei jedem Ereignis bekommt es einen kurzen Steckbrief – was passiert, Programm und Fenstertitel,
Uhrzeit, Wörter in der Nähe der Spinne, Laune, Erinnerungen – und formuliert daraus einen Gedanken, z.B.:

> *Katzen? Hoffentlich fallen bald Fliegen.* · *Error? Vielleicht ist er jetzt ein Bug.* ·
> *Wieder wach! Chrome und Wetter. Hunger. Mensch wo ist er?*

Ein Gedanke dauert ein paar Sekunden im Hintergrund (niedrige Priorität), das Modell braucht ca. 2 GB Arbeitsspeicher.
Alles bleibt auf dem PC. Ohne AVX2 oder mit ausgeschalteter KI kommen feste Sprüche.

### Augen (V3, ab 5.0)

Liegt `Crawler-Augen.gguf` neben der EXE, kann V3 **den Bildschirm wirklich sehen**. Alle 2,5–5 Minuten fotografiert
sie den Monitor, auf dem sie sitzt; das Bildmodell (Gemma 3 Vision: SigLIP-Encoder, 896 × 896 Pixel → 256 Bild-Token,
ebenfalls in der eigenen C#-Engine) beschreibt erst sachlich, was zu sehen ist, dann macht die Spinne daraus einen
Kommentar. Beispiele aus dem Test:

> Code mit `ZeroDivisionError` → *Division durch Null? Was für ein Drama.*
> Discord „heute Abend Minecraft? ich hab endlich die Netherfestung gefunden“ → *Schon Nether gefunden? Jetzt wird's ernst.*

Das Foto bleibt nur im Arbeitsspeicher; nichts wird gespeichert oder verschickt. Bei Fenstern mit Passwort, Banking,
Login oder Inkognito im Titel und auf Akku schaut sie nicht hin. Ein Blick rechnet je nach Prozessor ca. 15–60 s im
Hintergrund (niedrige Priorität, ca. 1 GB zusätzlicher Arbeitsspeicher). Was sie zuletzt gesehen hat, steht in den
Einstellungen in der Statuszeile. Abschaltbar unter *Einstellungen → V3 Smart → Augen*. Die Augen sind eine eigene Datei,
weil GitHub höchstens 2 GB pro Datei erlaubt und die EXE mit Sprachmodell schon knapp darunter liegt.

*Gemma is provided under and subject to the Gemma Terms of Use found at
[ai.google.dev/gemma/terms](https://ai.google.dev/gemma/terms).*

### Spinnen (PC)

| Spinne | Schild | Was sie besonders macht |
|---|---|---|
| **Crawler V1** | `CRAWLER/01` | Das Original. |
| **Crawler V2** | `CRAWLER/02` | V1 + Fäden/Netze, Abseilen beim Scrollen, hüpft beim Tippen über den Text, rennt zu Benachrichtigungen, schläft, Lieblingswörter. |
| **Crawler V3** | `CRAWLER/03` | **Smart**, ohne Netze/Fäden/Abseilen: plant Wege und springt über Lücken, fährt auf gezogenen Fenstern mit, schleicht/jagt den Mauszeiger, lässt sich streicheln, stellt sich tot, macht beim Tippen höflich Platz, reagiert auf gelesene Wörter, schaut Videos zu, spielt Fangen mit anderen V3s (Anzahl 1–3), hat **Laune** (Energie, Hunger, Neugier) und **Gedächtnis** (Lieblingsplätze, Schlafplatz, Programmzeiten, Vertrauen), optional **Gedankenblasen** (offline). |
| **Crawler V2 Shade** | `CRAWLER/02 SHADE` | V2, die je nach Hintergrund schwarz oder weiß wird. |

**Glitch-Skin** (Schalter für alle Spinnen): Pixel-Körper, Extra-Gelenk, Comic-Glitches und Teleport-Sprünge. Das
Schild zeigt weiter die normale Version.

![Spinnen](docs/windows-spiders.png)

### Wie sie „sieht“

Statt der Bedienungshilfe-Schnittstelle fotografiert Crawler ein paar Mal pro Sekunde die Monitore ab (die Spinnen
selbst sind darauf nicht zu sehen) und sucht darin Icons, Buttons und Wörter. In der Nähe der Spinnen liest die in
Windows eingebaute Texterkennung echte Wörter (für Lieblingswörter und V3-Reaktionen). Alles bleibt im Speicher und
wird sofort überschrieben; nichts wird gespeichert oder gesendet. Gespeichert wird nur das V3-Gedächtnis
(`%APPDATA%\Crawler\memory.json`: Plätze, Programmnamen + Minuten, Vertrauen – keine Texte).

![Sehen](docs/windows-vision.png)

### Vollbild

Ein Monitor gilt als „Vollbild“, wenn ein Fenster **ohne Rahmen und Titelleiste** ihn exakt ausfüllt (Spiel,
Vollbild-Video). Diesen Monitor meiden die Spinnen dann und wechseln auf einen anderen. Maximierte normale Fenster
zählen nicht. Die Statuszeile im Einstellungsfenster zeigt, warum gerade etwas versteckt ist.

![V3](docs/windows-v3.png)

Quellcode unter `windows/`: `Crawler.Core` (Spinnen, V3-Gehirn, Bildanalyse – plattformunabhängig, SkiaSharp),
`Crawler.Brain` (Sprachmodell-Engine: GGUF-Leser, Tokenizer, Gemma/Llama/Qwen-Vorwärtslauf, AVX2-Ganzzahl-Kerne),
`Crawler.Windows` (Overlays pro Monitor, Bildschirmfotos + Windows-OCR, Beobachter, Taskleisten-Symbol,
Einstellungen), `Crawler.RenderTest` (rendert Testbilder unter Linux). Bauen:
`windows/build-release.sh <gemma-3-4b-it-Q3_K_S.gguf> <ausgabeordner>` (Modell von
[unsloth/gemma-3-4b-it-GGUF](https://huggingface.co/unsloth/gemma-3-4b-it-GGUF)).

## Android (eingestellt)

Die Android-Version wird vorerst nicht weiterentwickelt. Letzter Stand: `release/Crawler-2.1.apk`.

### Installieren (Android)

1. `release/Crawler-2.1.apk` aufs Handy laden und installieren (Installation aus unbekannten Quellen erlauben).
2. App **Crawler** öffnen → **Bedienungshilfe einschalten** → „Crawler“ aktivieren.
3. Kommt „Eingeschränkte Einstellung“: *App-Info → ⋮ oben rechts → Eingeschränkte Einstellungen zulassen*,
   dann Schritt 2 wiederholen.

Danach laufen die Spinnen dauerhaft im Vordergrund. An/aus geht in der App oder über die Schnellkachel „Crawler“.

## Wie funktioniert das?

- **Overlay**: Die Bedienungshilfe legt ein durchsichtiges Fenster (`TYPE_ACCESSIBILITY_OVERLAY`) über den ganzen
  Bildschirm. Berührungen gehen durch, die Spinne stört nie.
- **Halt finden** (`AnchorScanner`): Die Bedienungshilfe liest nur die *Positionen* von Elementen. Für Text werden
  über `EXTRA_DATA_TEXT_CHARACTER_LOCATION_KEY` die Zeichenpositionen geholt und zu Wort-Rechtecken zusammengefasst
  (Chrome und normale Textfelder liefern das), sonst wird das ganze Element genommen.
- **Ereignisse**: Tippen, Scrollen, Tastatur-Eingaben und Benachrichtigungen werden nur als „passiert gerade“
  weitergegeben – Inhalte werden nicht gelesen. Lieblingswörter werden nur lokal mit den Wörtern auf dem
  Bildschirm verglichen.
- **V2 Shade** nimmt alle 1,5 s einen Screenshot, verkleinert ihn sofort auf ein grobes Helligkeitsraster und
  verwirft ihn (daher fragt Android bei der Bedienungshilfe nach der Screenshot-Berechtigung).
- **Laufen** (`Spider`, `CrawlerView`): Prozedurale Animation. Jedes Bein hat einen Ruhepunkt relativ zum Körper. Ist der Fuß
  zu weit davon weg, macht er einen Schritt – Nachbarbeine nie gleichzeitig (Wellengang). Das Schrittziel wird
  auf das nächste erreichbare Wort/Icon „eingeschnappt“. Die Beine werden mit 2-Segment-IK gezeichnet
  (Hüfte → Knie → Fuß). Das Gehirn sucht sich immer ein neues Wort/Icon als Ziel, läuft in Schüben dahin und ruht.

Keine Internet-Berechtigung, keine gespeicherten Inhalte.

## Bauen

```
./gradlew assembleRelease          # -> app/build/outputs/apk/release/app-release.apk
./gradlew testDebugUnitTest        # rendert Testbilder nach app/build/crawler-frames
```

Benötigt Android SDK 37 (Android 17). Der Signierschlüssel `app/crawler-release.jks` liegt bewusst im Repo,
damit spätere Builds als Update installiert werden können (nur ein Hobby-Projekt).
