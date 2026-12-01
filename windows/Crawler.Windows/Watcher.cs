using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using static Crawler.Windows.Native;

namespace Crawler.Windows;

/// <summary>
/// Beobachtet (auf dem UI-Thread) was am PC passiert und meldet es weiter – ohne Inhalte zu lesen:
/// Mausklicks/Mausrad (Low-Level-Maus-Hook), Mauszeiger, Tippen (aus der Leerlaufzeit abgeleitet,
/// kein Tastatur-Hook), Textcursor, Fensterwechsel und verschobene Fenster, Benachrichtigungen,
/// Vollbild pro Monitor und welches Programm vorne ist.
/// </summary>
internal sealed class Watcher : IDisposable
{
    public event Action<int, int> Click;
    public event Action Wheel;
    public event Action Typing;
    public event Action UserActivity;
    public event Action ForegroundChanged;
    public event Action Notification;
    public event Action<RECT, int, int> WindowMoved;
    public event Action<bool, int, int, float, float> Cursor;

    public SKRect? TypingArea { get; private set; }
    public string ForegroundProcess { get; private set; } = "";
    public string ForegroundTitle { get; private set; } = "";
    public IntPtr ForegroundWindow { get; private set; }
    /// <summary>Monitore (Index in der Monitorliste), auf denen gerade etwas im Vollbild läuft.</summary>
    public HashSet<int> FullscreenMonitors { get; private set; } = new();
    public string FullscreenInfo { get; private set; } = "";
    public float TypingRate { get; private set; }
    public float MinutesInApp => (float)(DateTime.Now - appSince).TotalMinutes;

    readonly LowLevelProc mouseProc;
    readonly WinEventProc winProc;
    readonly IntPtr mouseHook, fgHook, showHook;
    readonly System.Windows.Forms.Timer poll;
    readonly Func<List<ScreenInfo>> monitors;
    readonly HashSet<IntPtr> ownWindows;
    uint lastInput;
    long lastMouseEvent;
    long lastTyping;
    IntPtr lastFg;
    RECT lastFgRect;
    int ticks;
    POINT lastCursor;
    long lastCursorTime;
    int lastClickX, lastClickY;
    long lastClickTime;
    readonly Queue<long> typingTimes = new();
    DateTime appSince = DateTime.Now;

    public Watcher(Func<List<ScreenInfo>> monitors, HashSet<IntPtr> ownWindows)
    {
        this.monitors = monitors;
        this.ownWindows = ownWindows;
        mouseProc = MouseHook;
        winProc = WinEvent;
        mouseHook = SetWindowsHookEx(WH_MOUSE_LL, mouseProc, GetModuleHandle(null), 0);
        fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, winProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        showHook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, winProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        poll = new System.Windows.Forms.Timer { Interval = 33 };
        poll.Tick += (_, _) => Poll();
        poll.Start();
        CheckForeground();
    }

