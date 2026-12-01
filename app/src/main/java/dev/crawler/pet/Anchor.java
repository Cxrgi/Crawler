package dev.crawler.pet;

import android.graphics.RectF;

/** Etwas auf dem Bildschirm, an dem sich ein Fuß festhalten kann. */
final class Anchor {
    static final int WORD = 0, ITEM = 1, KEY = 2;

    final RectF r;
    final int kind;
    boolean fav;      // Lieblingswort
    String text;      // nur bei Lieblingswörtern gesetzt (für das Schild)

    Anchor(RectF r, int kind) {
        this.r = r;
        this.kind = kind;
    }

    Anchor offset(float dx, float dy) {
        RectF n = new RectF(r);
        n.offset(dx, dy);
        Anchor a = new Anchor(n, kind);
        a.fav = fav;
        a.text = text;
        return a;
    }
}
