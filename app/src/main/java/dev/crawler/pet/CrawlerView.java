package dev.crawler.pet;

import android.content.Context;
import android.content.res.Configuration;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.view.Choreographer;
import android.view.View;

import java.util.ArrayList;
import java.util.Iterator;
import java.util.List;

/**
 * Das durchsichtige Overlay über dem ganzen Bildschirm. Hält alle aktiven Spinnen.
 *
 * Akku: Solange sich etwas bewegt, wird mit höchstens ~60 Bildern/s gezeichnet. Ruhen alle
 * Spinnen, schaltet die Schleife auf einen sparsamen 10-Hz-Takt um und zeichnet nur noch neu,
 * wenn sich wirklich etwas ändert (Zzz, verblassende Fäden). Sonst: gar nichts.
 */
final class CrawlerView extends View implements Choreographer.FrameCallback {
    private static final long MIN_FRAME_NS = 15_500_000L; // ~60 fps, auch auf 120-Hz-Displays
    private static final long IDLE_TICK_MS = 100;

    final World world;
    private boolean running, idle;
    private long lastNs, lastIdleMs;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Runnable idleTick = this::idleTick;
    private final int[] loc = new int[2];
    private final Paint silkPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint silkDot = new Paint(Paint.ANTI_ALIAS_FLAG);

    CrawlerView(Context c) {
        super(c);
        world = new World(c.getResources().getDisplayMetrics().density);
        setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
        silkPaint.setStyle(Paint.Style.STROKE);
        silkPaint.setStrokeWidth(Math.max(1f, 0.9f * world.density));
        silkDot.setColor(0xFF9C9C9C);
        updateSystemDark(c.getResources().getConfiguration());
    }

