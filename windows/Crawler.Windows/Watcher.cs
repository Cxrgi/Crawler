using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using static Crawler.Windows.Native;

namespace Crawler.Windows;

/// <summary>
/// Beobachtet (auf dem UI-Thread) was am PC passiert und meldet es weiter – ohne Inhalte zu lesen:
/// Mausklicks und Mausrad (Low-Level-Maus-Hook), Tippen (aus der Leerlaufzeit abgeleitet, kein
/// Tastatur-Hook), Textcursor-Position, Fensterwechsel, Windows-Benachrichtigungen, Vollbild und
/// welches Programm vorne ist.
/// </summary>
internal sealed class Watcher : IDisposable
{
    public event Action<int, int> Click;        // Bildschirmkoordinaten
    public event Action Wheel;
    public event Action Typing;
    public event Action UserActivity;
    public event Action ForegroundChanged;
    public event Action Notification;

    /// <summary>Bereich um den Textcursor, solange getippt wird (sonst null).</summary>
    public SKRect? TypingArea { get; private set; }
    public bool Fullscreen { get; private set; }
    public string ForegroundProcess { get; private set; } = "";

    readonly LowLevelProc mouseProc;
    readonly WinEventProc winProc;
    readonly IntPtr mouseHook, fgHook, showHook;
    readonly System.Windows.Forms.Timer poll;
    readonly Func<SKRect?> focusFallback;
    uint lastInput;
    long lastMouseEvent, lastTyping;
    IntPtr lastFg;
    int ticks;

    public Watcher(Func<SKRect?> focusFallback)
    {
        this.focusFallback = focusFallback;
        mouseProc = MouseHook;
        winProc = WinEvent;
        mouseHook = SetWindowsHookEx(WH_MOUSE_LL, mouseProc, GetModuleHandle(null), 0);
        fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, winProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        showHook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, winProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        poll = new System.Windows.Forms.Timer { Interval = 60 };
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
                Click?.Invoke(info.pt.X, info.pt.Y);
            }
            else if (msg is WM_MOUSEWHEEL or WM_MOUSEHWHEEL)
            {
                Wheel?.Invoke();
            }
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
            // Windows-Benachrichtigungen ("Toasts") erscheinen als eigenes Fenster
            string cls = ClassOf(hwnd);
            if (cls != "Windows.UI.Core.CoreWindow") return;
            string title = TitleOf(hwnd).ToLowerInvariant();
            if (title.Contains("benachrichtigung") || title.Contains("notification"))
                Notification?.Invoke();
        }
    }

    void Poll()
    {
        var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (GetLastInputInfo(ref li) && li.dwTime != lastInput)
        {
            lastInput = li.dwTime;
            UserActivity?.Invoke();
            // Eingabe ohne Mausereignis = Tastatur
            if (Environment.TickCount64 - lastMouseEvent > 250)
            {
                lastTyping = Environment.TickCount64;
                UpdateTypingArea();
                Typing?.Invoke();
            }
        }
        if (TypingArea != null && Environment.TickCount64 - lastTyping > 4000) TypingArea = null;
        if (++ticks % 8 == 0) CheckForeground();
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
            float h = gi.rcCaret.Height;
            TypingArea = new SKRect(p.X - 320 * d, p.Y - 50 * d, p.X + 60 * d, p.Y + h + 50 * d);
            return;
        }
        if (focusFallback() is SKRect f)
        {
            float cx = f.MidX, cy = f.MidY;
            float hw = Math.Min(f.Width / 2, 320 * d), hh = Math.Min(f.Height / 2, 120 * d);
            TypingArea = new SKRect(cx - hw, cy - hh, cx + hw, cy + hh);
        }
    }

    void CheckForeground()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return;
        var root = GetAncestor(fg, GA_ROOT);
        if (root != lastFg)
        {
            lastFg = root;
            try
            {
                GetWindowThreadProcessId(root, out uint pid);
                using var p = Process.GetProcessById((int)pid);
                ForegroundProcess = p.ProcessName.ToLowerInvariant();
            }
            catch { ForegroundProcess = ""; }
        }
        Fullscreen = IsFullscreen(root);
    }

    static bool IsFullscreen(IntPtr hwnd)
    {
        // Windows selbst weiß es oft: Spiel, Präsentation, Vollbild-App
        if (SHQueryUserNotificationState(out int st) == 0 && (st == 2 || st == 3 || st == 4)) return true;
        string cls = ClassOf(hwnd);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (!GetWindowRect(hwnd, out var r)) return false;
        var mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(mon, ref mi)) return false;
        var m = mi.rcMonitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    public void Dispose()
    {
        poll.Stop();
        if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
        if (fgHook != IntPtr.Zero) UnhookWinEvent(fgHook);
        if (showHook != IntPtr.Zero) UnhookWinEvent(showHook);
    }
}
