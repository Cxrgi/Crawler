package dev.crawler.pet;

import android.accessibilityservice.AccessibilityService;
import android.app.Notification;
import android.content.BroadcastReceiver;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.res.Configuration;
import android.graphics.Bitmap;
import android.graphics.PixelFormat;
import android.graphics.Point;
import android.graphics.Rect;
import android.hardware.HardwareBuffer;
import android.os.Build;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.service.quicksettings.TileService;
import android.view.Display;
import android.view.Gravity;
import android.view.View;
import android.view.WindowManager;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityNodeInfo;

import java.util.Collections;
import java.util.List;
import java.util.Set;

/**
 * Die Bedienungshilfe hostet das Overlay (über allem, auch über dem Startbildschirm), liefert
 * die Positionen von Wörtern/Icons und leitet Ereignisse (Tippen, Scrollen, Tastatur,
 * Benachrichtigungen) an die Spinnen weiter. Es wird nichts gespeichert oder verschickt.
 */
public class CrawlerService extends AccessibilityService
        implements SharedPreferences.OnSharedPreferenceChangeListener {

    private static volatile boolean connected;

    static boolean isRunning() {
        return connected;
    }

    private static final long MIN_SCAN_GAP_MS = 300;
    private static final long PERIODIC_SCAN_MS = 2000;
    private static final long LUM_INTERVAL_MS = 1500;

    private WindowManager wm;
    private CrawlerView view;
    private WindowManager.LayoutParams lp;
    private final Handler main = new Handler(Looper.getMainLooper());
    private HandlerThread scanThread;
    private Handler scanHandler;
    private AnchorScanner scanner;
    private SharedPreferences prefs;
    private long lastScan;
    private boolean scanQueued;
    private boolean screenOn = true;
    private boolean fullscreen;
    private String foregroundPkg;
    private boolean lumBusy;

    // Kopien der Einstellungen (Scan-Thread liest sie)
    private volatile Set<String> favs = Collections.emptySet();
    private Set<String> blocked = Collections.emptySet();
    private boolean tapReact = true, fsHide = true;

    private final Runnable periodic = new Runnable() {
        @Override public void run() {
            requestScan(0);
            main.postDelayed(this, PERIODIC_SCAN_MS);
        }
    };
    private final Runnable lumTask = new Runnable() {
        @Override public void run() {
            sampleLuminance();
            main.postDelayed(this, LUM_INTERVAL_MS);
        }
    };

    private final BroadcastReceiver screenReceiver = new BroadcastReceiver() {
        @Override public void onReceive(Context c, Intent i) {
            screenOn = Intent.ACTION_SCREEN_ON.equals(i.getAction());
            updateRunning();
        }
    };

    @Override
    protected void onServiceConnected() {
        super.onServiceConnected();
        connected = true;
        prefs = Prefs.get(this);
        prefs.registerOnSharedPreferenceChangeListener(this);
        wm = getSystemService(WindowManager.class);
        scanner = new AnchorScanner(this);
        scanThread = new HandlerThread("crawler-scan");
        scanThread.start();
        scanHandler = new Handler(scanThread.getLooper());

        PowerManager pm = getSystemService(PowerManager.class);
        screenOn = pm == null || pm.isInteractive();
        IntentFilter f = new IntentFilter();
        f.addAction(Intent.ACTION_SCREEN_ON);
        f.addAction(Intent.ACTION_SCREEN_OFF);
        registerReceiver(screenReceiver, f);

        view = new CrawlerView(this);
        applyPrefs();
        lp = new WindowManager.LayoutParams(
                WindowManager.LayoutParams.MATCH_PARENT,
                WindowManager.LayoutParams.MATCH_PARENT,
                WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                        | WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE
                        | WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
                        | WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS
                        | WindowManager.LayoutParams.FLAG_HARDWARE_ACCELERATED,
                PixelFormat.TRANSLUCENT);
        lp.gravity = Gravity.TOP | Gravity.START;
        lp.setTitle("Crawler");
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            lp.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS;
            lp.setFitInsetsTypes(0);
        } else {
            lp.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
        }
        sizeToScreen();
        try {
            wm.addView(view, lp);
        } catch (Exception e) {
            view = null;
            return;
        }
        updateRunning();
        main.post(periodic);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) main.postDelayed(lumTask, 800);
        requestTileUpdate();
    }

    private void sizeToScreen() {
        Point p = screenSize();
        lp.width = p.x;
        lp.height = p.y;
    }

    private Point screenSize() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            Rect b = wm.getMaximumWindowMetrics().getBounds();
            return new Point(b.width(), b.height());
        }
        Point p = new Point();
        //noinspection deprecation
        wm.getDefaultDisplay().getRealSize(p);
        return p;
    }

    @Override
    public void onConfigurationChanged(Configuration newConfig) {
        super.onConfigurationChanged(newConfig);
        if (view != null && lp != null) {
            view.updateSystemDark(newConfig);
            sizeToScreen();
            try { wm.updateViewLayout(view, lp); } catch (Exception ignored) { }
            requestScan(250);
        }
    }

    private void applyPrefs() {
        favs = Prefs.favourites(prefs);
        blocked = Prefs.blocked(prefs);
        tapReact = prefs.getBoolean(Prefs.TAP, true);
        fsHide = prefs.getBoolean(Prefs.FS_HIDE, true);
        if (view == null) return;
        view.setLook(
                prefs.getInt(Prefs.SCALE, Prefs.DEFAULT_SCALE),
                prefs.getInt(Prefs.SPEED, Prefs.DEFAULT_SPEED),
                prefs.getBoolean(Prefs.LABEL, true),
                prefs.getBoolean(Prefs.HUD, true));
        view.setActive(Prefs.activeIds(prefs));
    }

    /** Spinnen sollen grundsätzlich laufen (Schalter an, Bildschirm an, mind. eine aktiv). */
    private boolean wanted() {
        return prefs != null && prefs.getBoolean(Prefs.ENABLED, true) && screenOn
                && view != null && view.hasSpiders();
    }

    /** …und dürfen gerade auch zu sehen sein. */
    private boolean visible() {
        if (!wanted()) return false;
        if (fsHide && fullscreen) return false;
        return foregroundPkg == null || !blocked.contains(foregroundPkg);
    }

    private void updateRunning() {
        if (view == null) return;
        if (visible()) {
            if (view.getVisibility() != View.VISIBLE) view.setVisibility(View.VISIBLE);
            view.start();
        } else {
            view.stop();
            if (view.getVisibility() != View.GONE) view.setVisibility(View.GONE);
        }
        requestScan(0);
    }

    @Override
    public void onSharedPreferenceChanged(SharedPreferences sp, String key) {
        applyPrefs();
        updateRunning();
        if (Prefs.ENABLED.equals(key)) requestTileUpdate();
    }

    private void requestTileUpdate() {
        try {
            TileService.requestListeningState(this, new ComponentName(this, CrawlerTile.class));
        } catch (Exception ignored) { }
    }

    // ------------------------------------------------------------ Ereignisse
    @Override
    public void onAccessibilityEvent(AccessibilityEvent event) {
        if (event == null || view == null) return;
        switch (event.getEventType()) {
            case AccessibilityEvent.TYPE_VIEW_CLICKED:
            case AccessibilityEvent.TYPE_VIEW_LONG_CLICKED:
                view.onUserActivity();
                if (tapReact && visible()) {
                    AccessibilityNodeInfo src = event.getSource();
                    if (src != null) {
                        Rect b = new Rect();
                        src.getBoundsInScreen(b);
                        if (!b.isEmpty()) view.onTap(b.exactCenterX(), b.exactCenterY());
                    }
                }
                requestScan(150);
                break;
            case AccessibilityEvent.TYPE_VIEW_SCROLLED:
                view.onUserActivity();
                if (visible()) view.onScroll();
                requestScan(60);
                break;
            case AccessibilityEvent.TYPE_VIEW_TEXT_CHANGED:
                // Inhalt wird nicht gelesen – nur "es wird getippt"
                view.onUserActivity();
                if (visible()) view.onTyping();
                break;
            case AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED:
                view.onUserActivity();
                view.onWindowChanged();
                requestScan(200);
                break;
            case AccessibilityEvent.TYPE_NOTIFICATION_STATE_CHANGED:
                if (event.getParcelableData() instanceof Notification && visible()) view.onNotification();
                break;
            default:
                requestScan(120);
        }
    }

    private void requestScan(long delay) {
        if (scanHandler == null || prefs == null || !screenOn || scanQueued) return;
        long since = SystemClock.uptimeMillis() - lastScan;
        long wait = Math.max(delay, MIN_SCAN_GAP_MS - since);
        scanQueued = true;
        // Tiefer Scan (Wörter/Icons) nur, wenn jemand ihn braucht; sonst nur Fenster ansehen
        final boolean deep = visible() && !view.allAsleep();
        main.postDelayed(() -> scanHandler.post(() -> doScan(deep)), Math.max(0, wait));
    }

    private void doScan(boolean deep) {
        Point s = screenSize();
        AnchorScanner.Result res;
        try {
            res = scanner.scan(s.x, s.y, deep, favs);
        } catch (Exception e) {
            res = null;
        }
        final AnchorScanner.Result result = res;
        main.post(() -> {
            scanQueued = false;
            lastScan = SystemClock.uptimeMillis();
            if (result == null || view == null) return;
            boolean wasVisible = visible();
            fullscreen = result.fullscreen;
            if (result.pkg != null) foregroundPkg = result.pkg;
            if (deep) view.setScan(result);
            if (wasVisible != visible()) updateRunning();
        });
    }

    // ------------------------------------------------------------ V3: Helligkeit messen
    private void sampleLuminance() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R || view == null || lumBusy) return;
        if (!visible() || !view.needsLuminance()) return;
        lumBusy = true;
        try {
            takeScreenshot(Display.DEFAULT_DISPLAY, r -> scanHandler.post(r),
                    new TakeScreenshotCallback() {
                        @Override public void onSuccess(ScreenshotResult shot) {
                            processShot(shot);
                        }

                        @Override public void onFailure(int errorCode) {
                            main.post(() -> lumBusy = false);
                        }
                    });
        } catch (Exception e) {
            lumBusy = false;
        }
    }

    /** Bild sofort auf ein grobes Helligkeitsraster verkleinern und verwerfen. */
    private void processShot(ScreenshotResult shot) {
        HardwareBuffer hb = shot.getHardwareBuffer();
        float[] grid = null;
        int cols = 0, rows = 0;
        float cell = 0;
        try {
            Bitmap hw = Bitmap.wrapHardwareBuffer(hb, shot.getColorSpace());
            if (hw != null) {
                Bitmap sw = hw.copy(Bitmap.Config.ARGB_8888, false);
                hw.recycle();
                if (sw != null) {
                    cell = Math.max(8, Math.round(12 * getResources().getDisplayMetrics().density));
                    cols = (int) Math.ceil(sw.getWidth() / cell);
                    rows = (int) Math.ceil(sw.getHeight() / cell);
                    grid = new float[cols * rows];
                    for (int r = 0; r < rows; r++) {
                        for (int c = 0; c < cols; c++) {
                            float sum = 0;
                            for (int k = 0; k < 4; k++) {
                                int px = (int) Math.min(sw.getWidth() - 1, c * cell + cell * (0.25f + 0.5f * (k % 2)));
                                int py = (int) Math.min(sw.getHeight() - 1, r * cell + cell * (0.25f + 0.5f * (k / 2)));
                                int col = sw.getPixel(px, py);
                                sum += (0.2126f * ((col >> 16) & 0xFF) + 0.7152f * ((col >> 8) & 0xFF)
                                        + 0.0722f * (col & 0xFF)) / 255f;
                            }
                            grid[r * cols + c] = sum / 4;
                        }
                    }
                    sw.recycle();
                }
            }
        } catch (Exception ignored) {
        } finally {
            hb.close();
        }
        final float[] g = grid;
        final int fc = cols, fr = rows;
        final float fcell = cell;
        main.post(() -> {
            lumBusy = false;
            if (g != null && view != null) view.setLuminance(g, fc, fr, fcell);
        });
    }

    @Override
    public void onInterrupt() { }

    @Override
    public void onDestroy() {
        connected = false;
        main.removeCallbacksAndMessages(null);
        if (prefs != null) prefs.unregisterOnSharedPreferenceChangeListener(this);
        try { unregisterReceiver(screenReceiver); } catch (Exception ignored) { }
        if (view != null) {
            view.stop();
            try { wm.removeView(view); } catch (Exception ignored) { }
            view = null;
        }
        if (scanThread != null) scanThread.quitSafely();
        requestTileUpdate();
        super.onDestroy();
    }
}
