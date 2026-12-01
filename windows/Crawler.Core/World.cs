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
    public string WindowTitle = "";
    /// <summary>KI-Gedanken: nimmt eine Anfrage an (Spinne, Text für das Modell). null = keine KI.</summary>
    public Func<AiTicket, string, bool> AiRequest;
    /// <summary>Die Augen sind da und erlaubt: V3 darf ab und zu auf den Bildschirm schauen.</summary>
    public Func<bool> CanSee;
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

    /// <summary>
    /// Liegt (x,y) mit Abstand <paramref name="margin"/> zu allen *Außen*rändern auf den Monitoren?
    /// An einer Naht zwischen zwei Monitoren gilt kein Abstand – dort darf sie einfach rüber.
    /// </summary>
    public bool Inside(float x, float y, float margin)
    {
        return Covered(x, y) && Covered(x - margin, y) && Covered(x + margin, y)
               && Covered(x, y - margin) && Covered(x, y + margin);
    }

    bool Covered(float x, float y)
    {
        foreach (var a in Areas)
            if (x >= a.Left && x <= a.Right && y >= a.Top && y <= a.Bottom) return true;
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

    /// <summary>Schiebt (x,y) auf den nächsten begehbaren Punkt (Abstand nur zu Außenrändern).</summary>
    public void ClampInto(ref float x, ref float y, float margin)
    {
        if (Areas.Count == 0 || Inside(x, y, margin)) return;
        float bx = x, by = y, bd = float.MaxValue;
        bool found = false;
        foreach (var a in Areas)
        {
            // nur an Kanten einrücken, an denen kein anderer Monitor anschließt
            float l = a.Left + (Shared(a, 0) ? 0 : margin), r = a.Right - (Shared(a, 1) ? 0 : margin);
            float t = a.Top + (Shared(a, 2) ? 0 : margin), b = a.Bottom - (Shared(a, 3) ? 0 : margin);
            float cx = Spider.Clamp(x, l, r), cy = Spider.Clamp(y, t, b);
            if (!Inside(cx, cy, margin))
            {
                // Naht nur teilweise geteilt: dann doch ganz einrücken
                cx = Spider.Clamp(x, a.Left + margin, a.Right - margin);
                cy = Spider.Clamp(y, a.Top + margin, a.Bottom - margin);
            }
            float d = (cx - x) * (cx - x) + (cy - y) * (cy - y);
            if (d < bd)
            {
                bd = d;
                bx = cx;
                by = cy;
                found = true;
            }
        }
        if (found)
        {
            x = bx;
            y = by;
        }
    }

    /// <summary>Grenzt an Kante (0 links, 1 rechts, 2 oben, 3 unten) ein anderer Monitor an?</summary>
    bool Shared(SKRect a, int edge)
    {
        foreach (var o in Areas)
        {
            if (o == a) continue;
            bool overlapY = Math.Min(a.Bottom, o.Bottom) - Math.Max(a.Top, o.Top) > 0;
            bool overlapX = Math.Min(a.Right, o.Right) - Math.Max(a.Left, o.Left) > 0;
            switch (edge)
            {
                case 0 when overlapY && Math.Abs(o.Right - a.Left) <= 2: return true;
                case 1 when overlapY && Math.Abs(o.Left - a.Right) <= 2: return true;
                case 2 when overlapX && Math.Abs(o.Bottom - a.Top) <= 2: return true;
                case 3 when overlapX && Math.Abs(o.Top - a.Bottom) <= 2: return true;
            }
        }
        return false;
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