    IntPtr MouseHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            lastMouseEvent = Environment.TickCount64;
            int msg = (int)wParam;
            if (msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                lastClickX = info.pt.X;
                lastClickY = info.pt.Y;
                lastClickTime = Environment.TickCount64;
                Click?.Invoke(info.pt.X, info.pt.Y);
            }
            else if (msg is WM_MOUSEWHEEL or WM_MOUSEHWHEEL) Wheel?.Invoke();
        }
        return CallNextHookEx(mouseHook, code, wParam, lParam);
    }

    void WinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (ev == EVENT_SYSTEM_FOREGROUND)
        {
            CheckForeground();
            ForegroundChanged?.Invoke();
            return;
        }
        if (ev == EVENT_OBJECT_SHOW && idObject == 0 && idChild == 0 && hwnd != IntPtr.Zero)
        {
            if (ClassOf(hwnd) != "Windows.UI.Core.CoreWindow") return;
            string title = TitleOf(hwnd).ToLowerInvariant();
            if (title.Contains("benachrichtigung") || title.Contains("notification")) Notification?.Invoke();
        }
    }

    void Poll()
    {
        long now = Environment.TickCount64;
        // Mauszeiger
        var ci = new CURSORINFO { cbSize = (uint)Marshal.SizeOf<CURSORINFO>() };
        if (GetCursorInfo(ref ci))
        {
            bool shown = (ci.flags & CURSOR_SHOWING) != 0;
            float dt = Math.Max(0.016f, (now - lastCursorTime) / 1000f);
            float vx = (ci.pt.X - lastCursor.X) / dt, vy = (ci.pt.Y - lastCursor.Y) / dt;
            lastCursor = ci.pt;
            lastCursorTime = now;
            Cursor?.Invoke(shown, ci.pt.X, ci.pt.Y, vx, vy);
        }
        // Eingaben
        var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (GetLastInputInfo(ref li) && li.dwTime != lastInput)
        {
            lastInput = li.dwTime;
            UserActivity?.Invoke();
            if (now - lastMouseEvent > 250)
            {
                // Eingabe ohne Mausereignis = Tastatur
                lastTyping = now;
                typingTimes.Enqueue(now);
                UpdateTypingArea();
                Typing?.Invoke();
            }
        }
        while (typingTimes.Count > 0 && now - typingTimes.Peek() > 60000) typingTimes.Dequeue();
        TypingRate = typingTimes.Count;
        if (TypingArea != null && now - lastTyping > 4000) TypingArea = null;

        // verschobenes Vordergrundfenster → mitfahren
        var fg = ForegroundWindow;
        if (fg != IntPtr.Zero && GetWindowRect(fg, out var r))
        {
            if (fg == lastFg && r.Width == lastFgRect.Width && r.Height == lastFgRect.Height
                && (r.Left != lastFgRect.Left || r.Top != lastFgRect.Top) && !IsIconic(fg))
                WindowMoved?.Invoke(lastFgRect, r.Left - lastFgRect.Left, r.Top - lastFgRect.Top);
            lastFgRect = r;
        }
        if (++ticks % 15 == 0) CheckForeground();
    }

    void UpdateTypingArea()
    {
        float d = PrimaryDensity();
        var fg = GetForegroundWindow();
        uint tid = GetWindowThreadProcessId(fg, out _);
        var gi = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
        if (GetGUIThreadInfo(tid, ref gi) && gi.hwndCaret != IntPtr.Zero && gi.rcCaret.Height > 0)
        {
            var p = new POINT { X = gi.rcCaret.Left, Y = gi.rcCaret.Top };
            ClientToScreen(gi.hwndCaret, ref p);
            TypingArea = new SKRect(p.X - 320 * d, p.Y - 50 * d, p.X + 60 * d, p.Y + gi.rcCaret.Height + 50 * d);
            return;
        }
        // kein Textcursor gemeldet (z.B. Browser): dort, wo zuletzt geklickt wurde
        if (Environment.TickCount64 - lastClickTime < 10 * 60 * 1000)
            TypingArea = new SKRect(lastClickX - 260 * d, lastClickY - 50 * d, lastClickX + 260 * d, lastClickY + 50 * d);
    }

    void CheckForeground()
    {
        var fg = GetForegroundWindow();
        var root = fg == IntPtr.Zero ? IntPtr.Zero : GetAncestor(fg, GA_ROOT);
        if (root != ForegroundWindow)
        {
            ForegroundWindow = root;
            if (root != IntPtr.Zero) GetWindowRect(root, out lastFgRect);
            lastFg = root;
            string proc = "";
            try
            {
                GetWindowThreadProcessId(root, out uint pid);
                using var p = Process.GetProcessById((int)pid);
                proc = p.ProcessName.ToLowerInvariant();
            }
            catch { }
            if (proc != ForegroundProcess) appSince = DateTime.Now;
            ForegroundProcess = proc;
        }
        ForegroundTitle = root == IntPtr.Zero ? "" : TitleOf(root);
        UpdateFullscreen();
    }

    /// <summary>
    /// Vollbild = ein Fenster ohne Rahmen und Titelleiste füllt einen Monitor exakt aus (Spiel,
    /// Vollbild-Video, Präsentation). Maximierte normale Fenster zählen nicht.
    /// </summary>
    void UpdateFullscreen()
    {
        var set = new HashSet<int>();
        var info = new List<string>();
        var mons = monitors();
        for (int i = 0; i < mons.Count; i++)
        {
            var m = mons[i].Bounds;
            var center = new POINT { X = (m.Left + m.Right) / 2, Y = (m.Top + m.Bottom) / 2 };
            var hwnd = GetAncestor(WindowFromPoint(center), GA_ROOT);
            if (hwnd == IntPtr.Zero || ownWindows.Contains(hwnd)) continue;
            string cls = ClassOf(hwnd);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") continue;
            if (!GetWindowRect(hwnd, out var r)) continue;
            bool exact = r.Left == m.Left && r.Top == m.Top && r.Right == m.Right && r.Bottom == m.Bottom;
            long style = (long)GetWindowLongPtr(hwnd, GWL_STYLE);
            bool framed = (style & WS_CAPTION) == WS_CAPTION || (style & WS_THICKFRAME) != 0;
            if (exact && !framed)
            {
                set.Add(i);
                info.Add($"Monitor {i + 1}");
            }
        }
        FullscreenMonitors = set;
        FullscreenInfo = info.Count == 0 ? "" : "Vollbild auf " + string.Join(", ", info);
    }

    public void Dispose()
    {
        poll.Stop();
        if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
        if (fgHook != IntPtr.Zero) UnhookWinEvent(fgHook);
        if (showHook != IntPtr.Zero) UnhookWinEvent(showHook);
    }
}
