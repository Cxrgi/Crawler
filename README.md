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

## Windows 10 / 11

`release/Crawler-Windows-2.1.exe` herunterladen und starten – keine Installation, .NET ist eingebaut.

- Beim ersten Start meldet Windows evtl. **„Der Computer wurde durch Windows geschützt“** (die EXE ist nicht
  signiert): *Weitere Informationen → Trotzdem ausführen*.
- Crawler sitzt danach im **Infobereich der Taskleiste** (Spinnen-Symbol, evtl. unter dem Pfeil ^).
  Linksklick = Einstellungen, Rechtsklick = Spinnen an/aus, Krabbeln, Beenden.
- Die Spinnen laufen auf dem Hauptbildschirm über allem und halten sich an **Desktop-Icons**, der
  **Taskleiste**, Buttons/Links/Texten im aktiven Fenster und – in Browsern und Dokumenten – an **einzelnen
  Wörtern** fest (über UI Automation, die Windows-Bedienungshilfe-Schnittstelle).
- PC-Gegenstücke zu Android: Klick statt Tippen, Mausrad → Abseilen, Tippen → sie hüpft um den Textcursor,
  Windows-Benachrichtigung → sie rennt nach unten rechts, Leerlauf → sie schläft.
- Akku/Leistung: höchstens 60 Bilder/s, nur der Bereich um die Spinnen wird neu gezeichnet, Ruhetakt mit 10 Hz,
  versteckt bei Vollbild, in ausgewählten Programmen und bei gesperrtem PC.
- Einstellungen: `%APPDATA%\Crawler\settings.json`, Fehlerprotokoll: `%APPDATA%\Crawler\log.txt`.

![Windows](docs/windows-preview.png)

Quellcode unter `windows/`: `Crawler.Core` (Spinnen, plattformunabhängig, SkiaSharp – derselbe Grafik-Kern wie
Android), `Crawler.Windows` (Overlay, UI Automation, Taskleisten-Symbol, Einstellungen), `Crawler.RenderTest`
(rendert Testbilder unter Linux). Bauen: `dotnet publish windows/Crawler.Windows -c Release`.

## Installieren (Android)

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
