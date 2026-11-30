package dev.crawler.pet;

import android.accessibilityservice.AccessibilityService;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.res.Configuration;
import android.graphics.PixelFormat;
import android.graphics.Point;
import android.graphics.Rect;
import android.graphics.RectF;
import android.os.Build;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.service.quicksettings.TileService;
import android.view.Gravity;
import android.view.View;
import android.view.WindowManager;
import android.view.accessibility.AccessibilityEvent;

import java.util.List;

/**
 * Die Bedienungshilfe hostet das Overlay (über allem, auch über dem Startbildschirm) und
 * liefert die Positionen von Wörtern und Icons, an denen sich die Spinne festhält.
 */
public class CrawlerService extends AccessibilityService
        implements SharedPreferences.OnSharedPreferenceChangeListener {

    private static volatile boolean connected;

    static boolean isRunning() {
        return connected;
    }

    private static final long MIN_SCAN_GAP_MS = 300;
    private static final long PERIODIC_SCAN_MS = 2000;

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

    private final Runnable scanTask = this::doScan;
    private final Runnable periodic = new Runnable() {
        @Override public void run() {
            requestScan(0);
            main.postDelayed(this, PERIODIC_SCAN_MS);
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
        lp.x = 0;
        lp.y = 0;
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
            sizeToScreen();
            try { wm.updateViewLayout(view, lp); } catch (Exception ignored) { }
            requestScan(250);
        }
    }

    private void applyPrefs() {
        if (view == null) return;
        view.setLook(
                prefs.getInt(Prefs.SCALE, Prefs.DEFAULT_SCALE),
                prefs.getInt(Prefs.SPEED, Prefs.DEFAULT_SPEED),
                prefs.getBoolean(Prefs.LABEL, true),
                prefs.getBoolean(Prefs.HUD, true));
    }

    private boolean wanted() {
        return prefs != null && prefs.getBoolean(Prefs.ENABLED, true) && screenOn;
    }

    private void updateRunning() {
        if (view == null) return;
        if (wanted()) {
            view.setVisibility(View.VISIBLE);
            view.start();
            requestScan(0);
        } else {
            view.stop();
            view.setVisibility(View.GONE);
        }
    }

    @Override
    public void onSharedPreferenceChanged(SharedPreferences sp, String key) {
        applyPrefs();
        if (Prefs.ENABLED.equals(key)) {
            updateRunning();
            requestTileUpdate();
        }
    }

    private void requestTileUpdate() {
        try {
            TileService.requestListeningState(this,
                    new android.content.ComponentName(this, CrawlerTile.class));
        } catch (Exception ignored) { }
    }

    // ------------------------------------------------------------ Scannen
    @Override
    public void onAccessibilityEvent(AccessibilityEvent event) {
        if (event == null) return;
        int t = event.getEventType();
        if (t == AccessibilityEvent.TYPE_VIEW_SCROLLED) requestScan(60);
        else if (t == AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED) requestScan(200);
        else requestScan(120);
    }

    private void requestScan(long delay) {
        if (scanHandler == null || !wanted() || scanQueued) return;
        long since = SystemClock.uptimeMillis() - lastScan;
        long wait = Math.max(delay, MIN_SCAN_GAP_MS - since);
        scanQueued = true;
        main.postDelayed(() -> scanHandler.post(scanTask), Math.max(0, wait));
    }

    private void doScan() {
        // läuft im Hintergrund-Thread
        Point s = screenSize();
        List<RectF> found;
        try {
            found = scanner.scan(s.x, s.y);
        } catch (Exception e) {
            found = null;
        }
        final List<RectF> result = found;
        main.post(() -> {
            scanQueued = false;
            lastScan = SystemClock.uptimeMillis();
            if (result != null && view != null) view.setAnchors(result);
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
