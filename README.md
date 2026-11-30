# CRAWLER/02

Ein Bildschirm-Haustier für Android: eine schwarze Spinne mit acht Beinen, die über alles drüber krabbelt
(Startbildschirm, Browser, jede App). Ihre Füße halten sich an echten Dingen auf dem Bildschirm fest:
an **App-Icons**, **Buttons** und an **einzelnen Wörtern**. Sonst kann sie nichts.

![Vorschau](docs/preview.png)

## Installieren

1. `release/Crawler-1.0.apk` aufs Handy laden und installieren (Installation aus unbekannten Quellen erlauben).
2. App **Crawler** öffnen → **Bedienungshilfe einschalten** → „Crawler“ aktivieren.
3. Kommt „Eingeschränkte Einstellung“: *App-Info → ⋮ oben rechts → Eingeschränkte Einstellungen zulassen*,
   dann Schritt 2 wiederholen.

Danach läuft sie dauerhaft im Vordergrund. An/aus geht in der App oder über die Schnellkachel „Crawler“.

## Wie funktioniert das?

- **Overlay**: Die Bedienungshilfe legt ein durchsichtiges Fenster (`TYPE_ACCESSIBILITY_OVERLAY`) über den ganzen
  Bildschirm. Berührungen gehen durch, die Spinne stört nie.
- **Halt finden** (`AnchorScanner`): Die Bedienungshilfe liest nur die *Positionen* von Elementen. Für Text werden
  über `EXTRA_DATA_TEXT_CHARACTER_LOCATION_KEY` die Zeichenpositionen geholt und zu Wort-Rechtecken zusammengefasst
  (Chrome und normale Textfelder liefern das), sonst wird das ganze Element genommen.
- **Laufen** (`CrawlerView`): Prozedurale Animation. Jedes Bein hat einen Ruhepunkt relativ zum Körper. Ist der Fuß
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
