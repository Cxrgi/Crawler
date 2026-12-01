using System.Runtime.InteropServices;
using static Crawler.Windows.Native;

namespace Crawler.Windows;

/// <summary>
/// Bildschirmfoto eines Monitors in voller Auflösung (BitBlt). Ohne CAPTUREBLT sind
/// durchsichtige Overlay-Fenster – also die Spinnen selbst – nicht mit drauf. Das Bild bleibt nur
/// im Speicher und wird beim nächsten Foto überschrieben.
/// </summary>
internal sealed class Capture : IDisposable
{
    IntPtr mem, dib, old, bits;
    public byte[] Buffer = Array.Empty<byte>();
    public int Width, Height;
    public int Stride => Width * 4;

    public bool Grab(RECT r)
    {
        int w = r.Width, h = r.Height;
        if (w <= 0 || h <= 0) return false;
        if (w != Width || h != Height || mem == IntPtr.Zero)
        {
            Free();
            var screen0 = GetDC(IntPtr.Zero);
            mem = CreateCompatibleDC(screen0);
            ReleaseDC(IntPtr.Zero, screen0);
            dib = CreateDib(mem, w, h, out bits);
            old = SelectObject(mem, dib);
            Width = w;
            Height = h;
            Buffer = new byte[w * h * 4];
        }
        var screen = GetDC(IntPtr.Zero);
        bool ok = BitBlt(mem, 0, 0, w, h, screen, r.Left, r.Top, SRCCOPY);
        ReleaseDC(IntPtr.Zero, screen);
        if (!ok) return false;
        GdiFlush();
        Marshal.Copy(bits, Buffer, 0, Buffer.Length);
        return true;
    }

    void Free()
    {
        if (mem == IntPtr.Zero) return;
        SelectObject(mem, old);
        DeleteObject(dib);
        DeleteDC(mem);
        mem = IntPtr.Zero;
    }

    public void Dispose() => Free();
}
