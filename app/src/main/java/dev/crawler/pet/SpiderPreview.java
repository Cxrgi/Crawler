package dev.crawler.pet;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.RectF;
import android.view.View;

/** Kleines Standbild einer Spinne für die Karten im Menü. */
final class SpiderPreview extends View {
    private final SpiderKind kind;
    private final World world;
    private Spider spider;
    private final Paint bg = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF r = new RectF();
    private final Paint web = new Paint(Paint.ANTI_ALIAS_FLAG);

    SpiderPreview(Context c, SpiderKind kind) {
        super(c);
        this.kind = kind;
        world = new World(c.getResources().getDisplayMetrics().density);
        world.showLabel = false;
        world.hud = false;
        web.setStyle(Paint.Style.STROKE);
        web.setStrokeWidth(Math.max(1f, world.density * 0.8f));
        web.setColor(0x889C9C9C);
    }

    /** V2 und Varianten: kleines Netz im Hintergrund. */
    private void drawWeb(Canvas c) {
        float cx = getWidth() / 2f, cy = getHeight() / 2f, R = Math.min(cx, cy) * 0.95f;
        int n = 9;
        float[] xs = new float[n], ys = new float[n];
        for (int i = 0; i < n; i++) {
            double a = i * Math.PI * 2 / n + 0.2;
            xs[i] = (float) Math.cos(a);
            ys[i] = (float) Math.sin(a);
            c.drawLine(cx, cy, cx + xs[i] * R, cy + ys[i] * R, web);
        }
        for (float f : new float[]{0.35f, 0.6f, 0.85f}) {
            for (int i = 0; i < n; i++) {
                int j = (i + 1) % n;
                c.drawLine(cx + xs[i] * R * f, cy + ys[i] * R * f, cx + xs[j] * R * f, cy + ys[j] * R * f, web);
            }
        }
    }

    @Override
    protected void onSizeChanged(int w, int h, int ow, int oh) {
        world.width = w;
        world.height = h;
        // Spannweite ~ 200dp * scale -> in die Kachel einpassen
        world.scale = Math.min(w, h) / (world.density * 205f);
        spider = new Spider(kind, world);
        spider.place(w / 2f, h / 2f + 4 * world.density, (float) (-Math.PI / 2));
    }

    @Override
    protected void onDraw(Canvas c) {
        float rad = 6 * world.density;
        r.set(0, 0, getWidth(), getHeight());
        bg.setColor(kind.adaptive ? 0xFF16161A : 0xFFF4F4F0);
        c.drawRoundRect(r, rad, rad, bg);
        if (spider == null) return;
        if (kind.v2) drawWeb(c);
        if (kind.adaptive) {
            // links hell mit schwarzer Spinne, rechts dunkel mit weißer – sie passt sich an
            c.save();
            c.clipRect(0, 0, getWidth() / 2f, getHeight());
            bg.setColor(0xFFF4F4F0);
            c.drawRoundRect(r, rad, rad, bg);
            spider.setLightMix(0);
            spider.draw(c);
            c.restore();
            c.save();
            c.clipRect(getWidth() / 2f, 0, getWidth(), getHeight());
            spider.setLightMix(1);
            spider.draw(c);
            c.restore();
        } else {
            spider.draw(c);
        }
    }
}
