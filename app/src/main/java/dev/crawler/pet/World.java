package dev.crawler.pet;

import android.graphics.RectF;
import android.os.SystemClock;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Calendar;
import java.util.Collections;
import java.util.Iterator;
import java.util.List;
import java.util.Random;

/** Alles, was die Spinnen über den Bildschirm wissen und miteinander teilen. */
final class World {
    final float density;
    float scale = Prefs.DEFAULT_SCALE / 100f;
    float speed = Prefs.DEFAULT_SPEED / 100f;
    boolean showLabel = true, hud = true;
    int width, height;

    List<Anchor> anchors = Collections.emptyList();
    RectF ime, status;
    boolean systemDark;

    final List<Spider> spiders = new ArrayList<>();
    final List<Silk> silks = new ArrayList<>();
    final Random rnd = new Random();

    long lastUserActivity = SystemClock.uptimeMillis();

    // Helligkeitsraster des Bildschirms (nur für V3), Bildschirmkoordinaten
    private float[] lum;
    private int lumCols, lumRows;
    private float lumCell;
    private long lumTime;
    float offX, offY; // Lage des Overlays auf dem Bildschirm

    World(float density) {
        this.density = density;
    }

    float idleSeconds() {
        return (SystemClock.uptimeMillis() - lastUserActivity) / 1000f;
    }

    /** Nachts schläft sie schneller ein. */
    float sleepThreshold() {
        int h = Calendar.getInstance().get(Calendar.HOUR_OF_DAY);
        return (h >= 22 || h < 6) ? 20f : 60f;
    }

    void setLuminance(float[] grid, int cols, int rows, float cell) {
        lum = grid;
        lumCols = cols;
        lumRows = rows;
        lumCell = cell;
        lumTime = SystemClock.uptimeMillis();
    }

    /** Median-Helligkeit (0..1) im Ring um (x,y) – die Spinne selbst liegt in der Mitte. -1 = unbekannt. */
    float lumAround(float x, float y, float radius) {
        float[] g = lum;
        if (g == null || SystemClock.uptimeMillis() - lumTime > 6000) return -1;
        float sx = x + offX, sy = y + offY;
        int c0 = Math.max(0, (int) ((sx - radius) / lumCell)), c1 = Math.min(lumCols - 1, (int) ((sx + radius) / lumCell));
        int r0 = Math.max(0, (int) ((sy - radius) / lumCell)), r1 = Math.min(lumRows - 1, (int) ((sy + radius) / lumCell));
        float[] vals = new float[Math.max(1, (c1 - c0 + 1) * (r1 - r0 + 1))];
        int n = 0;
        float inner = radius * 0.4f;
        for (int r = r0; r <= r1; r++) {
            for (int c = c0; c <= c1; c++) {
                float cx = (c + 0.5f) * lumCell, cy = (r + 0.5f) * lumCell;
                float d = (float) Math.hypot(cx - sx, cy - sy);
                if (d < inner || d > radius) continue;
                vals[n++] = g[r * lumCols + c];
            }
        }
        if (n == 0) return -1;
        Arrays.sort(vals, 0, n);
        return vals[n / 2];
    }

    // ------------------------------------------------------------ Fäden
    static final class Silk {
        float ax, ay, bx, by, age, life, delay, grow, fade = 4f;

        float progress() {
            if (grow <= 0) return age >= delay ? 1 : 0;
            return Math.max(0, Math.min(1, (age - delay) / grow));
        }

        float alpha() {
            return Math.min(1, Math.max(0, (life - age) / fade));
        }
    }

    void addSilk(float ax, float ay, float bx, float by, float delay, float grow, float life) {
        if (Math.hypot(bx - ax, by - ay) < 6 * density) return;
        Silk s = new Silk();
        s.ax = ax;
        s.ay = ay;
        s.bx = bx;
        s.by = by;
        s.delay = delay;
        s.grow = grow;
        s.life = life;
        silks.add(s);
        while (silks.size() > 80) silks.remove(0);
    }

    void updateSilk(float dt) {
        Iterator<Silk> it = silks.iterator();
        while (it.hasNext()) {
            Silk s = it.next();
            s.age += dt;
            if (s.age > s.life) it.remove();
        }
    }

    boolean silkGrowing() {
        for (Silk s : silks) if (s.progress() < 1) return true;
        return false;
    }

    /** Inhalt hat sich verschoben: Fäden hängen jetzt falsch, schnell ausblenden. */
    void fadeSilk() {
        for (Silk s : silks) {
            if (s.life - s.age > 1.2f) {
                s.life = s.age + 1.2f;
                s.fade = 1.2f;
            }
        }
    }
}
