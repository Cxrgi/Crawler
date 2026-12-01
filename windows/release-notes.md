## Crawler für Windows 10/11

**Welche Datei?**
- **`Crawler-Windows-<Version>.exe`** (2 GB): mit eingebauter KI. V3 formuliert ihre Gedanken selbst – offline, mit einem eingebauten Sprachmodell (Gemma 3 4B).
- **`Crawler-Augen.gguf`** (850 MB, optional): die Augen. In denselben Ordner wie die EXE legen – dann schaut V3 ab und zu auf den Bildschirm und kommentiert, was sie sieht. (Eigene Datei, weil GitHub nur 2 GB pro Datei erlaubt.)
- **`Crawler-Windows-<Version>-ohne-KI.exe`** (60 MB): alles andere gleich, Gedanken aus festen Sprüchen.

Einfach starten, keine Installation. Es wird nichts heruntergeladen oder entpackt – das Modell wird direkt aus der EXE gelesen. Beim ersten Start evtl. „Der Computer wurde durch Windows geschützt“ → *Weitere Informationen → Trotzdem ausführen*.

**Neu in 5.0 – Augen:** V3 kann deinen Bildschirm sehen. Alle 2,5–5 Minuten macht sie ein Foto von dem Monitor, auf dem sie sitzt; das eingebaute Bildmodell (Gemma 3 Vision, läuft komplett auf deinem PC) beschreibt, was zu sehen ist, und die Spinne kommentiert ein konkretes Detail – z. B. eine Fehlermeldung im Code oder eine Nachricht im Chat. Das Foto bleibt nur im Arbeitsspeicher, nichts wird gespeichert oder verschickt. Bei Fenstern mit Passwort, Banking, Login oder Inkognito im Titel und auf Akku schaut sie nicht hin. Ein Blick dauert je nach Prozessor ca. 15–60 s im Hintergrund (niedrige Priorität). Abschaltbar unter Einstellungen → V3 Smart → „Augen“; ohne die Datei läuft alles wie bisher.

**Neu in 4.1:** Die KI-Gedanken sind abwechslungsreicher und reden nicht mehr dauernd übers Essen – sie wechseln das Thema (Fenstertitel, Programm, Wörter, Uhrzeit, dein Mensch, sie selbst), merken sich ihre letzten Gedanken und würfeln neu, wenn sich etwas wiederholt.

**Neu seit 3.0**
- KI-Gedanken für V3 (Einstellungen → „V3 Smart“ → Gedankenblasen + KI). Ein Gedanke dauert ein paar Sekunden im Hintergrund, ca. 2 GB Arbeitsspeicher, Prozessor mit AVX2 nötig.
- Spinnen können zwischen Monitoren wechseln.

**Hinweis:** Diese Version wurde unter Linux gebaut und getestet (Spinnen, Bildanalyse, KI-Engine). Auf einem echten Windows-PC ist sie noch nicht ausprobiert. Probleme bitte mit dem Inhalt von `%APPDATA%\Crawler\log.txt` und der Statuszeile aus den Einstellungen melden.

*Gemma is provided under and subject to the Gemma Terms of Use found at https://ai.google.dev/gemma/terms.*

