package dev.crawler.pet;

import static org.junit.Assert.assertTrue;

import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.RectF;
import android.os.SystemClock;
import android.view.View;

import androidx.test.core.app.ApplicationProvider;

import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.GraphicsMode;

import java.io.File;
import java.io.FileOutputStream;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;
import java.util.Random;

/**
 * Lässt die Spinnen über einen künstlichen "Bildschirm" laufen und speichert Einzelbilder
 * (nur zur optischen Kontrolle, Ausgabe in app/build/crawler-frames).
 */
@RunWith(RobolectricTestRunner.class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = 35, qualifiers = "w411dp-h891dp-xxhdpi")
public class CrawlerRenderTest {
    static final int W = 1080, H = 2340;
    final File dir = new File("build/crawler-frames");
    final Bitmap bmp = Bitmap.createBitmap(W, H, Bitmap.Config.ARGB_8888);
    final Canvas c = new Canvas(bmp);
    boolean darkLower;

    private CrawlerView makeView(Integer... ids) {
        CrawlerView v = new CrawlerView(ApplicationProvider.getApplicationContext());
        v.setLook(80, 100, true, true);
        v.setActive(Arrays.asList(ids));
        v.measure(View.MeasureSpec.makeMeasureSpec(W, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(H, View.MeasureSpec.EXACTLY));
        v.layout(0, 0, W, H);
        return v;
    }

    private List<Anchor> screen(RectF ime) {
        List<Anchor> anchors = new ArrayList<>();
        Random r = new Random(7);
        for (int row = 0; row < 4; row++)
            for (int col = 0; col < 4; col++) {
                float cx = 135 + col * 270, cy = 300 + row * 300;
                anchors.add(new Anchor(new RectF(cx - 80, cy - 80, cx + 80, cy + 80), Anchor.ITEM));
            }
        int words = 0;
        for (int line = 0; line < 14; line++) {
            float y = 1500 + line * 58, x = 60;
            while (x < W - 120) {
                float ww = 40 + r.nextInt(170);
                if (x + ww > W - 60) break;
                Anchor a = new Anchor(new RectF(x, y, x + ww, y + 34), Anchor.WORD);
                if (words++ == 37) { a.fav = true; a.text = "Spinne"; }
                anchors.add(a);
                x += ww + 26;
            }
        }
        if (ime != null) {
            for (int rr = 0; rr < 4; rr++)
                for (int cc = 0; cc < 10; cc++) {
                    float kw = W / 10f, kh = (ime.height() * 0.78f) / 4, top = ime.top + ime.height() * 0.22f;
                    anchors.add(new Anchor(new RectF(cc * kw + 8, top + rr * kh + 8, cc * kw + kw - 8, top + rr * kh + kh - 8), Anchor.KEY));
                }
        }
        return anchors;
    }

    private void scan(CrawlerView v, List<Anchor> anchors, RectF ime) {
        AnchorScanner.Result res = new AnchorScanner.Result();
        res.anchors = anchors;
        res.ime = ime;
        res.status = new RectF(0, 0, W, 80);
        v.setScan(res);
    }

    private void frame(CrawlerView v, List<Anchor> anchors, RectF ime, String name) throws Exception {
        c.drawColor(Color.WHITE);
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        if (darkLower) {
            p.setColor(0xFF141418);
            c.drawRect(0, H / 2f, W, H, p);
        }
        p.setColor(0xFFDDDDDD);
        c.drawRect(0, 0, W, 80, p);
        if (ime != null) {
            p.setColor(0xFFE4E6EB);
            c.drawRect(ime, p);
        }
        for (Anchor a : anchors) {
            if (a.kind == Anchor.ITEM) {
                p.setColor(Color.HSVToColor(new float[]{(a.r.left + a.r.top) % 360, 0.5f, 0.95f}));
                c.drawRoundRect(a.r, 40, 40, p);
            } else if (a.kind == Anchor.KEY) {
                p.setColor(Color.WHITE);
                c.drawRoundRect(a.r, 12, 12, p);
            } else {
                p.setColor(a.fav ? 0xFFFF9DB5 : (darkLower && a.r.top > H / 2f ? 0xFF55555C : 0xFFB8B8B8));
                c.drawRect(a.r.left, a.r.top + 6, a.r.right, a.r.bottom - 6, p);
            }
        }
        v.draw(c);
        try (FileOutputStream out = new FileOutputStream(new File(dir, name + ".png"))) {
            bmp.compress(Bitmap.CompressFormat.PNG, 100, out);
        }
    }

    private void run(CrawlerView v, float seconds) {
        for (int i = 0; i < seconds * 60; i++) v.step(1f / 60);
    }

    @Test
    public void allSpiders() throws Exception {
        dir.mkdirs();
        CrawlerView v = makeView(1, 2, 3, 4);
        List<Anchor> anchors = screen(null);
        scan(v, anchors, null);
        int saved = 0;
        for (int f = 0; f < 60 * 40; f++) {
            v.world.lastUserActivity = SystemClock.uptimeMillis(); // wach halten
            v.step(1f / 60);
            if (f % 100 == 0) frame(v, anchors, null, String.format("all_%03d", saved++));
        }
        assertTrue(saved > 0);
    }

    @Test
    public void v2Moods() throws Exception {
        dir.mkdirs();
        CrawlerView v = makeView(2);
        List<Anchor> anchors = screen(null);
        scan(v, anchors, null);
        v.world.lastUserActivity = SystemClock.uptimeMillis();
        run(v, 10);
        frame(v, anchors, null, "v2_a_walk");
        // Abseilen
        Spider s = v.world.spiders.get(0);
        s.place(540, 700, 0);
        for (int i = 0; i < 20 && s.state != Spider.RAPPEL; i++) s.onScroll();
        run(v, 0.5f);
        frame(v, anchors, null, "v2_b_rappel1");
        run(v, 1.0f);
        frame(v, anchors, null, "v2_c_rappel2");
        run(v, 3f);
        frame(v, anchors, null, "v2_d_rappel_end");
        // Benachrichtigung
        v.onNotification();
        run(v, 3f);
        frame(v, anchors, null, "v2_e_notify");
        // Tastatur
        RectF ime = new RectF(0, H - 820, W, H - 60);
        List<Anchor> withKeys = screen(ime);
        scan(v, withKeys, ime);
        run(v, 4f);
        for (int i = 0; i < 12; i++) {
            v.onTyping();
            run(v, 0.4f);
        }
        frame(v, withKeys, ime, "v2_f_keyboard");
        scan(v, anchors, null);
        run(v, 3f);
        // Schlafen
        v.world.lastUserActivity = SystemClock.uptimeMillis() - 120_000;
        run(v, 8f);
        frame(v, anchors, null, "v2_g_sleep");
        v.onUserActivity();
        run(v, 2f);
        frame(v, anchors, null, "v2_h_wake");
    }

    @Test
    public void webAndFav() throws Exception {
        dir.mkdirs();
        CrawlerView v = makeView(2);
        List<Anchor> anchors = screen(null);
        scan(v, anchors, null);
        int saved = 0;
        for (int f = 0; f < 60 * 60; f++) {
            v.world.lastUserActivity = SystemClock.uptimeMillis();
            v.step(1f / 60);
            if (f % 120 == 0) frame(v, anchors, null, String.format("web_%03d", saved++));
        }
    }

    @Test
    public void v3DarkLight() throws Exception {
        dir.mkdirs();
        darkLower = true;
        CrawlerView v = makeView(3);
        List<Anchor> anchors = screen(null);
        scan(v, anchors, null);
        int cell = 36, cols = W / cell, rows = H / cell;
        float[] grid = new float[cols * rows];
        for (int r = 0; r < rows; r++)
            for (int cc = 0; cc < cols; cc++) grid[r * cols + cc] = r * cell > H / 2 ? 0.08f : 0.95f;
        Spider s = v.world.spiders.get(0);
        s.place(540, 1700, 0);
        int saved = 0;
        for (int f = 0; f < 60 * 30; f++) {
            v.world.lastUserActivity = SystemClock.uptimeMillis();
            if (f % 30 == 0) v.setLuminance(grid, cols, rows, cell);
            v.step(1f / 60);
            if (f % 150 == 0) frame(v, anchors, null, String.format("v3_%03d", saved++));
        }
        darkLower = false;
    }

    @Test
    public void v4Glitch() throws Exception {
        dir.mkdirs();
        CrawlerView v = makeView(4);
        List<Anchor> anchors = screen(null);
        scan(v, anchors, null);
        int saved = 0;
        for (int f = 0; f < 60 * 30 && saved < 12; f++) {
            v.world.lastUserActivity = SystemClock.uptimeMillis();
            v.step(1f / 60);
            if (f % 37 == 0) frame(v, anchors, null, String.format("v4_%03d", saved++));
        }
    }

    @Test
    public void glitchBursts() throws Exception {
        dir.mkdirs();
        CrawlerView v = makeView(4);
        List<Anchor> anchors = screen(null);
        scan(v, anchors, null);
        Spider s = v.world.spiders.get(0);
        int saved = 0, active = 0;
        for (int f = 0; f < 60 * 90 && saved < 30; f++) {
            v.world.lastUserActivity = SystemClock.uptimeMillis();
            v.step(1f / 60);
            if (s.glitching() && (active++ % 4 == 0)) {
                frame(v, anchors, null, "tmp");
                Bitmap crop = Bitmap.createBitmap(bmp,
                        (int) Math.max(0, Math.min(W - 700, s.x - 350)),
                        (int) Math.max(0, Math.min(H - 700, s.y - 350)), 700, 700);
                try (FileOutputStream out = new FileOutputStream(new File(dir, String.format("glitch_%03d.png", saved++)))) {
                    crop.compress(Bitmap.CompressFormat.PNG, 100, out);
                }
            }
        }
        assertTrue(saved > 5);
    }

    @Test
    public void previews() throws Exception {
        dir.mkdirs();
        Bitmap b = Bitmap.createBitmap(4 * 300, 300, Bitmap.Config.ARGB_8888);
        Canvas cc = new Canvas(b);
        cc.drawColor(Color.WHITE);
        for (int i = 0; i < SpiderKind.ALL.length; i++) {
            SpiderPreview p = new SpiderPreview(ApplicationProvider.getApplicationContext(), SpiderKind.ALL[i]);
            p.measure(View.MeasureSpec.makeMeasureSpec(276, View.MeasureSpec.EXACTLY),
                    View.MeasureSpec.makeMeasureSpec(276, View.MeasureSpec.EXACTLY));
            p.layout(0, 0, 276, 276);
            cc.save();
            cc.translate(i * 300 + 12, 12);
            p.draw(cc);
            cc.restore();
        }
        try (FileOutputStream out = new FileOutputStream(new File(dir, "previews.png"))) {
            b.compress(Bitmap.CompressFormat.PNG, 100, out);
        }
    }

    @Test
    public void menuScreenshot() throws Exception {
        dir.mkdirs();
        android.app.Activity a = org.robolectric.Robolectric.buildActivity(MainActivity.class).setup().get();
        View root = a.getWindow().getDecorView();
        root.measure(View.MeasureSpec.makeMeasureSpec(1080, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(2340, View.MeasureSpec.EXACTLY));
        root.layout(0, 0, 1080, 2340);
        View content = ((android.view.ViewGroup) a.findViewById(android.R.id.content)).getChildAt(0);
        View inner = ((android.view.ViewGroup) content).getChildAt(0);
        inner.measure(View.MeasureSpec.makeMeasureSpec(1080, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED));
        inner.layout(0, 0, 1080, inner.getMeasuredHeight());
        Bitmap b = Bitmap.createBitmap(1080, Math.min(6000, inner.getMeasuredHeight()), Bitmap.Config.ARGB_8888);
        Canvas cc = new Canvas(b);
        cc.drawColor(Color.WHITE);
        inner.draw(cc);
        try (FileOutputStream out = new FileOutputStream(new File(dir, "menu.png"))) {
            b.compress(Bitmap.CompressFormat.PNG, 100, out);
        }
    }
}
