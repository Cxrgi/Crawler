package dev.crawler.pet;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ComponentName;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.text.Editable;
import android.text.InputType;
import android.text.TextUtils;
import android.text.TextWatcher;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.WindowInsets;
import android.widget.Button;
import android.widget.CompoundButton;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;

import java.text.Collator;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/** Steuerzentrale: Bedienungshilfe einschalten, Spinnen wählen, Einstellungen. */
public class MainActivity extends Activity {

    private static final int BLUE = 0xFF1F45FF;
    private static final int PINK = 0xFFFF4F7B;

    private TextView status;
    private Button enableBtn;
    private TextView restrictedHint;
    private Button appInfoBtn;
    private TextView noneHint;
    private Button blockBtn;
    private final List<Switch> spiderSwitches = new ArrayList<>();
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
        int pad = px(20);
        col.setPadding(pad, pad, pad, pad);
        scroll.addView(col);
        scroll.setOnApplyWindowInsetsListener((v, insets) -> {
            int top, bottom;
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets i = insets.getInsets(WindowInsets.Type.systemBars()
                        | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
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
        title.setText("CRAWLER");
        title.setTypeface(Typeface.create(Typeface.MONOSPACE, Typeface.BOLD));
        title.setTextColor(Color.WHITE);
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 26);
        title.setPadding(px(10), px(6), px(10), px(6));
        title.setBackgroundColor(BLUE);
        col.addView(title, new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT));

        col.addView(text("Bildschirm-Haustiere. Die Spinnen krabbeln über alles und halten sich "
                + "dabei an App-Icons, Buttons und einzelnen Wörtern fest.", 15, 12));

        status = text("", 16, 16);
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
        appInfoBtn = button("App-Info öffnen", v -> startActivity(new Intent(
                Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                Uri.fromParts("package", getPackageName(), null))));
        col.addView(appInfoBtn);

        // ---- Spinnen
        col.addView(header("Spinnen"));
        col.addView(text("Wähle eine oder mehrere – alle krabbeln gleichzeitig.", 13, 4));
        noneHint = text("Keine Spinne aktiv.", 13, 6);
        noneHint.setTextColor(PINK);
        col.addView(noneHint);
        for (SpiderKind k : SpiderKind.ALL) if (!k.extra) col.addView(spiderCard(k));
        col.addView(header("V2-Varianten"));
        col.addView(text("Eine V2 mit einem besonderen Extra.", 13, 4));
        for (SpiderKind k : SpiderKind.ALL) if (k.extra) col.addView(spiderCard(k));

        // ---- Allgemein
        col.addView(header("Für alle Spinnen"));
        col.addView(toggle("Krabbeln", Prefs.ENABLED, true));
        col.addView(toggle("Reagiert aufs Tippen (flüchtet oder schaut neugierig)", Prefs.TAP, true));
        col.addView(slider("Größe", Prefs.SCALE, Prefs.DEFAULT_SCALE, 40, 160));
        col.addView(slider("Tempo", Prefs.SPEED, Prefs.DEFAULT_SPEED, 40, 220));
        col.addView(toggle("Schild „CRAWLER/0x“ anzeigen", Prefs.LABEL, true));
        col.addView(toggle("Gegriffene Wörter/Icons markieren", Prefs.HUD, true));

        // ---- Lieblingswörter
        col.addView(header("Lieblingswörter (ab V2)"));
        col.addView(text("Steht eins davon auf dem Bildschirm, läuft sie hin und freut sich. "
                + "Mit Komma trennen. Wird nur auf dem Handy verglichen.", 13, 4));
        EditText favs = new EditText(this);
        favs.setText(prefs.getString(Prefs.FAVS, Prefs.DEFAULT_FAVS));
        favs.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_MULTI_LINE);
        favs.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15);
        favs.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int a, int b, int c) { }
            @Override public void onTextChanged(CharSequence s, int a, int b, int c) { }
            @Override public void afterTextChanged(Editable e) {
                prefs.edit().putString(Prefs.FAVS, e.toString()).apply();
            }
        });
        col.addView(favs);

        // ---- Akku
        col.addView(header("Akku"));
        col.addView(text("Ruhen die Spinnen, wird fast nichts mehr gezeichnet; schlafende Spinnen "
                + "lassen auch die Bildschirm-Erkennung ruhen. Bewegungen laufen mit höchstens "
                + "60 Bildern/s, bei ausgeschaltetem Bildschirm pausiert alles.", 13, 4));
        col.addView(toggle("Bei Vollbild verstecken (Videos, Spiele)", Prefs.FS_HIDE, true));
        blockBtn = button("", v -> pickBlockedApps());
        col.addView(blockBtn);

        // ---- Tipps
        col.addView(header("Tipps"));
        col.addView(text("• Ziehe die Kachel „Crawler“ in die Schnelleinstellungen, um alle "
                + "Spinnen schnell schlafen zu legen.\n"
                + "• Berührungen gehen durch die Spinnen hindurch – sie stören nie beim Bedienen.\n"
                + "• V2 Shade misst grob die Helligkeit um sich herum (kleines Raster, wird sofort "
                + "verworfen), um hell oder dunkel zu werden. Dafür fragt Android bei der Bedienungshilfe nach Screenshots.\n"
                + "• Die App hat keine Internet-Berechtigung und speichert keine Inhalte.", 14, 6));
        col.addView(button("Zum Startbildschirm", v -> startActivity(new Intent(Intent.ACTION_MAIN)
                .addCategory(Intent.CATEGORY_HOME).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))));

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
        List<Integer> ids = Prefs.activeIds(prefs);
        noneHint.setVisibility(ids.isEmpty() ? View.VISIBLE : View.GONE);
        for (Switch s : spiderSwitches) {
            int id = (Integer) s.getTag();
            if (s.isChecked() != ids.contains(id)) s.setChecked(ids.contains(id));
        }
        int n = Prefs.blocked(prefs).size();
        blockBtn.setText(n == 0 ? "Apps ohne Spinnen auswählen"
                : "Apps ohne Spinnen: " + n + (n == 1 ? " App" : " Apps"));
    }

    private boolean isServiceEnabled() {
        String list = Settings.Secure.getString(getContentResolver(),
                Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES);
        if (list == null) return false;
        ComponentName me = new ComponentName(this, CrawlerService.class);
        TextUtils.SimpleStringSplitter sp = new TextUtils.SimpleStringSplitter(':');
        sp.setString(list);
        for (String s : sp) {
            if (me.equals(ComponentName.unflattenFromString(s))) return true;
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

    // ------------------------------------------------------------ Apps ausschließen
    private void pickBlockedApps() {
        PackageManager pm = getPackageManager();
        Intent launch = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER);
        List<ResolveInfo> infos = pm.queryIntentActivities(launch, 0);
        final List<String[]> apps = new ArrayList<>(); // {label, package}
        Set<String> seen = new HashSet<>();
        for (ResolveInfo ri : infos) {
            String pkg = ri.activityInfo.packageName;
            if (pkg.equals(getPackageName()) || !seen.add(pkg)) continue;
            apps.add(new String[]{String.valueOf(ri.loadLabel(pm)), pkg});
        }
        Collator coll = Collator.getInstance();
        Collections.sort(apps, (a, b) -> coll.compare(a[0], b[0]));
        final Set<String> blocked = Prefs.blocked(prefs);
        String[] labels = new String[apps.size()];
        boolean[] checked = new boolean[apps.size()];
        for (int i = 0; i < apps.size(); i++) {
            labels[i] = apps.get(i)[0];
            checked[i] = blocked.contains(apps.get(i)[1]);
        }
        new AlertDialog.Builder(this)
                .setTitle("Hier keine Spinnen")
                .setMultiChoiceItems(labels, checked, (d, which, isChecked) -> {
                    if (isChecked) blocked.add(apps.get(which)[1]);
                    else blocked.remove(apps.get(which)[1]);
                })
                .setPositiveButton("Fertig", (d, w) -> {
                    prefs.edit().putStringSet(Prefs.BLOCKED, new HashSet<>(blocked)).apply();
                    refresh();
                })
                .setNegativeButton("Abbrechen", null)
                .show();
    }

    // ------------------------------------------------------------ UI-Helfer
    private View spiderCard(SpiderKind k) {
        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.HORIZONTAL);
        card.setGravity(Gravity.CENTER_VERTICAL);
        card.setPadding(px(10), px(10), px(10), px(10));
        GradientDrawable bg = new GradientDrawable();
        bg.setCornerRadius(px(8));
        bg.setStroke(Math.max(1, px(1)), 0x55888888);
        bg.setColor(0x10888888);
        card.setBackground(bg);
        LinearLayout.LayoutParams clp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        clp.topMargin = px(10);
        card.setLayoutParams(clp);

        SpiderPreview preview = new SpiderPreview(this, k);
        card.addView(preview, new LinearLayout.LayoutParams(px(92), px(92)));

        LinearLayout texts = new LinearLayout(this);
        texts.setOrientation(LinearLayout.VERTICAL);
        texts.setPadding(px(12), 0, px(6), 0);
        LinearLayout.LayoutParams tlp = new LinearLayout.LayoutParams(0,
                LinearLayout.LayoutParams.WRAP_CONTENT, 1f);
        card.addView(texts, tlp);

        TextView name = new TextView(this);
        name.setText(k.title);
        name.setTypeface(Typeface.create(Typeface.MONOSPACE, Typeface.BOLD));
        name.setTextSize(TypedValue.COMPLEX_UNIT_SP, 18);
        texts.addView(name);

        TextView chip = new TextView(this);
        chip.setText(k.label + " · " + k.tagline);
        chip.setTypeface(Typeface.create(Typeface.MONOSPACE, Typeface.BOLD));
        chip.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11);
        chip.setTextColor(Color.WHITE);
        chip.setBackgroundColor(BLUE);
        chip.setPadding(px(5), px(2), px(5), px(2));
        LinearLayout.LayoutParams chipLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        chipLp.topMargin = px(3);
        texts.addView(chip, chipLp);

        TextView desc = new TextView(this);
        desc.setText(k.desc);
        desc.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13);
        desc.setLineSpacing(0, 1.1f);
        desc.setPadding(0, px(5), 0, 0);
        texts.addView(desc);

        Switch sw = new Switch(this);
        sw.setTag(k.id);
        sw.setChecked(Prefs.activeIds(prefs).contains(k.id));
        sw.setOnCheckedChangeListener((CompoundButton bt, boolean c) -> {
            Prefs.setActive(prefs, k.id, c);
            noneHint.setVisibility(Prefs.activeIds(prefs).isEmpty() ? View.VISIBLE : View.GONE);
        });
        spiderSwitches.add(sw);
        card.addView(sw);
        card.setOnClickListener(v -> sw.toggle());
        return card;
    }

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

    private View toggle(String label, String key, boolean def) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(0, px(14), 0, 0);
        TextView t = new TextView(this);
        t.setText(label);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15);
        row.addView(t, new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));
        Switch s = new Switch(this);
        s.setChecked(prefs.getBoolean(key, def));
        s.setOnCheckedChangeListener((CompoundButton bt, boolean c) ->
                prefs.edit().putBoolean(key, c).apply());
        row.addView(s);
        row.setOnClickListener(v -> s.toggle());
        return row;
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
        return box;
    }
}
