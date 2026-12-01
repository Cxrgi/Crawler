using SkiaSharp;

namespace Crawler.Core;

/// <summary>Ein Wort, das die Texterkennung gelesen hat (Bildschirm → Weltkoordinaten).</summary>
public readonly record struct SeenWord(SKRect R, string Text);

/// <summary>Alles, was die Spinnen über den Bildschirm wissen und miteinander teilen.</summary>
public sealed class World
{
    public readonly float Density;
    public float Scale = 1f, Speed = 1f;
    public bool ShowLabel = true, Hud = true, GlitchSkin, Thoughts;
    /// <summary>Größe des Rechtecks, das alle Monitore umschließt.</summary>
    public int Width, Height;
    /// <summary>Begehbare Flächen (ein Rechteck pro Monitor, ohne versteckte Monitore).</summary>
    public List<SKRect> Areas = new();

    public List<Anchor> Anchors = new();
    /// <summary>Bereich, in dem gerade getippt wird (um den Textcursor).</summary>
    public SKRect? Ime;
    /// <summary>Wo Benachrichtigungen erscheinen.</summary>
    public SKRect? Status;
    public bool SystemDark;

    // Mauszeiger (Weltkoordinaten)
    public bool CursorKnown;
    public float CursorX, CursorY, CursorSpeed;
    public float CursorVx, CursorVy;
    // Bewegung auf dem Bildschirm (z.B. Video), Stärke 0..1
    public SKRect? Motion;
    public float MotionStrength;
    public long MotionSince;
    // Gelesene Wörter in der Nähe der Spinnen
    public List<SeenWord> Words = new();
    public long WordsVersion;
    // Infos für Gedankenblasen
    public string ForegroundApp = "";
    public float AppMinutes;
    public float TypingRate; // Tippereignisse pro Minute (grob)

    public readonly List<Spider> Spiders = new();
    public readonly List<Silk> Silks = new();
    public readonly Random Rnd = new();
    public Memory Memory = new();
    public readonly Thoughts ThoughtGen;

    public Func<long> Clock = () => Environment.TickCount64;
    public long LastUserActivity;

    float[] _lum;
    int _lumCols, _lumRows;
    float _lumCell;
    long _lumTime;
    public float OffX, OffY; // Lage der Welt auf dem Bildschirm (linke obere Ecke aller Monitore)

    public World(float density)
    {
        Density = density;
        LastUserActivity = Clock();
        ThoughtGen = new Thoughts(this);
    }

    public long Now => Clock();

    public float IdleSeconds() => (Clock() - LastUserActivity) / 1000f;

    public float SleepThreshold()
    {
        int h = DateTime.Now.Hour;
        return (h >= 22 || h < 6) ? 20f : 60f;
    }

    // ------------------------------------------------------------ Flächen
    /// <summary>Ein einzelner Bildschirm der Größe w×h (Tests, Vorschau).</summary>
    public void SetSingleArea(int w, int h)
    {
        Width = w;
        Height = h;
        Areas = new List<SKRect> { new(0, 0, w, h) };
    }

    public bool Inside(float x, float y, float margin)
    {
        foreach (var a in Areas)
            if (x >= a.Left + margin && x <= a.Right - margin && y >= a.Top + margin && y <= a.Bottom - margin)
                return true;
        return false;
    }

    /// <summary>Fläche, in der (x,y) liegt, sonst die nächste.</summary>
    public SKRect AreaAt(float x, float y)
    {
        if (Areas.Count == 0) return new SKRect(0, 0, Math.Max(1, Width), Math.Max(1, Height));
        SKRect best = Areas[0];
        float bd = float.MaxValue;
        foreach (var a in Areas)
        {
            float cx = Math.Clamp(x, a.Left, a.Right), cy = Math.Clamp(y, a.Top, a.Bottom);
            float d = (cx - x) * (cx - x) + (cy - y) * (cy - y);
            if (d < bd)
            {
                bd = d;
                best = a;
            }
        }
        return best;
    }

    /// <summary>Schiebt (x,y) auf den nächsten begehbaren Punkt (mit Abstand zum Rand).</summary>
    public void ClampInto(ref float x, ref float y, float margin)
    {
        if (Inside(x, y, margin)) return;
        var a = AreaAt(x, y);
        x = Spider.Clamp(x, a.Left + margin, a.Right - margin);
        y = Spider.Clamp(y, a.Top + margin, a.Bottom - margin);
    }

    // ------------------------------------------------------------ Helligkeit (Shade)
    public void SetLuminance(float[] grid, int cols, int rows, float cell)
    {
        _lum = grid;
        _lumCols = cols;
        _lumRows = rows;
        _lumCell = cell;
        _lumTime = Clock();
    }

    /// <summary>Median-Helligkeit (0..1) im Ring um (x,y). -1 = unbekannt. Raster in Weltkoordinaten.</summary>
    public float LumAround(float x, float y, float radius)
    {
        var g = _lum;
        if (g == null || Clock() - _lumTime > 6000) return -1;
        int c0 = Math.Max(0, (int)((x - radius) / _lumCell)), c1 = Math.Min(_lumCols - 1, (int)((x + radius) / _lumCell));
        int r0 = Math.Max(0, (int)((y - radius) / _lumCell)), r1 = Math.Min(_lumRows - 1, (int)((y + radius) / _lumCell));
        if (c1 < c0 || r1 < r0) return -1;
        var vals = new float[(c1 - c0 + 1) * (r1 - r0 + 1)];
        int n = 0;
        float inner = radius * 0.4f;
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                float v = g[r * _lumCols + c];
                if (v < 0) continue;
                float cx = (c + 0.5f) * _lumCell, cy = (r + 0.5f) * _lumCell;
                float d = MathF.Sqrt((cx - x) * (cx - x) + (cy - y) * (cy - y));
                if (d < inner || d > radius) continue;
                vals[n++] = v;
            }
        if (n == 0) return -1;
        Array.Sort(vals, 0, n);
        return vals[n / 2];
    }

    // ------------------------------------------------------------ Fäden (nur V2)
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
