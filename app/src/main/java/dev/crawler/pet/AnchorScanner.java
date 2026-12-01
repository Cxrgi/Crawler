package dev.crawler.pet;

import android.accessibilityservice.AccessibilityService;
import android.graphics.Rect;
import android.graphics.RectF;
import android.os.Bundle;
import android.os.Parcelable;
import android.view.accessibility.AccessibilityNodeInfo;
import android.view.accessibility.AccessibilityWindowInfo;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;
import java.util.Set;

/**
 * Sucht auf dem aktuellen Bildschirm nach Dingen, an denen sich die Spinnen festhalten können:
 * einzelne Wörter (über die Zeichenpositionen, die z.B. Chrome und normale TextViews liefern),
 * App-Icons, Bilder, Buttons und Tastatur-Tasten. Außerdem: wo Tastatur und Statusleiste sind,
 * ob gerade eine App im Vollbild läuft und welche App vorne ist.
 * Es wird nichts gespeichert und nichts verschickt.
 */
final class AnchorScanner {
    private static final int MAX_NODES = 2500;
    private static final int MAX_ANCHORS = 700;
    private static final int MAX_CHAR_NODES = 70;
    private static final int MAX_CHARS_PER_NODE = 500;
    private static final int MAX_CHARS_TOTAL = 5000;

    static final class Result {
        List<Anchor> anchors = Collections.emptyList();
        RectF ime;          // Tastatur (null = keine)
        RectF status;       // Statusleiste (null = unbekannt/versteckt)
        boolean fullscreen; // Video/Spiel im Vollbild
        String pkg;         // App im Vordergrund
    }

    private final AccessibilityService service;
    private final float dp;
    private final Rect tmp = new Rect();
    private boolean everSawStatusBar;

    AnchorScanner(AccessibilityService service) {
        this.service = service;
        this.dp = service.getResources().getDisplayMetrics().density;
    }

