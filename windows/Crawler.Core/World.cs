using SkiaSharp;

namespace Crawler.Core;

/// <summary>Alles, was die Spinnen über den Bildschirm wissen und miteinander teilen.</summary>
public sealed class World
{
    public readonly float Density;
    public float Scale = 0.8f, Speed = 1f;
    public bool ShowLabel = true, Hud = true;
    public int Width, Height;

    public List<Anchor> Anchors = new();
    /// <summary>Bereich, in dem gerade getippt wird (Android: Tastatur, PC: um den Textcursor).</summary>
    public SKRect? Ime;
    /// <summary>Wo Benachrichtigungen erscheinen (Android: Statusleiste, PC: Toast-Ecke).</summary>
    public SKRect? Status;
    public bool SystemDark;

    public readonly List<Spider> Spiders = new();
    public readonly List<Silk> Silks = new();
    public readonly Random Rnd = new();

    public Func<long> Clock = () => Environment.TickCount64;
    public long LastUserActivity;

    float[] _lum;
    int _lumCols, _lumRows;
    float _lumCell;
    long _lumTime;
    public float OffX, OffY; // Lage des Overlays auf dem Bildschirm

    public World(float density)
    {
        Density = density;
        LastUserActivity = Clock();
    }

    public long Now => Clock();

    public float IdleSeconds() => (Clock() - LastUserActivity) / 1000f;

    /// <summary>Nachts schläft sie schneller ein.</summary>
    public float SleepThreshold()
    {
        int h = DateTime.Now.Hour;
        return (h >= 22 || h < 6) ? 20f : 60f;
    }

    public void SetLuminance(float[] grid, int cols, int rows, float cell)
    {
        _lum = grid;
        _lumCols = cols;
        _lumRows = rows;
        _lumCell = cell;
        _lumTime = Clock();
    }

    /// <summary>Median-Helligkeit (0..1) im Ring um (x,y). -1 = unbekannt.</summary>
    public float LumAround(float x, float y, float radius)
    {
        var g = _lum;
        if (g == null || Clock() - _lumTime > 6000) return -1;
        float sx = x + OffX, sy = y + OffY;
        int c0 = Math.Max(0, (int)((sx - radius) / _lumCell)), c1 = Math.Min(_lumCols - 1, (int)((sx + radius) / _lumCell));
        int r0 = Math.Max(0, (int)((sy - radius) / _lumCell)), r1 = Math.Min(_lumRows - 1, (int)((sy + radius) / _lumCell));
        if (c1 < c0 || r1 < r0) return -1;
        var vals = new float[(c1 - c0 + 1) * (r1 - r0 + 1)];
        int n = 0;
        float inner = radius * 0.4f;
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                float cx = (c + 0.5f) * _lumCell, cy = (r + 0.5f) * _lumCell;
                float d = MathF.Sqrt((cx - sx) * (cx - sx) + (cy - sy) * (cy - sy));
                if (d < inner || d > radius) continue;
                vals[n++] = g[r * _lumCols + c];
            }
        if (n == 0) return -1;
        Array.Sort(vals, 0, n);
        return vals[n / 2];
    }

    // ------------------------------------------------------------ Fäden
    public sealed class Silk
    {
        public float Ax, Ay, Bx, By, Age, Life, Delay, Grow, Fade = 4f;

        public float Progress()
        {
            if (Grow <= 0) return Age >= Delay ? 1 : 0;
            return Math.Clamp((Age - Delay) / Grow, 0f, 1f);
        }

        public float Alpha() => Math.Clamp((Life - Age) / Fade, 0f, 1f);
    }

    public void AddSilk(float ax, float ay, float bx, float by, float delay, float grow, float life)
    {
        if (MathF.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)) < 6 * Density) return;
        Silks.Add(new Silk { Ax = ax, Ay = ay, Bx = bx, By = by, Delay = delay, Grow = grow, Life = life });
        while (Silks.Count > 80) Silks.RemoveAt(0);
    }

    public void UpdateSilk(float dt)
    {
        for (int i = Silks.Count - 1; i >= 0; i--)
        {
            Silks[i].Age += dt;
            if (Silks[i].Age > Silks[i].Life) Silks.RemoveAt(i);
        }
    }

    public bool SilkGrowing() => Silks.Any(s => s.Progress() < 1);

    /// <summary>Inhalt hat sich verschoben: Fäden hängen jetzt falsch, schnell ausblenden.</summary>
    public void FadeSilk()
    {
        foreach (var s in Silks)
            if (s.Life - s.Age > 1.2f)
            {
                s.Life = s.Age + 1.2f;
                s.Fade = 1.2f;
            }
    }
}
