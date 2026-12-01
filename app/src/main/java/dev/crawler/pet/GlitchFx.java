package dev.crawler.pet;

import android.graphics.Bitmap;
import android.graphics.BitmapShader;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.ColorMatrix;
import android.graphics.ColorMatrixColorFilter;
import android.graphics.Paint;
import android.graphics.PorterDuff;
import android.graphics.PorterDuffColorFilter;
import android.graphics.Rect;
import android.graphics.RectF;
import android.graphics.Shader;

import java.util.Random;

/**
 * Glitch-Effekte für "Crawler V2 Glitch" im Comic-/Multiversum-Stil:
 * Die Spinne wird in eine Ebene gezeichnet und diese dann zerschnitten, eingefärbt, verpixelt,
 * invertiert, als Farbgeister wiederholt und mit Rasterpunkten, Glitch-Kästchen und Rissen
 * überlagert. Während eines Glitches läuft alles "auf Zweien" (12 Bilder/s), das ruckelt
 * absichtlich wie im Animationsfilm.
 */
final class GlitchFx {
    static final int SLICE = 0, ECHO = 1, PIXEL = 2, INVERT = 3, SHATTER = 4;

    private static final int CYAN = 0xFF00E5FF;
    private static final int MAGENTA = 0xFFFF2D95;
    private static final int YELLOW = 0xFFFFE600;
    private static final float STEP = 1f / 12f; // "auf Zweien"

    private final float density;
    private final Random r = new Random();

    private float timer = 1.2f, burst, stepClock, intensity;
    private int mode;
    private boolean micro, pendingDouble;
    private long seed;
    private boolean layerDirty = true;

    // Ebene (Software-Bitmap, nur während eines Glitches benutzt)
    private Bitmap layer, small;
    private Canvas lc, sc;
    private float layerScale = 1f, layerR, layerX, layerY;

    private final Paint plain = new Paint(Paint.FILTER_BITMAP_FLAG);
    private final Paint pix = new Paint();
    private final Paint cyan = tint(CYAN), magenta = tint(MAGENTA), yellow = tint(YELLOW);
    private final Paint invert = new Paint(Paint.FILTER_BITMAP_FLAG);
    private final Paint box = new Paint();
    private final Paint dots = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF dst = new RectF();
    private final Rect src = new Rect();

    GlitchFx(float density) {
        this.density = density;
        pix.setFilterBitmap(false);
        pix.setAntiAlias(false);
        ColorMatrix m = new ColorMatrix(new float[]{
                -1, 0, 0, 0, 255,
                0, -1, 0, 0, 255,
                0, 0, -1, 0, 255,
                0, 0, 0, 1, 0});
        invert.setColorFilter(new ColorMatrixColorFilter(m));
        // Rasterpunkte (Comic-Halbton)
        int t = Math.max(6, Math.round(5 * density));
        Bitmap tile = Bitmap.createBitmap(t, t, Bitmap.Config.ARGB_8888);
        Canvas tc = new Canvas(tile);
        Paint dp = new Paint(Paint.ANTI_ALIAS_FLAG);
        dp.setColor(Color.WHITE);
        tc.drawCircle(t / 2f, t / 2f, t * 0.3f, dp);
        dots.setShader(new BitmapShader(tile, Shader.TileMode.REPEAT, Shader.TileMode.REPEAT));
    }

    private static Paint tint(int color) {
        Paint p = new Paint(Paint.FILTER_BITMAP_FLAG);
        p.setColorFilter(new PorterDuffColorFilter(color, PorterDuff.Mode.SRC_IN));
        return p;
    }

    boolean active() {
        return burst > 0;
    }

