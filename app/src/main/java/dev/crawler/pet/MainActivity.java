package dev.crawler.pet;

import android.app.Activity;
import android.content.ComponentName;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.text.TextUtils;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.WindowInsets;
import android.widget.Button;
import android.widget.CompoundButton;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;

/** Kleine Steuerzentrale: Bedienungshilfe einschalten, Größe/Tempo einstellen. */
public class MainActivity extends Activity {

    private static final int BLUE = 0xFF1F45FF;
    private static final int PINK = 0xFFFF4F7B;

    private TextView status;
    private Button enableBtn;
    private TextView restrictedHint;
    private Button appInfoBtn;
    private SharedPreferences prefs;
    private float dp;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        prefs = Prefs.get(this);
        dp = getResources().getDisplayMetrics().density;

        ScrollView scroll = new ScrollView(this);
        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        int pad = px(22);
        col.setPadding(pad, pad, pad, pad);
        scroll.addView(col);
        scroll.setOnApplyWindowInsetsListener((v, insets) -> {
            int top, bottom;
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets i = insets.getInsets(WindowInsets.Type.systemBars()
                        | WindowInsets.Type.displayCutout());
                top = i.top;
                bottom = i.bottom;
            } else {
                //noinspection deprecation
                top = insets.getSystemWindowInsetTop();
                //noinspection deprecation
                bottom = insets.getSystemWindowInsetBottom();
            }
            col.setPadding(pad, pad + top, pad, pad + bottom);
            return insets;
        });

        TextView title = new TextView(this);
        title.setText("CRAWLER/02");
        title.setTypeface(Typeface.create(Typeface.MONOSPACE, Typeface.BOLD));
        title.setTextColor(Color.WHITE);
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 26);
        title.setPadding(px(10), px(6), px(10), px(6));
        title.setBackgroundColor(BLUE);
        LinearLayout.LayoutParams tlp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        col.addView(title, tlp);

        col.addView(text("Ein Bildschirm-Haustier. Die Spinne krabbelt über alles und hält sich "
                + "dabei an App-Icons, Buttons und einzelnen Wörtern fest. Sie kann sonst nichts.", 15, 14));

        status = text("", 16, 18);
        status.setTypeface(Typeface.create(Typeface.MONOSPACE, Typeface.BOLD));
        col.addView(status);

        enableBtn = button("Bedienungshilfe einschalten", v -> openAccessibility());
        col.addView(enableBtn);

        restrictedHint = text("Kommt beim Einschalten „Eingeschränkte Einstellung“? Das ist bei Apps "
                + "außerhalb des Play Stores normal:\n"
                + "1. „App-Info öffnen“ antippen\n"
                + "2. oben rechts ⋮ → „Eingeschränkte Einstellungen zulassen“\n"
                + "3. zurück und die Bedienungshilfe „Crawler“ einschalten.", 13, 10);
        col.addView(restrictedHint);
        appInfoBtn = button("App-Info öffnen", v -> {
            Intent i = new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                    Uri.fromParts("package", getPackageName(), null));
            startActivity(i);
        });
        col.addView(appInfoBtn);

        col.addView(header("Spinne"));
        col.addView(toggle("Krabbelt gerade", Prefs.ENABLED));
        col.addView(slider("Größe", Prefs.SCALE, Prefs.DEFAULT_SCALE, 40, 160));
        col.addView(slider("Tempo", Prefs.SPEED, Prefs.DEFAULT_SPEED, 40, 220));
        col.addView(toggle("Schild „CRAWLER/02 · px“ anzeigen", Prefs.LABEL));
        col.addView(toggle("Gegriffene Wörter/Icons markieren", Prefs.HUD));

        col.addView(header("Tipps"));
        col.addView(text("• Auf dem Startbildschirm springt sie von App-Icon zu App-Icon, in Chrome "
                + "oder anderen Apps von Wort zu Wort.\n"
                + "• Ziehe die Kachel „Crawler“ in die Schnelleinstellungen, um sie schnell "
                + "schlafen zu legen.\n"
                + "• Berührungen gehen durch die Spinne hindurch – sie stört nie beim Bedienen.\n"
                + "• Die App hat keine Internet-Berechtigung und speichert keine Inhalte.", 14, 6));

        col.addView(button("Zum Startbildschirm", v -> {
            Intent home = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME)
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            startActivity(home);
        }));

        setContentView(scroll);
    }

    @Override
    protected void onResume() {
        super.onResume();
        refresh();
    }

    private void refresh() {
        boolean on = isServiceEnabled();
        status.setText(on ? "● Bedienungshilfe aktiv" : "○ Bedienungshilfe aus");
        status.setTextColor(on ? 0xFF1DB954 : PINK);
        enableBtn.setText(on ? "Bedienungshilfe-Einstellungen" : "Bedienungshilfe einschalten");
        restrictedHint.setVisibility(on ? View.GONE : View.VISIBLE);
        appInfoBtn.setVisibility(on ? View.GONE : View.VISIBLE);
    }

    private boolean isServiceEnabled() {
        String list = Settings.Secure.getString(getContentResolver(),
                Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES);
        if (list == null) return false;
        ComponentName me = new ComponentName(this, CrawlerService.class);
        TextUtils.SimpleStringSplitter sp = new TextUtils.SimpleStringSplitter(':');
        sp.setString(list);
        for (String s : sp) {
            ComponentName c = ComponentName.unflattenFromString(s);
            if (me.equals(c)) return true;
        }
        return false;
    }

    private void openAccessibility() {
        if (Build.VERSION.SDK_INT >= 33 && !isServiceEnabled()) {
            try {
                Intent i = new Intent("android.settings.ACCESSIBILITY_DETAILS_SETTINGS");
                i.putExtra(Intent.EXTRA_COMPONENT_NAME,
                        new ComponentName(this, CrawlerService.class).flattenToString());
                startActivity(i);
                return;
            } catch (Exception ignored) { }
        }
        startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS));
    }

    // ------------------------------------------------------------ UI-Helfer
    private int px(float v) {
        return Math.round(v * dp);
    }

    private TextView text(String s, float sp, int topDp) {
        TextView t = new TextView(this);
        t.setText(s);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, sp);
        t.setLineSpacing(0, 1.15f);
        t.setPadding(0, px(topDp), 0, 0);
        return t;
    }

    private TextView header(String s) {
        TextView t = text(s.toUpperCase(), 13, 26);
        t.setTypeface(Typeface.create(Typeface.MONOSPACE, Typeface.BOLD));
        t.setTextColor(PINK);
        return t;
    }

    private Button button(String label, View.OnClickListener l) {
        Button b = new Button(this);
        b.setText(label);
        b.setAllCaps(false);
        b.setTextColor(Color.WHITE);
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(0xFF111111);
        bg.setCornerRadius(px(4));
        b.setBackground(bg);
        b.setOnClickListener(l);
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, px(50));
        p.topMargin = px(12);
        b.setLayoutParams(p);
        return b;
    }

    private View toggle(String label, String key) {
        Switch s = new Switch(this);
        s.setText(label);
        s.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15);
        s.setChecked(prefs.getBoolean(key, true));
        s.setPadding(0, px(14), 0, 0);
        s.setOnCheckedChangeListener((CompoundButton bt, boolean c) ->
                prefs.edit().putBoolean(key, c).apply());
        return s;
    }

    private View slider(String label, String key, int def, int min, int max) {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(0, px(14), 0, 0);
        TextView t = new TextView(this);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15);
        int cur = prefs.getInt(key, def);
        t.setText(label + ": " + cur + " %");
        SeekBar bar = new SeekBar(this);
        bar.setMax(max - min);
        bar.setProgress(cur - min);
        bar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar sb, int p, boolean user) {
                int v = p + min;
                t.setText(label + ": " + v + " %");
                if (user) prefs.edit().putInt(key, v).apply();
            }
            @Override public void onStartTrackingTouch(SeekBar sb) { }
            @Override public void onStopTrackingTouch(SeekBar sb) { }
        });
        box.addView(t);
        box.addView(bar);
        box.setGravity(Gravity.START);
        return box;
    }
}
