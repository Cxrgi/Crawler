using SkiaSharp;

namespace Crawler.Core;

/// <summary>Monospace-Schrift fürs Schild, mit Ersatzschrift für Zeichen wie ♥ und ↓.</summary>
public static class Fonts
{
    public static readonly SKTypeface MonoBold = Pick();
    public static readonly SKTypeface Sans = PickSans();

    static SKTypeface PickSans()
    {
        foreach (var name in new[] { "Segoe UI", "DejaVu Sans", "Liberation Sans", "Arial" })
        {
            var tf = SKTypeface.FromFamilyName(name, SKFontStyle.Normal);
            if (tf != null && string.Equals(tf.FamilyName, name, StringComparison.OrdinalIgnoreCase)) return tf;
        }
        return SKTypeface.Default;
    }

    static SKTypeface Pick()
    {
        foreach (var name in new[] { "Consolas", "Cascadia Mono", "DejaVu Sans Mono", "Liberation Mono", "Courier New" })
        {
            var tf = SKTypeface.FromFamilyName(name, SKFontStyle.Bold);
            if (tf != null && string.Equals(tf.FamilyName, name, StringComparison.OrdinalIgnoreCase)) return tf;
        }
        return SKTypeface.FromFamilyName("monospace", SKFontStyle.Bold) ?? SKTypeface.Default;
    }

    static readonly Dictionary<int, SKTypeface> fallback = new();

    static SKTypeface For(SKTypeface main, int cp)
    {
        if (main.ContainsGlyph(cp)) return main;
        lock (fallback)
        {
            if (!fallback.TryGetValue(cp, out var tf))
            {
                tf = SKFontManager.Default.MatchCharacter(cp) ?? main;
                fallback[cp] = tf;
            }
            return tf;
        }
    }

    public static float Measure(string s, SKFont font)
    {
        float wsum = 0;
        foreach (var (run, tf) in Runs(s, font.Typeface))
        {
            using var f = new SKFont(tf, font.Size);
            wsum += f.MeasureText(run);
        }
        return wsum;
    }

    public static void Draw(SKCanvas c, string s, float x, float y, SKFont font, SKPaint paint)
    {
        foreach (var (run, tf) in Runs(s, font.Typeface))
        {
            using var f = new SKFont(tf, font.Size);
            c.DrawText(run, x, y, f, paint);
            x += f.MeasureText(run);
        }
    }

    static IEnumerable<(string, SKTypeface)> Runs(string s, SKTypeface main)
    {
        int i = 0;
        while (i < s.Length)
        {
            int cp = char.ConvertToUtf32(s, i);
            var tf = For(main, cp);
            int start = i;
            i += char.IsSurrogatePair(s, i) ? 2 : 1;
            while (i < s.Length)
            {
                int cp2 = char.ConvertToUtf32(s, i);
                if (For(main, cp2) != tf) break;
                i += char.IsSurrogatePair(s, i) ? 2 : 1;
            }
            yield return (s.Substring(start, i - start), tf);
        }
    }
}
