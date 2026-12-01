using static Crawler.Windows.Native;

namespace Crawler.Windows;

/// <summary>
/// Für "Crawler V2 Shade": misst grob die Helligkeit des Hauptbildschirms. Das Bild wird direkt
/// beim Kopieren auf ein kleines Raster verkleinert (ein Wert pro ~16 px) und nie gespeichert.
/// Ohne CAPTUREBLT sind durchsichtige Overlay-Fenster (also die Spinnen selbst) nicht enthalten.
/// </summary>
internal static unsafe class ShadeSampler
{
    public static (float[] grid, int cols, int rows, float cell)? Sample(float density)
    {
        var mon = PrimaryMonitor().rcMonitor;
        float cell = Math.Max(8, 12 * density);
        int cols = Math.Max(1, (int)(mon.Width / cell)), rows = Math.Max(1, (int)(mon.Height / cell));
        var screen = GetDC(IntPtr.Zero);
        var mem = CreateCompatibleDC(screen);
        var dib = CreateDib(mem, cols, rows, out var bits);
        var old = SelectObject(mem, dib);
        try
        {
            SetStretchBltMode(mem, HALFTONE);
            if (!StretchBlt(mem, 0, 0, cols, rows, screen, mon.Left, mon.Top, mon.Width, mon.Height, SRCCOPY)) return null;
            GdiFlush();
            var grid = new float[cols * rows];
            byte* p = (byte*)bits;
            for (int i = 0; i < grid.Length; i++)
            {
                byte b = p[i * 4], g = p[i * 4 + 1], r = p[i * 4 + 2];
                grid[i] = (0.2126f * r + 0.7152f * g + 0.0722f * b) / 255f;
            }
            return (grid, cols, rows, mon.Width / (float)cols);
        }
        finally
        {
            SelectObject(mem, old);
            DeleteObject(dib);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
