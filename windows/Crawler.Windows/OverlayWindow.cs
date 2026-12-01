using SkiaSharp;
using static Crawler.Windows.Native;

namespace Crawler.Windows;

/// <summary>
/// Durchsichtiges, klick-durchlässiges Fenster über dem ganzen Hauptbildschirm. Gezeichnet wird
/// mit Skia in ein DIB, das per UpdateLayeredWindowIndirect (nur das veränderte Rechteck) auf den
/// Bildschirm kommt.
/// </summary>
internal sealed unsafe class OverlayWindow : NativeWindow, IDisposable
{
    IntPtr memDc, dib, oldBmp;
    IntPtr bits;
    public SKSurface Surface { get; private set; }
    public int X0 { get; private set; }
    public int Y0 { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    readonly object gate = new();

    public OverlayWindow(int x, int y, int w, int h)
    {
        var cp = new CreateParams
        {
            Caption = "Crawler",
            X = x,
            Y = y,
            Width = w,
            Height = h,
            Style = WS_POPUP,
            ExStyle = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE,
        };
        CreateHandle(cp);
        Resize(x, y, w, h);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST)
        {
            m.Result = new IntPtr(HTTRANSPARENT);
            return;
        }
        base.WndProc(ref m);
    }

    /// <summary>Neue Größe/Lage (z.B. nach Änderung der Bildschirmauflösung).</summary>
    public void Resize(int x, int y, int w, int h)
    {
        lock (gate)
        {
            FreeSurface();
            X0 = x;
            Y0 = y;
            Width = Math.Max(1, w);
            Height = Math.Max(1, h);
            var screen = GetDC(IntPtr.Zero);
            memDc = CreateCompatibleDC(screen);
            ReleaseDC(IntPtr.Zero, screen);
            dib = CreateDib(memDc, Width, Height, out bits);
            oldBmp = SelectObject(memDc, dib);
            Surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul), bits, Width * 4);
            Surface.Canvas.Clear(SKColors.Transparent);
            Present(new SKRect(0, 0, Width, Height));
        }
    }

    /// <summary>Bringt das Rechteck <paramref name="dirty"/> auf den Bildschirm.</summary>
    public void Present(SKRect dirty)
    {
        lock (gate)
        {
            if (Surface == null || Handle == IntPtr.Zero) return;
            Surface.Flush();
            var dst = new POINT { X = X0, Y = Y0 };
            var size = new SIZE { Cx = Width, Cy = Height };
            var src = new POINT();
            var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
            var rc = new RECT
            {
                Left = Math.Max(0, (int)dirty.Left),
                Top = Math.Max(0, (int)dirty.Top),
                Right = Math.Min(Width, (int)Math.Ceiling(dirty.Right)),
                Bottom = Math.Min(Height, (int)Math.Ceiling(dirty.Bottom)),
            };
            if (rc.Right <= rc.Left || rc.Bottom <= rc.Top) return;
            var info = new UPDATELAYEREDWINDOWINFO
            {
                cbSize = (uint)sizeof(UPDATELAYEREDWINDOWINFO),
                pptDst = &dst,
                psize = &size,
                hdcSrc = memDc,
                pptSrc = &src,
                pblend = &blend,
                dwFlags = ULW_ALPHA,
                prcDirty = &rc,
            };
            UpdateLayeredWindowIndirect(Handle, ref info);
        }
    }

    public void Show() => ShowWindow(Handle, SW_SHOWNOACTIVATE);
    public void Hide() => ShowWindow(Handle, SW_HIDE);

    public void KeepOnTop() =>
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);

    public object Gate => gate;

    void FreeSurface()
    {
        Surface?.Dispose();
        Surface = null;
        if (memDc != IntPtr.Zero)
        {
            SelectObject(memDc, oldBmp);
            DeleteObject(dib);
            DeleteDC(memDc);
            memDc = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        lock (gate) FreeSurface();
        DestroyHandle();
    }
}
