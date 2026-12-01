using Crawler.Core;
using Microsoft.Win32;
using SkiaSharp;
using static Crawler.Windows.Native;

namespace Crawler.Windows;

/// <summary>
/// Läuft im Infobereich der Taskleiste und verbindet alles: Overlay, Render-Thread, Scanner,
/// Beobachter, Einstellungen.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    readonly Settings settings;
    readonly NotifyIcon tray;
    readonly OverlayWindow overlay;
    readonly Engine engine;
    readonly Scanner scanner;
    readonly Watcher watcher;
    readonly System.Windows.Forms.Timer housekeeping;
    readonly float density;
    SettingsForm form;
    bool sessionLocked;
    volatile HashSet<string> favs;
    List<Anchor> lastAnchors = new();
    long nextShade;
    bool shadeBusy;
    int hkTicks;
    public static Icon AppIcon { get; } = LoadIcon();

    public TrayApp(bool showSettings)
    {
        settings = Settings.Load();
        favs = settings.FavSet();
        density = PrimaryDensity();

        var mon = PrimaryMonitor().rcMonitor;
        overlay = new OverlayWindow(mon.Left, mon.Top, mon.Width, mon.Height);
        engine = new Engine(overlay, density);

        watcher = new Watcher(() => scanner?.FocusRect as SKRect?);
        scanner = new Scanner(() => engine.Visible && !engine.AllAsleep, () => favs, () => overlay.Handle, OnScan);

        watcher.Click += (x, y) =>
        {
            engine.Post(s => s.OnUserActivity());
            if (settings.Tap && engine.Visible) engine.Post(s => s.OnTap(x, y));
            scanner.Trigger();
        };
        watcher.Wheel += () =>
        {
            engine.Post(s => s.OnUserActivity());
            if (engine.Visible) engine.Post(s => s.OnScroll());
            scanner.Trigger();
        };
        watcher.UserActivity += () => engine.Post(s => s.OnUserActivity());
        watcher.Typing += () =>
        {
            PushTypingArea();
            if (engine.Visible) engine.Post(s => s.OnTyping());
        };
        watcher.ForegroundChanged += () =>
        {
            engine.Post(s => s.OnWindowChanged());
            UpdateVisibility();
            scanner.Trigger();
        };
        watcher.Notification += () =>
        {
            if (engine.Visible) engine.Post(s => s.OnNotification());
        };

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.UserPreferenceChanged += OnUserPrefChanged;

        tray = new NotifyIcon { Icon = AppIcon, Text = "Crawler", Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowSettings(); };
        RebuildMenu();

        settings.Changed += ApplySettings;
        ApplySettings();
        overlay.Show();

        housekeeping = new System.Windows.Forms.Timer { Interval = 250 };
        housekeeping.Tick += (_, _) => Housekeeping();
        housekeeping.Start();

        if (showSettings) ShowSettings();
    }

    static Icon LoadIcon()
    {
        using var s = typeof(TrayApp).Assembly.GetManifestResourceStream("crawler.ico");
        return s != null ? new Icon(s) : SystemIcons.Application;
    }

    // ------------------------------------------------------------ Einstellungen
    void ApplySettings()
    {
        favs = settings.FavSet();
        var s = settings;
        var ids = s.Active.ToList();
        engine.Post(sc =>
        {
            sc.SetActive(ids);
            sc.SetLook(s.Scale, s.Speed, s.Label, s.Hud);
            sc.World.SystemDark = IsSystemDark();
        });
        engine.RequestFull();
        Autostart.Set(s.Autostart);
        UpdateVisibility();
        RebuildMenu();
        scanner.Trigger();
    }

    void UpdateVisibility()
    {
        bool blocked = settings.Blocked.Contains(watcher.ForegroundProcess);
        bool vis = settings.Enabled && settings.Active.Count > 0 && !sessionLocked
                   && !(settings.FsHide && watcher.Fullscreen) && !blocked;
        if (vis == engine.Visible) return;
        engine.Visible = vis;
        if (vis)
        {
            overlay.Show();
            overlay.KeepOnTop();
            scanner.Trigger();
        }
        else overlay.Hide();
    }

    void Housekeeping()
    {
        UpdateVisibility();
        if (!engine.Visible) return;
        if (++hkTicks % 8 == 0) overlay.KeepOnTop(); // alle 2 s wieder ganz nach vorne
        // Shade: Helligkeit messen (nur wenn eine Shade-Spinne wach ist)
        long now = Environment.TickCount64;
        if (engine.NeedsLuminance && !shadeBusy && now >= nextShade)
        {
            nextShade = now + 1000;
            shadeBusy = true;
            Task.Run(() =>
            {
                try
                {
                    var r = ShadeSampler.Sample(density);
                    if (r is var (g, cols, rows, cell)) engine.Post(s => s.World.SetLuminance(g, cols, rows, cell));
                }
                catch (Exception e) { Log.Write("shade", e); }
                finally { shadeBusy = false; }
            });
        }
        if (watcher.TypingArea == null && typingPushed)
        {
            typingPushed = false;
            PushAnchors();
        }
    }

    // ------------------------------------------------------------ Anker
    bool typingPushed;

    /// <summary>Kurzer Zustand fürs Einstellungsfenster (hilft bei der Fehlersuche).</summary>
    public static volatile string Status = "Starte …";

    void OnScan(List<Anchor> anchors, SKRect? _)
    {
        lastAnchors = anchors;
        int words = anchors.Count(a => a.Kind == Anchor.Word);
        Status = $"{DateTime.Now:HH:mm:ss} · {anchors.Count} Halte-Punkte ({words} Wörter/Texte) · vorne: "
                 + (string.IsNullOrEmpty(watcher.ForegroundProcess) ? "?" : watcher.ForegroundProcess)
                 + (engine.Visible ? "" : " · versteckt");
        PushAnchors();
    }

    void PushTypingArea()
    {
        typingPushed = true;
        PushAnchors();
    }

    void PushAnchors()
    {
        var list = new List<Anchor>(lastAnchors);
        var typing = watcher.TypingArea;
        if (typing is SKRect t)
        {
            // zu wenig zum Festhalten um den Cursor? Dann "Buchstaben" links vom Cursor annehmen
            int inside = list.Count(a => t.Contains(a.R.MidX, a.R.MidY));
            if (inside < 6)
            {
                float cell = 18 * density, y = t.MidY - 9 * density;
                for (int i = 0; i < 14; i++)
                {
                    float x = t.Right - 60 * density - (i + 1) * cell;
                    list.Add(new Anchor(new SKRect(x + 2, y, x + cell - 2, y + 18 * density), Anchor.Key));
                }
            }
        }
        var wa = PrimaryMonitor().rcWork;
        // Windows-Benachrichtigungen erscheinen unten rechts über der Taskleiste
        var status = new SKRect(wa.Right - 380 * density, wa.Bottom - 150 * density, wa.Right - 20 * density, wa.Bottom - 30 * density);
        float ox = overlay.X0, oy = overlay.Y0;
        engine.Post(s => s.SetAnchors(list, typing, status, ox, oy));
    }

    // ------------------------------------------------------------ Systemereignisse
    void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            sessionLocked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
            sessionLocked = false;
        UpdateVisibility();
    }

    void OnDisplayChanged(object sender, EventArgs e)
    {
        var mon = PrimaryMonitor().rcMonitor;
        overlay.Resize(mon.Left, mon.Top, mon.Width, mon.Height);
        engine.RequestFull();
        scanner.Trigger();
    }

    void OnUserPrefChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        bool dark = IsSystemDark();
        engine.Post(s => s.World.SystemDark = dark);
    }

    static bool IsSystemDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------ Menü
    void RebuildMenu()
    {
        var old = tray.ContextMenuStrip;
        var menu = new ContextMenuStrip();
        var head = new ToolStripMenuItem("CRAWLER") { Enabled = false, Font = new Font("Consolas", 9, FontStyle.Bold) };
        menu.Items.Add(head);
        menu.Items.Add(new ToolStripSeparator());
        foreach (var k in SpiderKind.All)
        {
            var item = new ToolStripMenuItem(k.Title) { Checked = settings.Active.Contains(k.Id), CheckOnClick = true };
            int id = k.Id;
            item.CheckedChanged += (_, _) =>
            {
                settings.SetActive(id, item.Checked);
                settings.Save();
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        var crawl = new ToolStripMenuItem("Krabbeln") { Checked = settings.Enabled, CheckOnClick = true };
        crawl.CheckedChanged += (_, _) =>
        {
            settings.Enabled = crawl.Checked;
            settings.Save();
        };
        menu.Items.Add(crawl);
        menu.Items.Add("Einstellungen …", null, (_, _) => ShowSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Beenden", null, (_, _) => ExitThread());
        tray.ContextMenuStrip = menu;
        if (old != null) BeginInvokeDispose(old);
    }

    static void BeginInvokeDispose(ContextMenuStrip m)
    {
        // nicht während das Menü noch offen ist entsorgen
        var t = new System.Windows.Forms.Timer { Interval = 500 };
        t.Tick += (_, _) =>
        {
            if (m.Visible) return;
            t.Dispose();
            m.Dispose();
        };
        t.Start();
    }

    public void ShowSettings()
    {
        if (form == null || form.IsDisposed)
        {
            form = new SettingsForm(settings, density);
            form.FormClosed += (_, _) => form = null;
            form.Show();
        }
        else
        {
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
        }
    }

    protected override void ExitThreadCore()
    {
        housekeeping.Stop();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPrefChanged;
        tray.Visible = false;
        tray.Dispose();
        watcher.Dispose();
        scanner.Dispose();
        engine.Dispose();
        overlay.Dispose();
        form?.Close();
        base.ExitThreadCore();
    }
}

internal static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void Set(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key, true);
            if (k == null) return;
            if (on) k.SetValue("Crawler", $"\"{Environment.ProcessPath}\" --tray");
            else if (k.GetValue("Crawler") != null) k.DeleteValue("Crawler");
        }
        catch (Exception e) { Log.Write("autostart", e); }
    }
}
