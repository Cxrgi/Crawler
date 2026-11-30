package dev.crawler.pet;

import android.content.Context;
import android.content.SharedPreferences;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

/** Gemeinsame Einstellungen zwischen App-Oberfläche, Kachel und Bedienungshilfe. */
final class Prefs {
    static final String FILE = "crawler";
    static final String ENABLED = "enabled";   // Spinnen sichtbar / laufen
    static final String SCALE = "scale";       // Größe in Prozent (40..160)
    static final String SPEED = "speed";       // Tempo in Prozent (40..220)
    static final String LABEL = "label";       // blaues CRAWLER/0x Schild
    static final String HUD = "hud";           // Rahmen um gegriffene Wörter/Icons
    static final String ACTIVE = "active";     // aktive Spinnen, z.B. "1,3"
    static final String TAP = "tap";           // reagiert aufs Tippen
    static final String FS_HIDE = "fs_hide";   // bei Vollbild verstecken
    static final String BLOCKED = "blocked";   // Apps ohne Spinnen (Paketnamen)
    static final String FAVS = "favs";         // Lieblingswörter, mit Komma getrennt

    static final int DEFAULT_SCALE = 80;
    static final int DEFAULT_SPEED = 100;
    static final String DEFAULT_FAVS = "Spinne, Crawler, Netz, Fliege, Bug, Web, Käfer, Kaffee";

    private Prefs() {}

    static SharedPreferences get(Context c) {
        return c.getSharedPreferences(FILE, Context.MODE_PRIVATE);
    }

    static List<Integer> activeIds(SharedPreferences p) {
        String s = p.getString(ACTIVE, "1");
        List<Integer> out = new ArrayList<>();
        for (String part : s.split(",")) {
            try {
                int id = Integer.parseInt(part.trim());
                if (SpiderKind.byId(id) != null && !out.contains(id)) out.add(id);
            } catch (NumberFormatException ignored) { }
        }
        Collections.sort(out);
        return out;
    }

    static void setActive(SharedPreferences p, int id, boolean on) {
        List<Integer> ids = activeIds(p);
        if (on && !ids.contains(id)) ids.add(id);
        if (!on) ids.remove(Integer.valueOf(id));
        Collections.sort(ids);
        StringBuilder sb = new StringBuilder();
        for (int i : ids) {
            if (sb.length() > 0) sb.append(',');
            sb.append(i);
        }
        p.edit().putString(ACTIVE, sb.toString()).apply();
    }

    static Set<String> favourites(SharedPreferences p) {
        Set<String> out = new HashSet<>();
        for (String s : p.getString(FAVS, DEFAULT_FAVS).split("[,;\\n]")) {
            String t = s.trim().toLowerCase(Locale.ROOT);
            if (t.length() >= 2) out.add(t);
        }
        return out;
    }

    static Set<String> blocked(SharedPreferences p) {
        return new HashSet<>(p.getStringSet(BLOCKED, Collections.emptySet()));
    }
}
