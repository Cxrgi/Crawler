package dev.crawler.pet;

import static org.junit.Assert.assertTrue;

import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.RectF;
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
import java.util.List;
import java.util.Random;

/**
 * Lässt die Spinne über einen künstlichen "Bildschirm" aus Wörtern und Icons laufen und
 * speichert Einzelbilder (nur zur optischen Kontrolle, Ausgabe in build/crawler-frames).
 */
@RunWith(RobolectricTestRunner.class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = 35, qualifiers = "w411dp-h891dp-xxhdpi")
public class CrawlerRenderTest {

    @Test
    public void crawlsAndGrips() throws Exception {
        int w = 1080, h = 2340;
        CrawlerView v = new CrawlerView(ApplicationProvider.getApplicationContext());
        v.measure(View.MeasureSpec.makeMeasureSpec(w, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(h, View.MeasureSpec.EXACTLY));
        v.layout(0, 0, w, h);
        v.setLook(80, 100, true, true);

        // künstlicher Bildschirm: App-Icon-Raster oben, Textzeilen unten
        List<RectF> anchors = new ArrayList<>();
        Random r = new Random(7);
        for (int row = 0; row < 4; row++)
            for (int col = 0; col < 4; col++) {
                float cx = 135 + col * 270, cy = 300 + row * 300;
                anchors.add(new RectF(cx - 80, cy - 80, cx + 80, cy + 80));
            }
        for (int line = 0; line < 14; line++) {
            float y = 1500 + line * 58, x = 60;
            while (x < w - 120) {
                float ww = 40 + r.nextInt(170);
                if (x + ww > w - 60) break;
                anchors.add(new RectF(x, y, x + ww, y + 34));
                x += ww + 26;
            }
        }
        v.setAnchors(anchors);

        File dir = new File("build/crawler-frames");
        dir.mkdirs();
        Bitmap bmp = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(bmp);
        Paint icon = new Paint(Paint.ANTI_ALIAS_FLAG);
        Paint word = new Paint();
        word.setColor(0xFFB8B8B8);
        int saved = 0;
        for (int f = 0; f < 60 * 40; f++) {
            v.update(1f / 60);
            if (f % 90 == 0 && saved < 26) {
                c.drawColor(Color.WHITE);
                for (int i = 0; i < anchors.size(); i++) {
                    RectF a = anchors.get(i);
                    if (i < 16) {
                        icon.setColor(Color.HSVToColor(new float[]{i * 22f, 0.5f, 0.95f}));
                        c.drawRoundRect(a, 40, 40, icon);
                    } else {
                        c.drawRect(a.left, a.top + 6, a.right, a.bottom - 6, word);
                    }
                }
                v.draw(c);
                try (FileOutputStream out = new FileOutputStream(new File(dir, String.format("f%03d.png", saved++)))) {
                    bmp.compress(Bitmap.CompressFormat.PNG, 100, out);
                }
            }
        }
        assertTrue(saved > 0);
    }
}
