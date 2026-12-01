using SkiaSharp;

namespace Crawler.Core;

/// <summary>
/// Hält alle aktiven Spinnen und zeichnet sie – auf einem oder mehreren Monitoren. Weltkoordinaten
/// beginnen in der linken oberen Ecke des Rechtecks, das alle Monitore umschließt.
/// </summary>
public sealed class Scene
{
    public readonly World World;
    readonly SKPaint silkPaint;
    readonly SKPaint silkDot;
    readonly Dictionary<int, SKRect> lastDrawn = new();
    public int V3Count = 1;

    public Scene(float density)
    {
        World = new World(density);
        silkPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, 0.9f * density) };
        silkDot = new SKPaint { IsAntialias = true, Color = new SKColor(0xFF9C9C9C) };
    }

    /// <summary>Ein einzelner Bildschirm (Tests).</summary>
    public void SetSize(int w, int h) => SetAreas(new List<SKRect> { new(0, 0, w, h) }, w, h);

    /// <summary>Begehbare Flächen in Weltkoordinaten (versteckte Monitore weglassen).</summary>
    public void SetAreas(List<SKRect> areas, int width, int height)
    {
        bool first = World.Width <= 0 || World.Areas.Count == 0;
        World.Width = width;
        World.Height = height;
        World.Areas = areas;
        if (areas.Count == 0) return;
        float m = 40 * World.Density;
        foreach (var s in World.Spiders)
        {
            if (first) PlaceSpider(s);
            else if (!World.Inside(s.X, s.Y, m))
            {
                float x = s.X, y = s.Y;
                World.ClampInto(ref x, ref y, m * 2);
                s.Place(x, y, s.Heading);
            }
        }
    }

    public void SetActive(IList<int> ids, int v3Count = 1)
    {
        V3Count = Math.Clamp(v3Count, 1, 3);
        World.Spiders.RemoveAll(s => !ids.Contains(s.Kind.Id) || (s.Kind.Smart && s.Instance >= V3Count));
        foreach (int id in ids)
        {
            var kind = SpiderKind.ById(id);
            if (kind == null) continue;
            int n = kind.Smart ? V3Count : 1;
            for (int i = 0; i < n; i++)
            {
                if (World.Spiders.Any(s => s.Kind.Id == id && s.Instance == i)) continue;
                var s = new Spider(kind, World, i);
                World.Spiders.Add(s);
                if (World.Areas.Count > 0) PlaceSpider(s);
                if (kind.Smart && i == 0) s.SayHello();
            }
        }
    }

    void PlaceSpider(Spider s)
    {
        float m = 60 * World.Density;
        var areas = World.Areas;
        float px = 0, py = 0;
        for (int tries = 0; tries < 30; tries++)
        {
            var a = areas[World.Rnd.Next(areas.Count)];
            px = a.Left + m + World.Rnd.NextSingle() * Math.Max(1, a.Width - 2 * m);
            py = a.Top + m * 2 + World.Rnd.NextSingle() * Math.Max(1, a.Height - 4 * m);
            if (World.Spiders.All(o => o == s || Spider.Dist(px, py, o.X, o.Y) >= 180 * World.Density)) break;
        }
        s.Place(px, py, World.Rnd.NextSingle() * MathF.PI * 2 - MathF.PI);
    }

    public void SetLook(int scalePercent, int speedPercent, bool label, bool hud, bool glitchSkin = false, bool thoughts = false)
    {
        World.Scale = Math.Max(0.3f, scalePercent / 100f);
        World.Speed = Math.Max(0.3f, speedPercent / 100f);
        World.ShowLabel = label;
        World.Hud = hud;
        World.GlitchSkin = glitchSkin;
        World.Thoughts = thoughts;
        foreach (var s in World.Spiders) s.Geometry();
    }

    public bool HasSpiders => World.Spiders.Count > 0;
    public bool AllAsleep => World.Spiders.Count == 0 || World.Spiders.All(s => s.State == Spider.Sleep);
    public bool NeedsLuminance => World.Spiders.Any(s => s.Kind.Adaptive && s.State != Spider.Sleep);
    public bool HasSmart => World.Spiders.Any(s => s.Kind.Smart);

    /// <summary>Positionen der Spinnen in Bildschirmkoordinaten (für die Texterkennung in ihrer Nähe).</summary>
    public List<(float x, float y)> SpiderScreenPositions() =>
        World.Spiders.Where(s => s.State != Spider.Sleep).Select(s => (s.X + World.OffX, s.Y + World.OffY)).ToList();

    /// <summary>Laune der ersten V3 (für das Einstellungsfenster).</summary>
    public (float energy, float hunger, float curiosity, float trust)? Mood()
    {
        var s = World.Spiders.FirstOrDefault(x => x.Kind.Smart);
        return s == null ? null : (s.Energy, s.Hunger, s.Curiosity, World.Memory.Trust);
    }

    // ------------------------------------------------------------ Eingaben (Bildschirmkoordinaten)
    public void SetOrigin(float offX, float offY)
    {
        World.OffX = offX;
        World.OffY = offY;
    }

    public void SetAnchors(List<Anchor> screenAnchors, SKRect? ime, SKRect? status)
    {
        float ox = World.OffX, oy = World.OffY;
        var list = new List<Anchor>(screenAnchors.Count);
        foreach (var a in screenAnchors) list.Add(a.Offset(-ox, -oy));
        World.Anchors = list;
        World.Ime = Shift(ime, ox, oy);
        if (status != null) World.Status = Shift(status, ox, oy); // null = beibehalten
        foreach (var s in World.Spiders) s.RevalidateGrips(list);
    }

    /// <summary>Nur den Tipp-Bereich ändern (ohne neuen Scan).</summary>
    public void SetTyping(SKRect? ime) => World.Ime = Shift(ime, World.OffX, World.OffY);

    public void SetWords(List<SeenWord> screenWords)
    {
        World.Words = screenWords.Select(w => new SeenWord(Shifted(w.R), w.Text)).ToList();
        World.WordsVersion++;
    }

    public void SetMotion(SKRect? screen, float strength)
    {
        var r = Shift(screen, World.OffX, World.OffY);
        if (r != null && World.Motion == null) World.MotionSince = World.Now;
        World.Motion = r;
        World.MotionStrength = r == null ? 0 : strength;
    }

    public void SetCursor(bool known, float sx, float sy, float vx, float vy)
    {
        World.CursorKnown = known;
        World.CursorX = sx - World.OffX;
        World.CursorY = sy - World.OffY;
        World.CursorVx = vx;
        World.CursorVy = vy;
        World.CursorSpeed = MathF.Sqrt(vx * vx + vy * vy);
    }

    public void SetAppInfo(string app, float minutes, float typingRate, string title = null)
    {
        World.ForegroundApp = app ?? "";
        if (title != null) World.WindowTitle = title;
        World.AppMinutes = minutes;
        World.TypingRate = typingRate;
    }

    /// <summary>Ein Fenster wurde verschoben: Dinge darauf (und V3-Spinnen) fahren mit.</summary>
    public void OnWindowMoved(SKRect oldScreen, float dx, float dy)
    {
        var r = Shifted(oldScreen);
        foreach (var a in World.Anchors)
            if (r.Contains(a.R.MidX, a.R.MidY)) a.R.Offset(dx, dy);
        foreach (var s in World.Spiders)
        {
            if (!s.Kind.Smart || !r.Contains(s.X, s.Y) || s.State is Spider.Leap or Spider.Rappel) continue;
            s.Shift(dx, dy);
            s.SmartRide();
        }
    }

    SKRect Shifted(SKRect r)
    {
        r.Offset(-World.OffX, -World.OffY);
        return r;
    }

    static SKRect? Shift(SKRect? r, float dx, float dy)
    {
        if (r is not SKRect v) return null;
        v.Offset(-dx, -dy);
        return v;
    }

    public void OnUserActivity() => World.LastUserActivity = World.Now;
    public void OnTap(float x, float y) { foreach (var s in World.Spiders) s.OnTap(x - World.OffX, y - World.OffY); }
    public void OnScroll() { World.FadeSilk(); foreach (var s in World.Spiders) s.OnScroll(); }
    public void OnTyping() { foreach (var s in World.Spiders) s.OnTyping(); }
    public void OnNotification() { foreach (var s in World.Spiders) s.OnNotification(); }

    public void OnWindowChanged()
    {
        World.FadeSilk();
        foreach (var s in World.Spiders) s.SmartWindowChanged();
    }

    public void Step(float dt)
    {
        if (World.Areas.Count == 0) return;
        World.UpdateSilk(dt);
        foreach (var s in World.Spiders) s.Update(dt);
    }

    public bool Busy => World.SilkGrowing() || World.Spiders.Any(s => s.IsBusy());
    public bool WantsIdleRedraw => World.Silks.Count > 0 || World.Spiders.Any(s => s.WantsIdleRedraw());

    public SKRect ContentBounds()
    {
        var b = SKRect.Empty;
        foreach (var s in World.Spiders) Union(ref b, s.Bounds());
        foreach (var s in World.Silks)
            Union(ref b, new SKRect(Math.Min(s.Ax, s.Bx) - 4, Math.Min(s.Ay, s.By) - 4, Math.Max(s.Ax, s.Bx) + 4, Math.Max(s.Ay, s.By) + 4));
        return b;
    }

    static void Union(ref SKRect a, SKRect b)
    {
        if (b.IsEmpty) return;
        if (a.IsEmpty) a = b; else a.Union(b);
    }

    /// <summary>Ein Bild für einen Monitor. <paramref name="viewport"/> = Monitor in Weltkoordinaten.</summary>
    public SKRect Render(SKCanvas c, SKRect viewport, int key, bool partial)
    {
        var now = ContentBounds();
        var vpNow = now.IsEmpty ? SKRect.Empty : SKRect.Intersect(now, viewport);
        var dirty = lastDrawn.GetValueOrDefault(key, SKRect.Empty);
        Union(ref dirty, vpNow);
        lastDrawn[key] = vpNow;
        if (!partial) dirty = viewport;
        dirty = SKRect.Intersect(SKRect.Inflate(dirty, 4, 4), viewport);
        if (dirty.IsEmpty) return SKRect.Empty;
        dirty = new SKRect(MathF.Floor(dirty.Left), MathF.Floor(dirty.Top), MathF.Ceiling(dirty.Right), MathF.Ceiling(dirty.Bottom));
        c.Save();
        c.Translate(-viewport.Left, -viewport.Top);
        c.ClipRect(dirty);
        c.Clear(SKColors.Transparent);
        DrawContent(c, dirty);
        c.Restore();
        dirty.Offset(-viewport.Left, -viewport.Top);
        return dirty;
    }

    /// <summary>Wie Render, aber für einen einzelnen Bildschirm an (0,0) (Tests).</summary>
    public SKRect Render(SKCanvas c, bool partial) =>
        Render(c, new SKRect(0, 0, World.Width, World.Height), 0, partial);

    public void DrawContent(SKCanvas c, SKRect? clip = null)
    {
        foreach (var s in World.Silks)
        {
            float p = s.Progress();
            if (p <= 0) continue;
            byte a = (byte)(200 * s.Alpha());
            silkPaint.Color = new SKColor(0x9C, 0x9C, 0x9C, a);
            float ex = s.Ax + (s.Bx - s.Ax) * p, ey = s.Ay + (s.By - s.Ay) * p;
            c.DrawLine(s.Ax, s.Ay, ex, ey, silkPaint);
            if (p >= 1)
            {
                silkDot.Color = new SKColor(0x9C, 0x9C, 0x9C, a);
                c.DrawCircle(s.Bx, s.By, 1.4f * World.Density, silkDot);
            }
        }
        foreach (var s in World.Spiders)
        {
            if (clip is SKRect cr && !cr.IntersectsWith(s.Bounds())) continue;
            s.Draw(c);
        }
    }

    /// <summary>Standbild einer Spinne für die Karten im Einstellungsfenster.</summary>
    public static SKBitmap Preview(SpiderKind kind, int size, float density, bool glitchSkin = false)
    {
        var bmp = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var c = new SKCanvas(bmp);
        var world = new World(density) { ShowLabel = false, Hud = false, GlitchSkin = glitchSkin };
        world.SetSingleArea(size, size);
        world.Scale = size / (density * 205f);
        var spider = new Spider(kind, world);
        spider.Place(size / 2f, size / 2f + 4 * density, -MathF.PI / 2);
        float rad = 6 * density;
        var r = new SKRect(0, 0, size, size);
        using var bg = new SKPaint { IsAntialias = true, Color = kind.Adaptive ? new SKColor(0xFF16161A) : new SKColor(0xFFF4F4F0) };
        c.Clear(SKColors.Transparent);
        c.DrawRoundRect(r, rad, rad, bg);
        if (kind.Silk)
        {
            using var web = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, density * 0.8f), Color = new SKColor(0x889C9C9C) };
            float cx = size / 2f, cy = size / 2f, R = cx * 0.95f;
            const int n = 9;
            var xs = new float[n];
            var ys = new float[n];
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.PI * 2 / n + 0.2;
                xs[i] = (float)Math.Cos(a);
                ys[i] = (float)Math.Sin(a);
                c.DrawLine(cx, cy, cx + xs[i] * R, cy + ys[i] * R, web);
            }
            foreach (float f in new[] { 0.35f, 0.6f, 0.85f })
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    c.DrawLine(cx + xs[i] * R * f, cy + ys[i] * R * f, cx + xs[j] * R * f, cy + ys[j] * R * f, web);
                }
        }
        if (kind.Smart)
        {
            // kleine Gedankenblase als Erkennungszeichen
            using var bp = new SKPaint { IsAntialias = true, Color = SKColors.White };
            using var bo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, density), Color = new SKColor(0xFF0E0E0E) };
            var br = new SKRect(size * 0.58f, size * 0.06f, size * 0.94f, size * 0.26f);
            c.DrawRoundRect(br, 6 * density, 6 * density, bp);
            c.DrawRoundRect(br, 6 * density, 6 * density, bo);
            c.DrawCircle(size * 0.6f, size * 0.32f, 2.2f * density, bp);
            c.DrawCircle(size * 0.6f, size * 0.32f, 2.2f * density, bo);
            using var dots = new SKPaint { IsAntialias = true, Color = new SKColor(0xFF0E0E0E) };
            for (int i = 0; i < 3; i++) c.DrawCircle(br.Left + br.Width * (0.3f + i * 0.2f), br.MidY, 1.6f * density, dots);
        }
        if (kind.Adaptive)
        {
            c.Save();
            c.ClipRect(new SKRect(0, 0, size / 2f, size));
            bg.Color = new SKColor(0xFFF4F4F0);
            c.DrawRoundRect(r, rad, rad, bg);
            spider.SetLightMix(0);
            spider.Draw(c);
            c.Restore();
            c.Save();
            c.ClipRect(new SKRect(size / 2f, 0, size, size));
            spider.SetLightMix(1);
            spider.Draw(c);
            c.Restore();
        }
        else spider.Draw(c);
        return bmp;
    }
}
