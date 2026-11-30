package dev.crawler.pet;

import android.accessibilityservice.AccessibilityService;
import android.graphics.Rect;
import android.graphics.RectF;
import android.os.Bundle;
import android.os.Parcelable;
import android.util.DisplayMetrics;
import android.view.accessibility.AccessibilityNodeInfo;
import android.view.accessibility.AccessibilityWindowInfo;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.List;

/**
 * Sucht auf dem aktuellen Bildschirm nach Dingen, an denen sich die Spinne festhalten kann:
 * einzelne Wörter (über die Zeichenpositionen, die z.B. Chrome und normale TextViews liefern),
 * App-Icons, Bilder und Buttons. Ergebnis sind Rechtecke in Bildschirmkoordinaten.
 * Es wird nichts gespeichert und nichts verschickt – nur Rechtecke.
 */
final class AnchorScanner {
    private static final int MAX_NODES = 2500;
    private static final int MAX_ANCHORS = 700;
    private static final int MAX_CHAR_NODES = 70;
    private static final int MAX_CHARS_PER_NODE = 500;
    private static final int MAX_CHARS_TOTAL = 5000;

    private final AccessibilityService service;
    private final float dp;
    private final Rect tmp = new Rect();

    AnchorScanner(AccessibilityService service) {
        this.service = service;
        DisplayMetrics dm = service.getResources().getDisplayMetrics();
        this.dp = dm.density;
    }

    List<RectF> scan(int screenW, int screenH) {
        ArrayList<RectF> out = new ArrayList<>();
        List<AccessibilityWindowInfo> windows;
        try {
            windows = service.getWindows();
        } catch (Exception e) {
            windows = null;
        }
        List<AccessibilityNodeInfo> roots = new ArrayList<>();
        if (windows != null && !windows.isEmpty()) {
            for (AccessibilityWindowInfo w : windows) {
                if (w.getType() == AccessibilityWindowInfo.TYPE_ACCESSIBILITY_OVERLAY) continue;
                AccessibilityNodeInfo r = null;
                try { r = w.getRoot(); } catch (Exception ignored) { }
                if (r != null) roots.add(r);
            }
        } else {
            AccessibilityNodeInfo r = service.getRootInActiveWindow();
            if (r != null) roots.add(r);
        }

        Budget budget = new Budget();
        RectF screen = new RectF(0, 0, screenW, screenH);
        float screenArea = (float) screenW * screenH;

        for (AccessibilityNodeInfo root : roots) {
            ArrayDeque<AccessibilityNodeInfo> stack = new ArrayDeque<>();
            stack.push(root);
            while (!stack.isEmpty() && budget.nodes < MAX_NODES && out.size() < MAX_ANCHORS) {
                AccessibilityNodeInfo n = stack.pop();
                budget.nodes++;
                if (!n.isVisibleToUser()) continue;
                n.getBoundsInScreen(tmp);
                if (tmp.isEmpty()) continue;
                RectF b = new RectF(tmp);
                if (!b.intersect(screen)) continue;

                int childCount = n.getChildCount();
                for (int i = childCount - 1; i >= 0; i--) {
                    AccessibilityNodeInfo c = null;
                    try { c = n.getChild(i); } catch (Exception ignored) { }
                    if (c != null) stack.push(c);
                }

                CharSequence text = n.getText();
                CharSequence desc = n.getContentDescription();
                CharSequence cls = n.getClassName();
                boolean hasText = text != null && text.toString().trim().length() > 0;
                boolean hasDesc = desc != null && desc.toString().trim().length() > 0;
                float area = b.width() * b.height();
                if (area > screenArea * 0.35f) continue; // große Container ignorieren

                boolean iconSized = b.width() >= 14 * dp && b.height() >= 14 * dp
                        && b.width() <= 220 * dp && b.height() <= 220 * dp;
                boolean isImage = cls != null && (cls.toString().contains("Image")
                        || cls.toString().contains("Icon"));

                if (hasText) {
                    // App-Icon auf dem Startbildschirm = TextView mit Icon + Beschriftung
                    if (iconSized && b.height() > 40 * dp) out.add(new RectF(b));
                    if (!addWords(n, text, b, budget, out, screen)) {
                        out.add(new RectF(b));
                    }
                } else if ((isImage || hasDesc || n.isClickable()) && iconSized && childCount == 0) {
                    out.add(new RectF(b));
                } else if (isImage && iconSized) {
                    out.add(new RectF(b));
                }
            }
        }
        return out;
    }

