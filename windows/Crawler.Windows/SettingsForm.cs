using System.Diagnostics;
using System.Drawing.Drawing2D;
using Crawler.Core;
using SkiaSharp;

namespace Crawler.Windows;

/// <summary>Einstellungsfenster: Spinnen wählen, Größe/Tempo, Lieblingswörter, Akku, Autostart.</summary>
internal sealed class SettingsForm : Form
{
    static readonly Color Blue = Color.FromArgb(0x1F, 0x45, 0xFF);
    static readonly Color Pink = Color.FromArgb(0xFF, 0x4F, 0x7B);

    readonly Settings settings;
    readonly float d;
    readonly FlowLayoutPanel col;
    readonly int contentWidth;
    readonly Dictionary<int, CheckBox> spiderBoxes = new();
    CheckBox enabledBox;
    Label noneHint;
    Button blockBtn;
    bool syncing;
    readonly System.Windows.Forms.Timer favSave = new() { Interval = 700 };

    public SettingsForm(Settings settings, float density)
    {
        this.settings = settings;
        d = density;
        Text = "Crawler";
        Icon = TrayApp.AppIcon;
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Segoe UI", 9.5f * 1f);
        StartPosition = FormStartPosition.CenterScreen;
        contentWidth = S(520);
        ClientSize = new Size(contentWidth + S(70), Math.Min(S(820), Screen.PrimaryScreen.WorkingArea.Height - S(60)));
        MinimumSize = new Size(S(420), S(400));

        col = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(S(20), S(16), S(20), S(20)),
        };
        Controls.Add(col);

        var title = new Label
        {
            Text = "CRAWLER",
            Font = new Font("Consolas", 20, FontStyle.Bold),
            ForeColor = Color.White,
            BackColor = Blue,
            AutoSize = true,
            Padding = new Padding(S(8), S(4), S(8), S(4)),
        };
        col.Controls.Add(title);
        col.Controls.Add(Text_("Bildschirm-Spinnen für den Desktop. Sie krabbeln über alle Monitore und halten "
            + "sich dabei an Icons, Taskleiste, Buttons und einzelnen Wörtern fest. Klicks gehen einfach "
            + "durch sie hindurch.", 10));

        col.Controls.Add(Header("Spinnen"));
        col.Controls.Add(Text_("Wähle eine oder mehrere – alle krabbeln gleichzeitig.", 9));
        noneHint = Text_("Keine Spinne aktiv.", 9);
        noneHint.ForeColor = Pink;
        col.Controls.Add(noneHint);
        foreach (var k in SpiderKind.All.Where(k => !k.Extra)) col.Controls.Add(Card(k));
        col.Controls.Add(Header("V2-Varianten"));
        col.Controls.Add(Text_("Eine V2 mit einem besonderen Extra.", 9));
        foreach (var k in SpiderKind.All.Where(k => k.Extra)) col.Controls.Add(Card(k));

        col.Controls.Add(Header("Für alle Spinnen"));
        enabledBox = Check("Krabbeln", settings.Enabled, v => settings.Enabled = v);
        col.Controls.Add(enabledBox);
        col.Controls.Add(Check("Reagiert auf Klicks (flüchtet oder schaut neugierig nach)", settings.Tap, v => settings.Tap = v));
        col.Controls.Add(Slider("Größe", settings.Scale, 40, 200, v => settings.Scale = v));
        col.Controls.Add(Slider("Tempo", settings.Speed, 40, 220, v => settings.Speed = v));
        col.Controls.Add(Check("Schild „CRAWLER/0x“ anzeigen", settings.Label, v => settings.Label = v));
        col.Controls.Add(Check("Gegriffene Wörter/Icons markieren", settings.Hud, v => settings.Hud = v));
        col.Controls.Add(Check("Glitch-Skin: Pixel-Körper, Extra-Gelenk, Comic-Glitches und Teleport-Sprünge",
            settings.GlitchSkin, v => settings.GlitchSkin = v));