    /** @return true, wenn gerade ein neuer Glitch beginnt */
    boolean update(float dt, boolean asleep) {
        if (asleep) {
            burst = 0;
            release(); // schlafend braucht sie den Speicher nicht
            return false;
        }
        if (burst > 0) {
            burst -= dt;
            stepClock += dt;
            if (stepClock >= STEP) {
                stepClock -= STEP;
                seed = r.nextLong();
                layerDirty = true;
            }
            if (burst <= 0 && pendingDouble) {
                pendingDouble = false;
                timer = 0.08f + r.nextFloat() * 0.15f; // Doppel-Glitch, wirkt "kaputter"
            }
            return false;
        }
        timer -= dt;
        if (timer > 0) return false;
        micro = r.nextFloat() < 0.5f;
        if (micro) {
            start(r.nextBoolean() ? SLICE : PIXEL, 0.06f + r.nextFloat() * 0.1f, 0.45f);
            timer = 0.9f + r.nextFloat() * 1.8f;
        } else {
            float roll = r.nextFloat();
            int m = roll < 0.28f ? SLICE : roll < 0.52f ? ECHO : roll < 0.7f ? SHATTER
                    : roll < 0.86f ? PIXEL : INVERT;
            start(m, 0.25f + r.nextFloat() * 0.55f, 0.75f + r.nextFloat() * 0.6f);
            pendingDouble = r.nextFloat() < 0.35f;
            timer = 2.2f + r.nextFloat() * 4f;
        }
        return true;
    }

    /** Großer Glitch auf Kommando (z.B. beim Teleport-Sprung). */
    void trigger(boolean big) {
        if (big) {
            start(r.nextBoolean() ? ECHO : SHATTER, 0.35f + r.nextFloat() * 0.25f, 1.3f);
        } else {
            start(SLICE, 0.18f, 0.9f);
        }
        timer = Math.max(timer, 1.2f);
    }

    private void start(int m, float len, float inten) {
        mode = m;
        burst = len;
        intensity = inten;
        stepClock = 0;
        seed = r.nextLong();
        layerDirty = true;
    }

    /** Für Schild usw.: aktuelle Zufallsquelle, ändert sich auf Zweien. */
    Random stepRandom(int salt) {
        return new Random(seed * 31 + salt);
    }

    interface Figure {
        void drawFigure(Canvas c);
    }

    /**
     * Zeichnet den Glitch. (cx,cy) = Spinnenmitte, radius = halbe Größe der Ebene, dp = Spinnen-dp.
     */
    void draw(Canvas c, Figure fig, float cx, float cy, float radius, float dp) {
        ensureLayer(radius);
        if (layerDirty) {
            layerDirty = false;
            layerX = cx;
            layerY = cy;
            layer.eraseColor(Color.TRANSPARENT);
            lc.save();
            lc.scale(layerScale, layerScale);
            lc.translate(-(cx - radius), -(cy - radius));
            fig.drawFigure(lc);
            lc.restore();
        }
        Random L = new Random(seed);
        float k = intensity;
        float ox = layerX - radius, oy = layerY - radius;
        float size = radius * 2;

        // Sprung-Wackler: die ganze Figur zuckt
        if (L.nextFloat() < 0.55f) {
            ox += (L.nextFloat() - 0.5f) * 18 * dp * k;
            oy += (L.nextFloat() - 0.5f) * 6 * dp * k;
        }

        // Druck-Versatz: Cyan- und Magenta-Kopie
        float off = (3 + L.nextFloat() * 7) * dp * k;
        drawLayer(c, cyan, ox - off, oy + (L.nextFloat() - 0.5f) * off, size, 200);
        drawLayer(c, magenta, ox + off, oy + (L.nextFloat() - 0.5f) * off, size, 200);

        switch (mode) {
            case ECHO: {
                // Multiversum-Geister: versetzte, eingefärbte Kopien
                Paint[] ghosts = {cyan, magenta, yellow};
                int n = 2 + L.nextInt(3);
                for (int i = 0; i < n; i++) {
                    float gx = (L.nextFloat() - 0.5f) * 60 * dp * k;
                    float gy = (L.nextFloat() - 0.5f) * 34 * dp * k;
                    float gs = 0.85f + L.nextFloat() * 0.35f;
                    float pad = size * (gs - 1) / 2;
                    dst.set(ox + gx - pad, oy + gy - pad, ox + gx + size + pad, oy + gy + size + pad);
                    Paint gp = ghosts[i % 3];
                    gp.setAlpha(110 + L.nextInt(90));
                    c.drawBitmap(layer, null, dst, gp);
                    gp.setAlpha(255);
                }
                drawSlices(c, L, ox, oy, size, dp, k * 0.5f, plain);
                break;
            }
            case PIXEL:
                drawPixelated(c, L, ox, oy, size, dp, k);
                break;
            case INVERT:
                drawSlices(c, L, ox, oy, size, dp, k, L.nextBoolean() ? invert : plain);
                if (L.nextFloat() < 0.6f) drawLayer(c, invert, ox, oy, size, 255);
                break;
            case SHATTER:
                drawShatter(c, L, ox, oy, size, dp, k);
                break;
            default:
                drawSlices(c, L, ox, oy, size, dp, k, plain);
        }

        drawDebris(c, L, layerX, layerY, radius, dp, k);
    }

