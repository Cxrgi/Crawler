package dev.crawler.pet;

import android.content.Context;
import android.content.SharedPreferences;

/** Gemeinsame Einstellungen zwischen App-Oberfläche, Kachel und Bedienungshilfe. */
final class Prefs {
    static final String FILE = "crawler";
    static final String ENABLED = "enabled";   // Spinne sichtbar / läuft
    static final String SCALE = "scale";       // Größe in Prozent (40..160)
    static final String SPEED = "speed";       // Tempo in Prozent (40..220)
    static final String LABEL = "label";       // blaues CRAWLER/02 Schild
    static final String HUD = "hud";           // Rahmen um gegriffene Wörter/Icons

    static final int DEFAULT_SCALE = 80;
    static final int DEFAULT_SPEED = 100;

    private Prefs() {}

    static SharedPreferences get(Context c) {
        return c.getSharedPreferences(FILE, Context.MODE_PRIVATE);
    }
}
