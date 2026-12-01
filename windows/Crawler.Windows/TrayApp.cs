using System.Text.Json;
using Crawler.Brain;
using Crawler.Core;
using Microsoft.Win32;
using SkiaSharp;
using static Crawler.Windows.Native;

namespace Crawler.Windows;

/// <summary>
/// Läuft im Infobereich der Taskleiste und verbindet alles: ein Overlay pro Monitor, den
/// Render-Thread, die Augen (Bildanalyse + Texterkennung), den Beobachter, das Gedächtnis von V3
/// und die Einstellungen.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    readonly Settings settings;
    readonly NotifyIcon tray;
    readonly Engine engine;
    readonly Seer seer;
    readonly Watcher watcher;
    Thinker thinker;
    readonly System.Windows.Forms.Timer housekeeping;
    readonly float density;
    readonly HashSet<IntPtr> ownWindows = new();
    List<ScreenInfo> monitors = new();
    List<Engine.Screen> screens = new();
    (float x, float y, float w, float h) virt;
    volatile HashSet<int> hiddenMonitors = new();
    SettingsForm form;
    bool sessionLocked;
    volatile HashSet<string> favs;
    List<Anchor> lastAnchors = new();
    int hkTicks;
    string hiddenReason = "";
    string lastApp = "";
    DateTime appTick = DateTime.Now;

    public static Icon AppIcon { get; } = LoadIcon();
    /// <summary>Kurzer Zustand fürs Einstellungsfenster (hilft bei der Fehlersuche).</summary>
    public static volatile string Status = "Starte …";
    public static TrayApp Instance { get; private set; }

    public TrayApp(bool showSettings)
    {
        Instance = this;
        settings = Settings.Load();
        favs = settings.FavSet();
        density = PrimaryDensity();
        engine = new Engine(density);
        LoadMemory();
        BuildScreens();

        watcher = new Watcher(() => monitors, ownWindows);
        seer = new Seer(density, () => monitors, () => hiddenMonitors, () => engine.Visible && !engine.AllAsleep,
            () => engine.SpiderPositions, () => favs, () => virt, OnSeen);

        watcher.Click += (x, y) =>
        {
            engine.Post(s => s.OnUserActivity());
            if (settings.Tap && engine.Visible) engine.Post(s => s.OnTap(x, y));
            seer.Trigger();
        };
        watcher.Wheel += () =>
        {
            engine.Post(s => s.OnUserActivity());
            if (engine.Visible) engine.Post(s => s.OnScroll());
            seer.Trigger();
        };
        watcher.UserActivity += () => engine.Post(s => s.OnUserActivity(), quiet: true);
        watcher.Typing += () =>
        {
            var area = watcher.TypingArea;
            engine.Post(s => s.SetTyping(area));
            if (engine.Visible) engine.Post(s => s.OnTyping());
        };
        watcher.ForegroundChanged += () =>
        {
            engine.Post(s => s.OnWindowChanged());
            UpdateVisibility();
            seer.Trigger();
        };
        watcher.Notification += () => { if (engine.Visible) engine.Post(s => s.OnNotification()); };
        watcher.WindowMoved += (old, dx, dy) =>
        {
            var r = new SKRect(old.Left, old.Top, old.Right, old.Bottom);
            engine.Post(s => s.OnWindowMoved(r, dx, dy));
        };
        watcher.Cursor += (shown, x, y, vx, vy) => engine.Post(s => s.SetCursor(shown, x, y, vx, vy), quiet: true);

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.UserPreferenceChanged += OnUserPrefChanged;

        tray = new NotifyIcon { Icon = AppIcon, Text = "Crawler", Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowSettings(); };
        RebuildMenu();

        settings.Changed += ApplySettings;
        ApplySettings();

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

    // ------------------------------------------------------------ Monitore
    void BuildScreens()
    {
        foreach (var s in screens)
        {
            ownWindows.Remove(s.Window.Handle);
            s.Window.Dispose();
        }
        monitors = Native.Monitors();
        if (monitors.Count == 0) monitors.Add(new ScreenInfo(IntPtr.Zero, PrimaryMonitor().rcMonitor, PrimaryMonitor().rcWork, true));
        int minX = monitors.Min(m => m.Bounds.Left), minY = monitors.Min(m => m.Bounds.Top);
        int maxX = monitors.Max(m => m.Bounds.Right), maxY = monitors.Max(m => m.Bounds.Bottom);
        virt = (minX, minY, maxX - minX, maxY - minY);
        var list = new List<Engine.Screen>();
        for (int i = 0; i < monitors.Count; i++)
        {
            var b = monitors[i].Bounds;
            var win = new OverlayWindow(b.Left, b.Top, b.Width, b.Height);
            ownWindows.Add(win.Handle);
            list.Add(new Engine.Screen
            {
                Window = win,
                Viewport = new SKRect(b.Left - minX, b.Top - minY, b.Right - minX, b.Bottom - minY),
                Key = i,
                Hidden = true,
            });
        }
        screens = list;
        engine.SetScreens(list);
        hiddenMonitors = new HashSet<int>();
        var primaryWork = monitors[0].Work;
        float d = density;
        // Windows-Benachrichtigungen erscheinen unten rechts auf dem Hauptmonitor
        var status = new SKRect(primaryWork.Right - 380 * d, primaryWork.Bottom - 150 * d, primaryWork.Right - 20 * d, primaryWork.Bottom - 30 * d);
        var v = virt;
        engine.Post(s =>
        {
            s.SetOrigin(v.x, v.y);
            s.World.Status = SKRect.Create(status.Left - v.x, status.Top - v.y, status.Width, status.Height);
        });
        ApplyAreas(force: true);
    }

    /// <summary>Monitore, die gerade gemieden werden (Vollbild, ausgeschlossenes Programm).</summary>
    HashSet<int> ComputeHidden(List<string> reasons)
    {
        var hide = new HashSet<int>();
        if (watcher == null) return hide;
        if (settings.FsHide && watcher.FullscreenMonitors.Count > 0)
        {
            hide.UnionWith(watcher.FullscreenMonitors);
            reasons.Add(watcher.FullscreenInfo);
        }
        if (settings.Blocked.Contains(watcher.ForegroundProcess) && watcher.ForegroundWindow != IntPtr.Zero)
        {
            var mon = MonitorFromWindow(watcher.ForegroundWindow, MONITOR_DEFAULTTONEAREST);
            int idx = monitors.FindIndex(m => m.Handle == mon);
            if (idx >= 0 && hide.Add(idx)) reasons.Add($"{watcher.ForegroundProcess} (ausgeschlossen) auf Monitor {idx + 1}");
        }
        return hide;
    }

    /// <summary>Begehbare Flächen = alle Monitore ohne Vollbild/ausgeschlossene Programme.</summary>
    void ApplyAreas(bool force = false)
    {
        var reasons = new List<string>();
        var hide = ComputeHidden(reasons);
        hiddenReason = string.Join(" · ", reasons);
        bool want = settings.Enabled && settings.Active.Count > 0 && !sessionLocked;
        bool vis = want && hide.Count < screens.Count;
        if (vis != engine.Visible)
        {
            engine.Visible = vis;
            force = true;
            if (vis) seer?.Trigger();
        }
        if (!force && hide.SetEquals(hiddenMonitors)) return;
        hiddenMonitors = hide;
        var areas = new List<SKRect>();
        for (int i = 0; i < screens.Count; i++)
        {
            bool h = hide.Contains(i) || !vis;
            screens[i].Hidden = h;
            if (h) screens[i].Window.Hide();
            else
            {
                screens[i].Window.Show();
                screens[i].Window.KeepOnTop();
            }
            if (!hide.Contains(i)) areas.Add(screens[i].Viewport);
        }
        var v = virt;
        if (areas.Count > 0) engine.Post(s => s.SetAreas(areas, (int)v.w, (int)v.h));
        engine.RequestFull();
    }

    // ------------------------------------------------------------ Einstellungen
    void ApplySettings()
    {
        favs = settings.FavSet();
        var s = settings;
        var ids = s.Active.ToList();
        engine.Post(sc =>
        {
            sc.SetLook(s.Scale, s.Speed, s.Label, s.Hud, s.GlitchSkin, s.Thoughts);
            sc.SetActive(ids, s.V3Count);
            sc.World.SystemDark = IsSystemDark();
        });
        engine.RequestFull();
        Autostart.Set(s.Autostart);
        UpdateThinker();
        UpdateVisibility();
        RebuildMenu();
        seer.Trigger();
    }

    void UpdateVisibility() => ApplyAreas();

    void Housekeeping()
    {
        UpdateVisibility();
        hkTicks++;
        if (engine.Visible && hkTicks % 8 == 0)
            foreach (var s in screens) if (!s.Hidden) s.Window.KeepOnTop();
        // Programm-Zeit fürs Gedächtnis und die Gedanken
        if (hkTicks % 4 == 0)
        {
            var now = DateTime.Now;
            double minutes = (now - appTick).TotalMinutes;
            appTick = now;
            string app = watcher.ForegroundProcess, title = watcher.ForegroundTitle;
            float inApp = watcher.MinutesInApp, rate = watcher.TypingRate;
            bool active = engine.Visible;
            engine.Post(s =>
            {
                s.SetAppInfo(app, inApp, rate, title);
                if (active && s.HasSmart && minutes < 1) s.World.Memory.AddAppTime(app, minutes);
            }, quiet: true);
            if (app != lastApp) lastApp = app;
        }
        if (hkTicks % 240 == 0) SaveMemory(); // jede Minute
        string vis = engine.Visible ? "" : " · versteckt" + (sessionLocked ? " (PC gesperrt)" : "");
        if (!string.IsNullOrEmpty(hiddenReason)) vis += " · " + hiddenReason;
        if (!settings.Enabled) vis = " · Krabbeln aus";
        Status = statusCore + vis + "\nKI-Gedanken: " + AiStatus;
    }

    string statusCore = "";

    void OnSeen(Seer.Output o)
    {
        lastAnchors = o.Anchors;
        int words = o.Anchors.Count(a => a.Kind == Anchor.Word);
        statusCore = $"{DateTime.Now:HH:mm:ss} · {monitors.Count} Monitor(e) · {o.Anchors.Count} Halte-Punkte ({words} Wörter) · " +
                     $"Texterkennung: {o.OcrWords} Wörter ({seer.OcrLanguage}) · {o.Millis} ms" +
                     (o.Motion != null ? " · Bewegung erkannt" : "");
        var list = o.Anchors;
        var typing = watcher.TypingArea;
        engine.Post(s =>
        {
            s.SetAnchors(list, typing, null);
            s.SetMotion(o.Motion, o.MotionStrength);
            if (o.Words != null) s.SetWords(o.Words);
            if (o.Lum != null) s.World.SetLuminance(o.Lum, o.LumCols, o.LumRows, o.LumCell);
        });
    }

    // ------------------------------------------------------------ KI-Gedanken
    string AiStatus => !settings.Thoughts ? "aus (Gedankenblasen aus)" : !settings.AiThoughts ? "aus (feste Sprüche)"
        : !settings.Active.Contains(5) ? "aus (nur V3 denkt)"
        : thinker == null ? "aus" : thinker.Status + "\nAugen: " + (!settings.Eyes ? "aus" : thinker.EyesStatus
            + (thinker.LastSeen is { } seen ? " · zuletzt gesehen: " + (seen.Length > 90 ? seen[..90] + " …" : seen) : ""));

    /// <summary>
    /// Startet das Sprachmodell nur, wenn es gebraucht wird (Gedankenblasen + KI an + V3 aktiv).
    /// Das Modell steckt in der EXE und wird von dort eingeblendet – nichts wird entpackt.
    /// </summary>
    void UpdateThinker()
    {
        bool want = settings.Thoughts && settings.AiThoughts && settings.Active.Contains(5);
        if (want && thinker == null)
        {
            thinker = new Thinker(AiContext.System, FindModel, FindEyes);
            thinker.Done += (tag, text) =>
            {
                var ticket = (AiTicket)tag;
                engine.Post(s => ticket.Spider.AiThought(ticket.Seq, text));
            };
            var t = thinker;
            var st = settings;
            engine.Post(s =>
            {
                var w = s.World;
                // auf Akku wird nicht hingeschaut (ein Blick rechnet einige Sekunden auf allen Kernen)
                w.CanSee = () => t.CanSee && st.Eyes && SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline;
                w.AiRequest = (ticket, text) =>
                {
                    Func<byte[]> look = null;
                    if (ticket.Look)
                    {
                        // nur wenn erlaubt und kein privates Fenster vorne ist
                        if (!st.Eyes || !Look.Allowed(w.WindowTitle)) return false;
                        int x = (int)(ticket.Spider.X + w.OffX), y = (int)(ticket.Spider.Y + w.OffY);
                        look = () => Look.Snap(x, y, Thinker.ImageSize);
                    }
                    return t.Request(ticket, text, raw => AiContext.Accept(raw, ticket), look);
                };
            });
        }
        else if (!want && thinker != null)
        {
            var old = thinker;
            thinker = null;
            engine.Post(s =>
            {
                s.World.AiRequest = null;
                s.World.CanSee = null;
            });
            Task.Run(() => old.Dispose());
        }
    }

    static (string, long, long)? FindModel()
    {
        var exe = Environment.ProcessPath;
        var inExe = exe == null ? null : Thinker.FindAppended(exe);
        if (inExe != null) return inExe;
        // zum Entwickeln: Modelldatei neben der EXE
        var file = GgufNextToExe().FirstOrDefault(f => !IsEyes(f));
        return file == null ? null : (file, 0L, new FileInfo(file).Length);
    }

    /// <summary>Die Augen (Bildmodell) liegen als eigene Datei neben der EXE: Crawler-Augen.gguf.</summary>
    static (string, long, long)? FindEyes()
    {
        var file = GgufNextToExe().Where(IsEyes).OrderByDescending(f => Path.GetFileName(f).StartsWith("Crawler-Augen", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
        return file == null ? null : (file, 0L, new FileInfo(file).Length);
    }

    static bool IsEyes(string f)
    {
        var n = Path.GetFileName(f);
        return n.Contains("augen", StringComparison.OrdinalIgnoreCase) || n.Contains("mmproj", StringComparison.OrdinalIgnoreCase);
    }

    static string[] GgufNextToExe()
    {
        var dir = Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "";
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.gguf") : Array.Empty<string>();
    }

    // ------------------------------------------------------------ Gedächtnis
    static string MemoryPath => Path.Combine(Settings.Dir, "memory.json");

    void LoadMemory()
    {
        try
        {
            if (!File.Exists(MemoryPath)) return;
            var mem = JsonSerializer.Deserialize<Memory>(File.ReadAllText(MemoryPath));
            if (mem != null) engine.Post(s => s.World.Memory = mem);
        }
        catch (Exception e) { Log.Write("memory-load", e); }
    }

    public void SaveMemory()
    {
        engine.Post(s =>
        {
            s.World.Memory.LastSeen = DateTime.Now;
            string json = JsonSerializer.Serialize(s.World.Memory, new JsonSerializerOptions { WriteIndented = true });
            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(Settings.Dir);
                    File.WriteAllText(MemoryPath, json);
                }
                catch (Exception e) { Log.Write("memory-save", e); }
            });
        });
    }

    public void ResetMemory()
    {
        engine.Post(s => s.World.Memory = new Memory());
        SaveMemory();
    }

    /// <summary>Laune der ersten V3 (Energie, Hunger, Neugier, Vertrauen) oder null.</summary>
    public (float, float, float, float)? Mood => engine.MoodBox as (float, float, float, float)?;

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
        BuildScreens();
        engine.RequestFull();
        seer.Trigger();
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
        menu.Items.Add(new ToolStripMenuItem("CRAWLER") { Enabled = false, Font = new Font("Consolas", 9, FontStyle.Bold) });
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
        var glitch = new ToolStripMenuItem("Glitch-Skin") { Checked = settings.GlitchSkin, CheckOnClick = true };
        glitch.CheckedChanged += (_, _) =>
        {
            settings.GlitchSkin = glitch.Checked;
            settings.Save();
        };
        menu.Items.Add(glitch);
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
        if (old != null) DisposeLater(old);
    }

    static void DisposeLater(ContextMenuStrip m)
    {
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
            form.HandleCreated += (_, _) => ownWindows.Add(form.Handle);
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
        SaveMemory();
        Thread.Sleep(150);
        housekeeping.Stop();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPrefChanged;
        tray.Visible = false;
        tray.Dispose();
        watcher.Dispose();
        seer.Dispose();
        thinker?.Dispose();
        engine.Dispose();
        foreach (var s in screens) s.Window.Dispose();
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