    private void drawLayer(Canvas c, Paint p, float x, float y, float size, int alpha) {
        int old = p.getAlpha();
        p.setAlpha(alpha);
        dst.set(x, y, x + size, y + size);
        c.drawBitmap(layer, null, dst, p);
        p.setAlpha(old);
    }

    /** Waagrechte Streifen, jeder verschoben, manche eingefärbt oder gestreckt. */
    private void drawSlices(Canvas c, Random L, float ox, float oy, float size, float dp, float k, Paint base) {
        int bands = 5 + L.nextInt(6);
        float y = 0;
        int lh = layer.getHeight();
        for (int i = 0; i < bands && y < size; i++) {
            float h = (i == bands - 1) ? size - y : size / bands * (0.4f + L.nextFloat() * 1.2f);
            h = Math.min(h, size - y);
            float shift = L.nextFloat() < 0.4f ? 0 : (L.nextFloat() - 0.5f) * 34 * dp * k;
            Paint p = base;
            float roll = L.nextFloat();
            if (roll < 0.12f * k) p = cyan;
            else if (roll < 0.24f * k) p = magenta;
            else if (roll < 0.29f * k) p = yellow;
            float stretch = L.nextFloat() < 0.15f * k ? 1.15f + L.nextFloat() * 0.35f : 1f;
            src.set(0, (int) (y / size * lh), layer.getWidth(), (int) ((y + h) / size * lh));
            float w = size * stretch;
            dst.set(ox + shift - (w - size) / 2, oy + y, ox + shift + size + (w - size) / 2, oy + y + h);
            c.drawBitmap(layer, src, dst, p);
            y += h;
        }
    }

    /** Rechteckige Blöcke reißen heraus und landen woanders. */
    private void drawShatter(Canvas c, Random L, float ox, float oy, float size, float dp, float k) {
        drawLayer(c, plain, ox, oy, size, 255);
        int n = 5 + L.nextInt(6);
        int lw = layer.getWidth();
        for (int i = 0; i < n; i++) {
            float bw = (18 + L.nextFloat() * 70) * dp, bh = (6 + L.nextFloat() * 30) * dp;
            float bx = size * 0.15f + L.nextFloat() * (size * 0.7f - bw);
            float by = size * 0.15f + L.nextFloat() * (size * 0.7f - bh);
            float s = lw / size;
            src.set((int) (bx * s), (int) (by * s), (int) ((bx + bw) * s), (int) ((by + bh) * s));
            float dx = (L.nextFloat() - 0.5f) * 46 * dp * k, dy = (L.nextFloat() - 0.5f) * 18 * dp * k;
            dst.set(ox + bx + dx, oy + by + dy, ox + bx + bw + dx, oy + by + bh + dy);
            float roll = L.nextFloat();
            Paint p = roll < 0.25f ? cyan : roll < 0.5f ? magenta : roll < 0.6f ? invert : plain;
            c.drawBitmap(layer, src, dst, p);
        }
    }

