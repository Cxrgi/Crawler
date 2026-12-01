using SkiaSharp;

namespace Crawler.Core;

/// <summary>Etwas auf dem Bildschirm, an dem sich ein Fuß festhalten kann.</summary>
public sealed class Anchor
{
    public const int Word = 0, Item = 1, Key = 2;

    public SKRect R;
    public readonly int Kind;
    public bool Fav;      // Lieblingswort
    public string Text;   // nur bei Lieblingswörtern gesetzt (für das Schild)

    public Anchor(SKRect r, int kind)
    {
        R = r;
        Kind = kind;
    }

    public Anchor Offset(float dx, float dy)
    {
        var n = R;
        n.Offset(dx, dy);
        return new Anchor(n, Kind) { Fav = Fav, Text = Text };
    }

    /// <summary>Prüft (nur lokal) ob ein Lieblingswort im Text vorkommt.</summary>
    public static void MarkFav(Anchor a, string text, ICollection<string> favs)
    {
        if (favs == null || favs.Count == 0 || string.IsNullOrEmpty(text)) return;
        foreach (var raw in System.Text.RegularExpressions.Regex.Split(text, @"[^\p{L}\p{N}]+"))
        {
            if (raw.Length == 0) continue;
            var lw = raw.ToLowerInvariant();
            foreach (var f in favs)
            {
                if (lw == f || (f.Length >= 4 && lw.StartsWith(f, StringComparison.Ordinal)))
                {
                    a.Fav = true;
                    a.Text = raw.Length > 12 ? raw.Substring(0, 12) : raw;
                    return;
                }
            }
        }
    }
}