    /**
     * @param deep false = nur Fenster ansehen (billig, für Vollbild/App-Erkennung während
     *             die Spinnen versteckt sind oder schlafen)
     */
    Result scan(int screenW, int screenH, boolean deep, Set<String> favs) {
        Result res = new Result();
        List<AccessibilityWindowInfo> windows;
        try {
            windows = service.getWindows();
        } catch (Exception e) {
            windows = null;
        }
        List<AccessibilityNodeInfo> roots = new ArrayList<>();
        boolean systemAtTop = false, appCoversScreen = false;
        if (windows != null && !windows.isEmpty()) {
            for (AccessibilityWindowInfo w : windows) {
                int type = w.getType();
                if (type == AccessibilityWindowInfo.TYPE_ACCESSIBILITY_OVERLAY) continue;
                w.getBoundsInScreen(tmp);
                if (type == AccessibilityWindowInfo.TYPE_INPUT_METHOD && !tmp.isEmpty()) {
                    res.ime = new RectF(tmp);
                } else if (type == AccessibilityWindowInfo.TYPE_SYSTEM && tmp.top <= 0 && !tmp.isEmpty()) {
                    systemAtTop = true;
                    if (tmp.height() < screenH * 0.25f) res.status = new RectF(tmp);
                } else if (type == AccessibilityWindowInfo.TYPE_APPLICATION) {
                    if (tmp.width() >= screenW * 0.97f && tmp.height() >= screenH * 0.97f) {
                        appCoversScreen = true;
                    }
                    if (res.pkg == null && (w.isActive() || w.isFocused())) {
                        AccessibilityNodeInfo r = safeRoot(w);
                        if (r != null && r.getPackageName() != null) res.pkg = r.getPackageName().toString();
                    }
                }
                if (deep) {
                    AccessibilityNodeInfo r = safeRoot(w);
                    if (r != null) roots.add(r);
                }
            }
        } else if (deep) {
            AccessibilityNodeInfo r = service.getRootInActiveWindow();
            if (r != null) roots.add(r);
        }
        if (systemAtTop) everSawStatusBar = true;
        // Nur wenn dieses Gerät überhaupt eine Statusleiste meldet, darf "keine Statusleiste"
        // als Vollbild gelten – sonst wären die Spinnen auf manchen Geräten immer versteckt.
        res.fullscreen = everSawStatusBar && !systemAtTop && appCoversScreen;

        if (!deep) return res;

        ArrayList<Anchor> out = new ArrayList<>();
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

                float area = b.width() * b.height();
                if (area > screenArea * 0.35f) continue; // große Container ignorieren

                CharSequence text = n.getText();
                CharSequence desc = n.getContentDescription();
                CharSequence cls = n.getClassName();
                boolean hasText = text != null && text.toString().trim().length() > 0;
                boolean hasDesc = desc != null && desc.toString().trim().length() > 0;
                boolean iconSized = b.width() >= 14 * dp && b.height() >= 14 * dp
                        && b.width() <= 220 * dp && b.height() <= 220 * dp;
                boolean isImage = cls != null && (cls.toString().contains("Image")
                        || cls.toString().contains("Icon"));

                if (n.isPassword()) {
                    // Passwortfelder: nur die Fläche, nie der Inhalt
                    out.add(new Anchor(b, Anchor.ITEM));
                } else if (hasText) {
                    // App-Icon auf dem Startbildschirm = TextView mit Icon + Beschriftung
                    if (iconSized && b.height() > 40 * dp) out.add(new Anchor(new RectF(b), Anchor.ITEM));
                    if (!addWords(n, text, budget, out, screen, favs)) {
                        Anchor a = new Anchor(new RectF(b), Anchor.WORD);
                        markFav(a, text.toString(), favs);
                        out.add(a);
                    }
                } else if ((isImage || hasDesc || n.isClickable()) && iconSized && childCount == 0) {
                    out.add(new Anchor(b, Anchor.ITEM));
                } else if (isImage && iconSized) {
                    out.add(new Anchor(b, Anchor.ITEM));
                }
            }
        }

        // Tastatur: liefert sie keine einzelnen Tasten, ein Tastenraster annehmen
        if (res.ime != null) {
            int inside = 0;
            for (Anchor a : out) if (res.ime.contains(a.r.centerX(), a.r.centerY())) inside++;
            if (inside < 8) addKeyGrid(res.ime, out);
        }
        res.anchors = out;
        return res;
    }

    private static AccessibilityNodeInfo safeRoot(AccessibilityWindowInfo w) {
        try {
            return w.getRoot();
        } catch (Exception e) {
            return null;
        }
    }

    private void addKeyGrid(RectF ime, List<Anchor> out) {
        int rows = 4, cols = 10;
        float top = ime.top + ime.height() * 0.22f;
        float kw = ime.width() / cols, kh = (ime.bottom - top) / rows;
        float inset = 3 * dp;
        for (int r = 0; r < rows; r++) {
            for (int c = 0; c < cols; c++) {
                float l = ime.left + c * kw, t = top + r * kh;
                out.add(new Anchor(new RectF(l + inset, t + inset, l + kw - inset, t + kh - inset), Anchor.KEY));
            }
        }
    }

    private static final class Budget {
        int nodes, charNodes, chars;
    }

    /** Liefert Wort-Rechtecke über die Zeichenpositionen. false = nicht verfügbar. */
    private boolean addWords(AccessibilityNodeInfo n, CharSequence text, Budget budget,
                             List<Anchor> out, RectF screen, Set<String> favs) {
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
        CharSequence t = n.getText(); // nach refresh evtl. geändert
        if (t == null) return false;
        int count = Math.min(locs.length, t.length());

        int added = 0;
        RectF word = null;
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < count; i++) {
            char ch = t.charAt(i);
            RectF r = (locs[i] instanceof RectF) ? (RectF) locs[i] : null;
            boolean blank = Character.isWhitespace(ch) || r == null || r.isEmpty();
            boolean breakHere = blank;
            if (!breakHere && word != null) {
                boolean newLine = Math.abs(r.centerY() - word.centerY()) > word.height() * 0.6f;
                boolean gap = r.left - word.right > r.height() * 0.8f;
                if (newLine || gap) breakHere = true;
            }
            if (breakHere) {
                if (word != null && emit(word, sb, out, screen, favs)) added++;
                word = null;
                sb.setLength(0);
                if (blank) continue;
            }
            if (Character.isLetterOrDigit(ch) || word != null) {
                if (word == null) word = new RectF(r); else word.union(r);
                sb.append(ch);
            }
        }
        if (word != null && emit(word, sb, out, screen, favs)) added++;
        return added > 0;
    }

    private boolean emit(RectF word, StringBuilder sb, List<Anchor> out, RectF screen, Set<String> favs) {
        if (sb.length() < 1 || out.size() >= MAX_ANCHORS) return false;
        if (word.width() < 3 * dp || word.height() < 5 * dp) return false;
        if (!RectF.intersects(word, screen)) return false;
        Anchor a = new Anchor(word, Anchor.WORD);
        markFav(a, sb.toString(), favs);
        out.add(a);
        return true;
    }

    /** Prüft (nur lokal) ob ein Lieblingswort im Text vorkommt. */
    private static void markFav(Anchor a, String text, Set<String> favs) {
        if (favs == null || favs.isEmpty()) return;
        for (String w : text.split("[^\\p{L}\\p{N}]+")) {
            if (w.isEmpty()) continue;
            String lw = w.toLowerCase(Locale.ROOT);
            for (String f : favs) {
                if (lw.equals(f) || (f.length() >= 4 && lw.startsWith(f))) {
                    a.fav = true;
                    a.text = w.length() > 12 ? w.substring(0, 12) : w;
                    return;
                }
            }
        }
    }
}