    void updateSystemDark(Configuration cfg) {
        world.systemDark = (cfg.uiMode & Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES;
    }

    // ------------------------------------------------------------ Spinnen verwalten
    void setActive(List<Integer> ids) {
        Iterator<Spider> it = world.spiders.iterator();
        while (it.hasNext()) if (!ids.contains(it.next().kind.id)) it.remove();
        for (int id : ids) {
            boolean have = false;
            for (Spider s : world.spiders) if (s.kind.id == id) have = true;
            if (!have) spawn(SpiderKind.byId(id));
        }
        wakeLoop();
        invalidate();
    }

    private void spawn(SpiderKind kind) {
        Spider s = new Spider(kind, world);
        world.spiders.add(s);
        if (world.width > 0) placeSpider(s);
    }

    private void placeSpider(Spider s) {
        float m = 60 * world.density;
        float px = world.width / 2f, py = world.height * 0.55f;
        for (int tries = 0; tries < 20; tries++) {
            px = m + world.rnd.nextFloat() * (world.width - 2 * m);
            py = m * 2 + world.rnd.nextFloat() * (world.height - 4 * m);
            boolean free = true;
            for (Spider o : world.spiders) {
                if (o != s && Spider.dist(px, py, o.x, o.y) < 180 * world.density) free = false;
            }
            if (free) break;
        }
        s.place(px, py, (float) (world.rnd.nextFloat() * Math.PI * 2 - Math.PI));
    }

    void setLook(int scalePercent, int speedPercent, boolean label, boolean hud) {
        world.scale = Math.max(0.3f, scalePercent / 100f);
        world.speed = Math.max(0.3f, speedPercent / 100f);
        world.showLabel = label;
        world.hud = hud;
        for (Spider s : world.spiders) s.geometry();
        wakeLoop();
        invalidate();
    }

    boolean hasSpiders() {
        return !world.spiders.isEmpty();
    }

    boolean allAsleep() {
        if (world.spiders.isEmpty()) return true;
        for (Spider s : world.spiders) if (s.state != Spider.SLEEP) return false;
        return true;
    }

    boolean needsLuminance() {
        for (Spider s : world.spiders) if (s.kind.adaptive && s.state != Spider.SLEEP) return true;
        return false;
    }

    // ------------------------------------------------------------ Ereignisse von der Bedienungshilfe
    void setScan(AnchorScanner.Result res) {
        if (res.anchors == null) return;
        getLocationOnScreen(loc);
        world.offX = loc[0];
        world.offY = loc[1];
        List<Anchor> list = new ArrayList<>(res.anchors.size());
        for (Anchor a : res.anchors) list.add(a.offset(-loc[0], -loc[1]));
        world.anchors = list;
        world.ime = res.ime == null ? null : shifted(res.ime);
        world.status = res.status == null ? null : shifted(res.status);
        for (Spider s : world.spiders) s.revalidateGrips(list);
        wakeLoop();
    }

    private android.graphics.RectF shifted(android.graphics.RectF r) {
        android.graphics.RectF n = new android.graphics.RectF(r);
        n.offset(-loc[0], -loc[1]);
        return n;
    }

    void onUserActivity() {
        world.lastUserActivity = SystemClock.uptimeMillis();
        wakeLoop();
    }

    void onTap(float sx, float sy) {
        getLocationOnScreen(loc);
        for (Spider s : world.spiders) s.onTap(sx - loc[0], sy - loc[1]);
        wakeLoop();
    }

    void onScroll() {
        world.fadeSilk();
        for (Spider s : world.spiders) s.onScroll();
        wakeLoop();
    }

    void onTyping() {
        for (Spider s : world.spiders) s.onTyping();
        wakeLoop();
    }

    void onNotification() {
        for (Spider s : world.spiders) s.onNotification();
        wakeLoop();
    }

    void onWindowChanged() {
        world.fadeSilk();
        wakeLoop();
    }

    void setLuminance(float[] grid, int cols, int rows, float cell) {
        world.setLuminance(grid, cols, rows, cell);
        wakeLoop();
    }

    // ------------------------------------------------------------ Schleife
    void start() {
        if (running) return;
        running = true;
        idle = false;
        lastNs = 0;
        Choreographer.getInstance().postFrameCallback(this);
    }

    void stop() {
        running = false;
        idle = false;
        Choreographer.getInstance().removeFrameCallback(this);
        handler.removeCallbacks(idleTick);
    }

    private void wakeLoop() {
        if (running && idle) {
            handler.removeCallbacks(idleTick);
            idle = false;
            lastNs = 0;
            Choreographer.getInstance().postFrameCallback(this);
        }
    }

    @Override
    public void doFrame(long now) {
        if (!running || idle) return;
        if (lastNs != 0 && now - lastNs < MIN_FRAME_NS) {
            Choreographer.getInstance().postFrameCallback(this);
            return;
        }
        float dt = lastNs == 0 ? 1f / 60 : (now - lastNs) / 1e9f;
        lastNs = now;
        step(Math.min(dt, 0.05f));
        invalidate();
        if (busy()) {
            Choreographer.getInstance().postFrameCallback(this);
        } else {
            idle = true;
            lastIdleMs = SystemClock.uptimeMillis();
            handler.postDelayed(idleTick, IDLE_TICK_MS);
        }
    }

    private void idleTick() {
        if (!running || !idle) return;
        long now = SystemClock.uptimeMillis();
        float dt = Math.min((now - lastIdleMs) / 1000f, 0.25f);
        lastIdleMs = now;
        step(dt);
        if (busy()) {
            idle = false;
            lastNs = 0;
            invalidate();
            Choreographer.getInstance().postFrameCallback(this);
            return;
        }
        boolean redraw = !world.silks.isEmpty();
        for (Spider s : world.spiders) redraw |= s.wantsIdleRedraw();
        if (redraw) invalidate();
        handler.postDelayed(idleTick, IDLE_TICK_MS);
    }

    void step(float dt) {
        if (world.width <= 0) return;
        world.updateSilk(dt);
        for (Spider s : world.spiders) s.update(dt);
    }

    private boolean busy() {
        if (world.silkGrowing()) return true;
        for (Spider s : world.spiders) if (s.isBusy()) return true;
        return false;
    }

    @Override
    protected void onSizeChanged(int w, int h, int ow, int oh) {
        super.onSizeChanged(w, h, ow, oh);
        boolean first = world.width <= 0;
        world.width = w;
        world.height = h;
        for (Spider s : world.spiders) {
            if (first) placeSpider(s);
            else s.place(Spider.clamp(s.x, 40 * world.density, w - 40 * world.density),
                    Spider.clamp(s.y, 40 * world.density, h - 40 * world.density), s.heading);
        }
        wakeLoop();
    }

    @Override
    protected void onDraw(Canvas c) {
        if (world.width <= 0) return;
        for (World.Silk s : world.silks) {
            float p = s.progress();
            if (p <= 0) continue;
            int a = (int) (200 * s.alpha());
            silkPaint.setColor((a << 24) | 0x9C9C9C);
            float ex = s.ax + (s.bx - s.ax) * p, ey = s.ay + (s.by - s.ay) * p;
            c.drawLine(s.ax, s.ay, ex, ey, silkPaint);
            if (p >= 1) {
                silkDot.setAlpha(a);
                c.drawCircle(s.bx, s.by, 1.4f * world.density, silkDot);
            }
        }
        for (Spider s : world.spiders) s.draw(c);
    }
}
