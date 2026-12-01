package dev.crawler.pet;

import android.app.PendingIntent;
import android.content.Intent;
import android.os.Build;
import android.service.quicksettings.Tile;
import android.service.quicksettings.TileService;

/** Schnelleinstellungs-Kachel: Spinne an/aus. */
public class CrawlerTile extends TileService {

    @Override
    public void onStartListening() {
        refresh();
    }

    @Override
    public void onClick() {
        if (!CrawlerService.isRunning()) {
            Intent i = new Intent(this, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            if (Build.VERSION.SDK_INT >= 34) {
                startActivityAndCollapse(PendingIntent.getActivity(this, 0, i,
                        PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT));
            } else {
                //noinspection deprecation
                startActivityAndCollapse(i);
            }
            return;
        }
        boolean on = Prefs.get(this).getBoolean(Prefs.ENABLED, true);
        Prefs.get(this).edit().putBoolean(Prefs.ENABLED, !on).apply();
        refresh();
    }

    private void refresh() {
        Tile t = getQsTile();
        if (t == null) return;
        boolean on = CrawlerService.isRunning() && Prefs.get(this).getBoolean(Prefs.ENABLED, true);
        t.setState(on ? Tile.STATE_ACTIVE : Tile.STATE_INACTIVE);
        if (Build.VERSION.SDK_INT >= 29) {
            t.setSubtitle(!CrawlerService.isRunning() ? "Einrichten" : (on ? "krabbeln" : "schlafen"));
        }
        t.updateTile();
    }
}