    /** Grob verpixelt, mit ein paar scharfen Streifen dazwischen. */
    private void drawPixelated(Canvas c, Random L, float ox, float oy, float size, float dp, float k) {
        float block = (3 + L.nextFloat() * 5 * k) * dp;
        int sw = Math.max(8, (int) (size / block));
        if (small == null || small.getWidth() != sw) {
            if (small != null) small.recycle();
            small = Bitmap.createBitmap(sw, sw, Bitmap.Config.ARGB_8888);
            sc = new Canvas(small);
        }
        small.eraseColor(Color.TRANSPARENT);
        dst.set(0, 0, sw, sw);
        sc.drawBitmap(layer, null, dst, plain);
        dst.set(ox, oy, ox + size, oy + size);
        c.drawBitmap(small, null, dst, pix);
        if (L.nextFloat() < 0.7f) {
            // ein scharfer Streifen schneidet durch
            float y = size * (0.25f + L.nextFloat() * 0.5f), h = size * (0.06f + L.nextFloat() * 0.12f);
            int lh = layer.getHeight();
            src.set(0, (int) (y / size * lh), layer.getWidth(), (int) ((y + h) / size * lh));
            float shift = (L.nextFloat() - 0.5f) * 20 * dp;
            dst.set(ox + shift, oy + y, ox + shift + size, oy + y + h);
            c.drawBitmap(layer, src, dst, plain);
        }
    }

    /** Kästchen, Risse und ein Feld Rasterpunkte rund um die Spinne. */
    private void drawDebris(Canvas c, Random L, float cx, float cy, float radius, float dp, float k) {
        int[] cols = {CYAN, MAGENTA, YELLOW, 0xFF0E0E0E, Color.WHITE};
        int boxes = 2 + L.nextInt(4);
        for (int i = 0; i < boxes; i++) {
            float w = (6 + L.nextFloat() * 40) * dp, h = (3 + L.nextFloat() * 12) * dp;
            float bx = cx + (L.nextFloat() - 0.5f) * radius * 1.4f, by = cy + (L.nextFloat() - 0.5f) * radius * 1.4f;
            box.setColor(cols[L.nextInt(cols.length)]);
            box.setAlpha(150 + L.nextInt(100));
            box.setStyle(L.nextFloat() < 0.35f ? Paint.Style.STROKE : Paint.Style.FILL);
            box.setStrokeWidth(Math.max(1f, 1.2f * density));
            c.drawRect(bx, by, bx + w, by + h, box);
        }
        box.setStyle(Paint.Style.FILL);
        int streaks = 1 + L.nextInt(3);
        for (int i = 0; i < streaks; i++) {
            float w = (40 + L.nextFloat() * 110) * dp * k, h = Math.max(1.5f * density, (1 + L.nextFloat() * 2) * dp);
            float sx = cx + (L.nextFloat() - 0.7f) * radius, sy = cy + (L.nextFloat() - 0.5f) * radius;
            box.setColor(L.nextBoolean() ? CYAN : MAGENTA);
            box.setAlpha(200);
            c.drawRect(sx, sy, sx + w, sy + h, box);
        }
        if (L.nextFloat() < 0.55f * k) {
            float w = (30 + L.nextFloat() * 60) * dp, h = (20 + L.nextFloat() * 50) * dp;
            float bx = cx + (L.nextFloat() - 0.5f) * radius, by = cy + (L.nextFloat() - 0.5f) * radius;
            dots.setColorFilter(new PorterDuffColorFilter(L.nextBoolean() ? MAGENTA : CYAN, PorterDuff.Mode.SRC_IN));
            dots.setAlpha(170);
            c.drawRect(bx, by, bx + w, by + h, dots);
        }
    }

    private void ensureLayer(float radius) {
        float size = radius * 2;
        float scale = Math.min(1f, 1100f / size); // Speicher begrenzen
        int px = Math.max(16, (int) (size * scale));
        if (layer == null || layer.getWidth() != px || layerR != radius) {
            if (layer != null) layer.recycle();
            layer = Bitmap.createBitmap(px, px, Bitmap.Config.ARGB_8888);
            lc = new Canvas(layer);
            layerScale = px / size;
            layerR = radius;
            layerDirty = true;
        }
    }

    /** Speicher freigeben, wenn länger nichts los ist. */
    void release() {
        if (layer != null) {
            layer.recycle();
            layer = null;
        }
        if (small != null) {
            small.recycle();
            small = null;
        }
    }
}
