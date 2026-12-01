using System.Text.RegularExpressions;
using static Crawler.Windows.Native;

namespace Crawler.Windows;

/// <summary>
/// Bildschirmfoto für die Augen der V3: der Monitor, auf dem die Spinne sitzt, verkleinert auf
/// ein Quadrat (RGB). Das Bild bleibt im Arbeitsspeicher, wird nur von der eingebauten KI
/// angeschaut und danach verworfen – nichts wird gespeichert oder verschickt.
/// </summary>
internal static class Look
{
    /// <summary>Bei solchen Fenstern schaut sie lieber weg.</summary>
    static readonly Regex Private = new(
        @"(passw|kennwort|\bpin\b|inprivate|inkognito|incognito|privat|bank|banking|paypal|login|log in|anmelden|sign in|"
        + @"1password|bitwarden|keepass|lastpass|authenticator|tresor|vault)",
        RegexOptions.IgnoreCase);

    public static bool Allowed(string windowTitle) => string.IsNullOrEmpty(windowTitle) || !Private.IsMatch(windowTitle);

    /// <summary>Foto des Monitors, auf dem der Punkt (Bildschirmpixel) liegt.</summary>
    public static byte[] Snap(int x, int y, int size)
    {
        var mons = Monitors();
        if (mons.Count == 0) return null;
        var mon = mons.FirstOrDefault(m => x >= m.Bounds.Left && x < m.Bounds.Right && y >= m.Bounds.Top && y < m.Bounds.Bottom) ?? mons[0];
        using var cap = new Capture();
        if (!cap.Grab(mon.Bounds)) return null;
        return Resize(cap.Buffer, cap.Width, cap.Height, size);
    }

    /// <summary>BGRA (w×h) → RGB (size×size), Flächenmittel – so wie Gemma Bilder quadratisch staucht.</summary>
    public static byte[] Resize(byte[] bgra, int w, int h, int size)
    {
        var rgb = new byte[size * size * 3];
        Parallel.For(0, size, oy =>
        {
            int y0 = (int)((long)oy * h / size), y1 = Math.Max(y0 + 1, (int)((long)(oy + 1) * h / size));
            for (int ox = 0; ox < size; ox++)
            {
                int x0 = (int)((long)ox * w / size), x1 = Math.Max(x0 + 1, (int)((long)(ox + 1) * w / size));
                int r = 0, g = 0, b = 0, n = 0;
                for (int y = y0; y < y1; y++)
                {
                    int i = (y * w + x0) * 4;
                    for (int x = x0; x < x1; x++, i += 4)
                    {
                        b += bgra[i];
                        g += bgra[i + 1];
                        r += bgra[i + 2];
                        n++;
                    }
                }
                int o = (oy * size + ox) * 3;
                rgb[o] = (byte)(r / n);
                rgb[o + 1] = (byte)(g / n);
                rgb[o + 2] = (byte)(b / n);
            }
        });
        return rgb;
    }
}