        col.Controls.Add(Header("V3 Smart"));
        col.Controls.Add(Check("Gedankenblasen (offline – nichts verlässt den PC)", settings.Thoughts, v => settings.Thoughts = v));
        col.Controls.Add(Check("KI formuliert die Gedanken (eingebautes Sprachmodell Gemma 3, läuft nur auf diesem PC)",
            settings.AiThoughts, v => settings.AiThoughts = v));
        col.Controls.Add(Text_("Die KI bekommt einen kurzen Steckbrief: was gerade passiert, Programm und Fenstertitel, "
            + "Uhrzeit, ein paar Wörter in der Nähe der Spinne, ihre Laune und Erinnerungen – und schreibt daraus einen "
            + "Gedanken. Sie rechnet im Hintergrund mit niedriger Priorität (ein paar Sekunden pro Gedanke, ca. 2 GB "
            + "Arbeitsspeicher) und braucht einen Prozessor mit AVX2. Ist sie aus oder nicht möglich, kommen feste Sprüche.", 9));
        col.Controls.Add(Check("Augen: V3 schaut sich ab und zu den Bildschirm an und kommentiert, was sie sieht",
            settings.Eyes, v => settings.Eyes = v));
        col.Controls.Add(Text_("Braucht die Datei Crawler-Augen.gguf im selben Ordner wie die EXE (eigener Download im "
            + "GitHub-Release, ca. 850 MB). Alle 2,5–5 Minuten macht sie ein Foto von dem Monitor, auf dem sie sitzt, und "
            + "das eingebaute Bildmodell schaut es an – nur im Arbeitsspeicher, nichts wird gespeichert oder verschickt. "
            + "Bei Fenstern mit Passwort, Banking, Login oder Inkognito im Titel schaut sie weg, auf Akku auch. Ein Blick dauert je nach "
            + "Prozessor etwa 15–60 Sekunden im Hintergrund (niedrige Priorität, ca. 1 GB zusätzlicher Arbeitsspeicher).", 9));
        col.Controls.Add(Text_("Laune der V3 (die erste, wenn mehrere laufen):", 9));
        var moodBars = new[] { ("Energie", Color.FromArgb(0x1D, 0xB9, 0x54)), ("Hunger", Pink), ("Neugier", Blue), ("Vertrauen", Color.FromArgb(0xF5, 0xA6, 0x23)) }
            .Select(m => MoodBar(m.Item1, m.Item2)).ToArray();
        foreach (var (panel, _, _) in moodBars) col.Controls.Add(panel);
        var moodTick = new System.Windows.Forms.Timer { Interval = 1000 };
        moodTick.Tick += (_, _) =>
        {
            var mood = TrayApp.Instance?.Mood;
            float[] v = mood is var (e, h, c, t) ? new[] { e, h, c, t } : null;
            for (int i = 0; i < 4; i++)
            {
                moodBars[i].Item2.Value = v == null ? 0 : (int)Math.Clamp(v[i], 0, 100);
                moodBars[i].Item3.Text = v == null ? "–" : ((int)v[i]).ToString();
            }
        };
        moodTick.Start();
        FormClosed += (_, _) => moodTick.Dispose();
        col.Controls.Add(Text_("Energie sinkt beim Laufen und steigt beim Schlafen. Hunger steigt mit der Zeit – "
            + "dann jagt sie den Mauszeiger. Neugier steigt bei neuen Wörtern, Videos und Fensterwechseln. "
            + "Vertrauen steigt durchs Streicheln (Zeiger ruhig über ihr) und sinkt durchs Wegscheuchen. "
            + "Das Gedächtnis (Lieblingsplätze, Schlafplatz, Programmzeiten, Vertrauen) liegt nur in "
            + "%APPDATA%\\Crawler\\memory.json.", 9));
        var resetMem = new Button { Text = "Gedächtnis löschen", AutoSize = true, Margin = new Padding(0, S(8), 0, 0) };
        resetMem.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Lieblingsplätze, Schlafplatz, Programmzeiten und Vertrauen vergessen?", "Crawler",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                TrayApp.Instance?.ResetMemory();
        };
        col.Controls.Add(resetMem);

        col.Controls.Add(Header("Lieblingswörter (ab V2)"));
        col.Controls.Add(Text_("Steht eins davon auf dem Bildschirm, läuft sie hin und freut sich. Mit Komma "
            + "trennen. Wird nur auf diesem PC verglichen.", 9));
        var favs = new TextBox
        {
            Text = settings.Favs,
            Multiline = true,
            Width = contentWidth,
            Height = S(46),
            Margin = new Padding(0, S(6), 0, 0),
        };
        favSave.Tick += (_, _) =>
        {
            favSave.Stop();
            settings.Favs = favs.Text;
            settings.Save();
        };
        favs.TextChanged += (_, _) =>
        {
            favSave.Stop();
            favSave.Start();
        };
        col.Controls.Add(favs);

        col.Controls.Add(Header("Akku & Programme"));
        col.Controls.Add(Text_("Ruhen die Spinnen, wird fast nichts mehr gezeichnet; schlafende Spinnen lassen "
            + "auch das Hinschauen ruhen. Bewegung läuft mit höchstens 60 Bildern/s und es wird nur der "
            + "Bereich um die Spinnen neu gezeichnet. Ruhiger Bildschirm → seltener hinschauen. Gesperrter PC → "
            + "alles pausiert.", 9));
        col.Controls.Add(Check("Monitore mit Vollbild meiden (Spiele, Vollbild-Videos) – die Spinnen wechseln dann auf "
            + "einen anderen Monitor", settings.FsHide, v => settings.FsHide = v));
        blockBtn = new Button { AutoSize = true, Margin = new Padding(0, S(8), 0, 0), Padding = new Padding(S(6), S(2), S(6), S(2)) };
        blockBtn.Click += (_, _) => PickBlocked();
        col.Controls.Add(blockBtn);
        col.Controls.Add(Check("Mit Windows starten", settings.Autostart, v => settings.Autostart = v));

        col.Controls.Add(Header("Gut zu wissen"));
        col.Controls.Add(Text_("• Crawler läuft im Infobereich der Taskleiste weiter (Spinnen-Symbol unten rechts, "
            + "evtl. unter dem Pfeil ^). Rechtsklick dort: Spinnen an/aus, Beenden.\n"
            + "• Die Spinnen „sehen“: Crawler macht ein paar Mal pro Sekunde ein Bildschirmfoto (ohne die "
            + "Spinnen) und sucht darin Icons, Buttons und Wörter. In der Nähe der Spinnen liest die in Windows "
            + "eingebaute Texterkennung echte Wörter. Alles bleibt im Speicher und wird sofort überschrieben – "
            + "nichts wird gespeichert oder gesendet.\n"
            + "• Klicks und Mausrad werden nur als „passiert gerade“ erkannt. Tastendrücke werden nicht "
            + "mitgelesen – Tippen wird nur daran erkannt, dass eine Eingabe ohne Maus kam.\n"
            + "• Nur das Gedächtnis von V3 wird gespeichert (Plätze, Programmnamen + Minuten, Vertrauen), keine Texte.\n"
            + "• Crawler hat keinen Internetzugriff.\n"
            + "• Das eingebaute Sprachmodell ist Gemma 3 4B von Google. Gemma is provided under and subject to the Gemma "
            + "Terms of Use found at ai.google.dev/gemma/terms.", 9));

        col.Controls.Add(Header("Status"));
        var status = Text_(TrayApp.Status, 8.5f);
        status.Font = new Font("Consolas", 8.5f);
        col.Controls.Add(status);
        col.Controls.Add(Text_("Probleme? Fehler stehen in %APPDATA%\\Crawler\\log.txt", 8.5f));
        var tick = new System.Windows.Forms.Timer { Interval = 1000 };
        tick.Tick += (_, _) => status.Text = TrayApp.Status;
        tick.Start();
        FormClosed += (_, _) => tick.Dispose();

        settings.Changed += SyncFromSettings;
        FormClosed += (_, _) => settings.Changed -= SyncFromSettings;
        SyncFromSettings();
    }

    int S(float px) => (int)Math.Round(px * d);

    void SyncFromSettings()
    {
        if (IsDisposed) return;
        syncing = true;
        foreach (var (id, box) in spiderBoxes) box.Checked = settings.Active.Contains(id);
        enabledBox.Checked = settings.Enabled;
        noneHint.Visible = settings.Active.Count == 0;
        int n = settings.Blocked.Count;
        blockBtn.Text = n == 0 ? "Programme ohne Spinnen auswählen …" : $"Programme ohne Spinnen: {n} …";
        syncing = false;
    }

    // ------------------------------------------------------------ Bausteine
    Label Text_(string s, float size) => new()
    {
        Text = s,
        AutoSize = true,
        MaximumSize = new Size(contentWidth, 0),
        Font = new Font("Segoe UI", size),
        Margin = new Padding(0, S(6), 0, 0),
    };

    Label Header(string s) => new()
    {
        Text = s.ToUpperInvariant(),
        AutoSize = true,
        Font = new Font("Consolas", 10, FontStyle.Bold),
        ForeColor = Pink,
        Margin = new Padding(0, S(22), 0, 0),
    };

    CheckBox Check(string label, bool value, Action<bool> set)
    {
        var c = new CheckBox
        {
            Text = label,
            Checked = value,
            AutoSize = true,
            MaximumSize = new Size(contentWidth, 0),
            Margin = new Padding(0, S(8), 0, 0),
        };
        c.CheckedChanged += (_, _) =>
        {
            if (syncing) return;
            set(c.Checked);
            settings.Save();
        };
        return c;
    }

    (Control, ProgressBar, Label) MoodBar(string label, Color color)
    {
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0, S(4), 0, 0) };
        var l = new Label { Text = label, Width = S(80), TextAlign = ContentAlignment.MiddleLeft, Height = S(20) };
        var bar = new ProgressBar { Width = S(300), Height = S(14), Maximum = 100, Style = ProgressBarStyle.Continuous, ForeColor = color, Margin = new Padding(0, S(3), 0, 0) };
        var v = new Label { Text = "–", Width = S(40), Height = S(20), TextAlign = ContentAlignment.MiddleLeft };
        p.Controls.Add(l);
        p.Controls.Add(bar);
        p.Controls.Add(v);
        return (p, bar, v);
    }

    Control Slider(string label, int value, int min, int max, Action<int> set)
    {
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0, S(8), 0, 0) };
        var l = new Label { Text = $"{label}: {value} %", AutoSize = true };
        var bar = new TrackBar
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            TickFrequency = 20,
            Width = contentWidth,
            SmallChange = 5,
            LargeChange = 20,
        };
        var t = new System.Windows.Forms.Timer { Interval = 250 };
        t.Tick += (_, _) =>
        {
            t.Stop();
            set(bar.Value);
            settings.Save();
        };
        bar.ValueChanged += (_, _) =>
        {
            l.Text = $"{label}: {bar.Value} %";
            t.Stop();
            t.Start();
        };
        p.Controls.Add(l);
        p.Controls.Add(bar);
        return p;
    }

    Control Card(SpiderKind k)
    {
        int pv = S(96);
        var card = new Panel
        {
            Width = contentWidth,
            Margin = new Padding(0, S(10), 0, 0),
            Padding = new Padding(S(10)),
        };
        card.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(0x70, 0x88, 0x88, 0x88), Math.Max(1, d));
            using var path = Rounded(new Rectangle(0, 0, card.Width - 1, card.Height - 1), S(8));
            e.Graphics.DrawPath(pen, path);
        };
        var pic = new PictureBox { Image = PreviewImage(k, pv), Width = pv, Height = pv, Left = S(10), Top = S(10) };
        card.Controls.Add(pic);

        int tx = pv + S(22), tw = contentWidth - tx - S(90);
        var name = new Label { Text = k.Title, Font = new Font("Consolas", 13, FontStyle.Bold), AutoSize = true, Left = tx, Top = S(8) };
        var chip = new Label
        {
            Text = k.Label + " · " + k.Tagline,
            Font = new Font("Consolas", 8.5f, FontStyle.Bold),
            ForeColor = Color.White,
            BackColor = Blue,
            AutoSize = true,
            MaximumSize = new Size(tw, 0),
            Padding = new Padding(S(4), S(1), S(4), S(1)),
            Left = tx,
        };
        var desc = new Label { Text = k.Desc, AutoSize = true, MaximumSize = new Size(tw, 0), Left = tx, Font = new Font("Segoe UI", 9) };
        var box = new CheckBox { Text = "aktiv", AutoSize = true, Checked = settings.Active.Contains(k.Id) };
        NumericUpDown count = null;
        if (k.Smart)
        {
            count = new NumericUpDown { Minimum = 1, Maximum = 3, Value = Math.Clamp(settings.V3Count, 1, 3), Width = S(44) };
            count.ValueChanged += (_, _) =>
            {
                if (syncing) return;
                settings.V3Count = (int)count.Value;
                settings.Save();
            };
        }
        box.CheckedChanged += (_, _) =>
        {
            if (syncing) return;
            settings.SetActive(k.Id, box.Checked);
            settings.Save();
        };
        spiderBoxes[k.Id] = box;
        card.Controls.Add(name);
        card.Controls.Add(chip);
        card.Controls.Add(desc);
        card.Controls.Add(box);
        Label countLabel = null;
        if (count != null)
        {
            countLabel = new Label { Text = "Anzahl", AutoSize = true, Font = new Font("Segoe UI", 8) };
            card.Controls.Add(count);
            card.Controls.Add(countLabel);
        }
        void Layout_()
        {
            chip.Top = name.Bottom + S(4);
            desc.Top = chip.Bottom + S(6);
            card.Height = Math.Max(pic.Bottom, desc.Bottom) + S(12);
            box.Left = card.Width - box.Width - S(12);
            box.Top = (card.Height - box.Height) / 2;
            if (count != null)
            {
                count.Left = card.Width - count.Width - S(14);
                count.Top = box.Bottom + S(10);
                countLabel.Left = count.Left;
                countLabel.Top = count.Top - countLabel.Height + S(2) - S(16);
                box.Top -= S(18);
                count.Top = box.Bottom + S(20);
                countLabel.Top = box.Bottom + S(4);
                card.Height = Math.Max(card.Height, count.Bottom + S(12));
            }
        }
        card.HandleCreated += (_, _) => Layout_();
        name.SizeChanged += (_, _) => Layout_();
        desc.SizeChanged += (_, _) => Layout_();
        Layout_();
        foreach (Control c in new Control[] { card, pic, name, desc })
            c.Click += (_, _) => box.Checked = !box.Checked;
        return card;
    }

    static GraphicsPath Rounded(Rectangle r, int rad)
    {
        var p = new GraphicsPath();
        p.AddArc(r.Left, r.Top, rad * 2, rad * 2, 180, 90);
        p.AddArc(r.Right - rad * 2, r.Top, rad * 2, rad * 2, 270, 90);
        p.AddArc(r.Right - rad * 2, r.Bottom - rad * 2, rad * 2, rad * 2, 0, 90);
        p.AddArc(r.Left, r.Bottom - rad * 2, rad * 2, rad * 2, 90, 90);
        p.CloseFigure();
        return p;
    }

    Image PreviewImage(SpiderKind k, int size)
    {
        using var bmp = Scene.Preview(k, size, d);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return Image.FromStream(new MemoryStream(data.ToArray()));
    }

    // ------------------------------------------------------------ Programme ausschließen
    void PickBlocked()
    {
        var names = new SortedSet<string>(settings.Blocked);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrEmpty(p.MainWindowTitle))
                    names.Add(p.ProcessName.ToLowerInvariant());
            }
            catch { }
            finally { p.Dispose(); }
        }
        names.Remove("crawler");
        using var dlg = new Form
        {
            Text = "Programme ohne Spinnen",
            Icon = TrayApp.AppIcon,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(S(360), S(440)),
            MinimizeBox = false,
            MaximizeBox = false,
            Font = Font,
        };
        var info = new Label
        {
            Text = "In diesen Programmen verstecken sich die Spinnen. (Liste: gerade geöffnete Programme)",
            Dock = DockStyle.Top,
            Height = S(44),
            Padding = new Padding(S(10), S(8), S(10), 0),
        };
        var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
        foreach (var n in names) list.Items.Add(n, settings.Blocked.Contains(n));
        var ok = new Button { Text = "Fertig", Dock = DockStyle.Bottom, Height = S(36), DialogResult = DialogResult.OK };
        dlg.Controls.Add(list);
        dlg.Controls.Add(info);
        dlg.Controls.Add(ok);
        dlg.AcceptButton = ok;
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            settings.Blocked = list.CheckedItems.Cast<string>().ToList();
            settings.Save();
        }
    }
}