    private static final class Budget {
        int nodes, charNodes, chars;
    }

    /** Liefert Wort-Rechtecke über die Zeichenpositionen. false = nicht verfügbar. */
    private boolean addWords(AccessibilityNodeInfo n, CharSequence text, RectF nodeBounds,
                             Budget budget, List<RectF> out, RectF screen) {
        if (budget.charNodes >= MAX_CHAR_NODES || budget.chars >= MAX_CHARS_TOTAL) return false;
        List<String> extras = n.getAvailableExtraData();
        if (extras == null || !extras.contains(
                AccessibilityNodeInfo.EXTRA_DATA_TEXT_CHARACTER_LOCATION_KEY)) return false;
        int len = Math.min(text.length(), Math.min(MAX_CHARS_PER_NODE, MAX_CHARS_TOTAL - budget.chars));
        if (len <= 0) return false;
        Bundle args = new Bundle();
        args.putInt(AccessibilityNodeInfo.EXTRA_DATA_TEXT_CHARACTER_LOCATION_ARG_START_INDEX, 0);
        args.putInt(AccessibilityNodeInfo.EXTRA_DATA_TEXT_CHARACTER_LOCATION_ARG_LENGTH, len);
        Parcelable[] locs;
        try {
            if (!n.refreshWithExtraData(AccessibilityNodeInfo.EXTRA_DATA_TEXT_CHARACTER_LOCATION_KEY, args)) {
                return false;
            }
            Bundle ex = n.getExtras();
            locs = ex.getParcelableArray(AccessibilityNodeInfo.EXTRA_DATA_TEXT_CHARACTER_LOCATION_KEY);
        } catch (Exception e) {
            return false;
        }
        budget.charNodes++;
        budget.chars += len;
        if (locs == null) return false;
        // Nach refresh kann sich der Text geändert haben
        CharSequence t = n.getText();
        if (t == null) return false;
        int count = Math.min(locs.length, t.length());

        int added = 0;
        RectF word = null;
        int wordChars = 0;
        for (int i = 0; i < count; i++) {
            char ch = t.charAt(i);
            RectF r = (locs[i] instanceof RectF) ? (RectF) locs[i] : null;
            boolean breakHere = Character.isWhitespace(ch) || r == null || r.isEmpty();
            if (!breakHere && word != null) {
                // Zeilenumbruch oder große Lücke = neues Wort
                boolean newLine = Math.abs(r.centerY() - word.centerY()) > word.height() * 0.6f;
                boolean gap = r.left - word.right > r.height() * 0.8f;
                if (newLine || gap) breakHere = true;
            }
            if (breakHere) {
                if (word != null && emit(word, wordChars, out, screen)) added++;
                word = null;
                wordChars = 0;
                if (Character.isWhitespace(ch) || r == null || r.isEmpty()) continue;
            }
            if (Character.isLetterOrDigit(ch) || word != null) {
                if (word == null) word = new RectF(r); else word.union(r);
                wordChars++;
            }
        }
        if (word != null && emit(word, wordChars, out, screen)) added++;
        return added > 0;
    }

    private boolean emit(RectF word, int chars, List<RectF> out, RectF screen) {
        if (chars < 1 || out.size() >= MAX_ANCHORS) return false;
        if (word.width() < 3 * dp || word.height() < 5 * dp) return false;
        if (!RectF.intersects(word, screen)) return false;
        out.add(word);
        return true;
    }
}
