using SkiaSharp;

namespace Crawler.Core;

/// <summary>
/// Hält alle aktiven Spinnen und zeichnet sie (Gegenstück zur Android-CrawlerView, ohne Fenster).
/// Liefert außerdem das Rechteck, das sich seit dem letzten Bild verändert hat.
/// </summary>
public sealed class Scene
{
    public readonly World World;
    readonly SKPaint silkPaint;
    readonly SKPaint silkDot;
    SKRect lastDrawn = SKRect.Empty;

    public Scene(float density)
    {
        World = new World(density);
        silkPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, 0.9f * density) };
        silkDot = new SKPaint { IsAntialias = true, Color = new SKColor(0xFF9C9C9C) };
    }

    public void SetSize(int w, int h)
    {
        bool first = World.Width <= 0;
        World.Width = w;
        World.Height = h;
        foreach (var s in World.Spiders)
        {
            if (first) PlaceSpider(s);
            else s.Place(Spider.Clamp(s.X, 40 * World.Density, w - 40 * World.Density),
                Spider.Clamp(s.Y, 40 * World.Density, h - 40 * World.Density), s.Heading);
        }
    }

    public void SetActive(IList<int> ids)
    {
        World.Spiders.RemoveAll(s => !ids.Contains(s.Kind.Id));
        foreach (int id in ids)
        {
            if (World.Spiders.Any(s => s.Kind.Id == id)) continue;
            var kind = SpiderKind.ById(id);
            if (kind == null) continue;
            var s = new Spider(kind, World);
            World.Spiders.Add(s);
            if (World.Width > 0) PlaceSpider(s);
        }
    }

    void PlaceSpider(Spider s)
    {
        float m = 60 * World.Density;
        float px = World.Width / 2f, py = World.Height * 0.55f;
        for (int tries = 0; tries < 20; tries++)
        {
            px = m + World.Rnd.NextSingle() * (World.Width - 2 * m);
            py = m * 2 + World.Rnd.NextSingle() * (World.Height - 4 * m);
            if (World.Spiders.All(o => o == s || Spider.Dist(px, py, o.X, o.Y) >= 180 * World.Density)) break;
        }
        s.Place(px, py, World.Rnd.NextSingle() * MathF.PI * 2 - MathF.PI);
    }

    public void SetLook(int scalePercent, int speedPercent, bool label, bool hud)
    {
        World.Scale = Math.Max(0.3f, scalePercent / 100f);
        World.Speed = Math.Max(0.3f, speedPercent / 100f);
        World.ShowLabel = label;
        World.Hud = hud;
        foreach (var s in World.Spiders) s.Geometry();
    }

    public bool HasSpiders => World.Spiders.Count > 0;
    public bool AllAsleep => World.Spiders.Count == 0 || World.Spiders.All(s => s.State == Spider.Sleep);
    public bool NeedsLuminance => World.Spiders.Any(s => s.Kind.Adaptive && s.State != Spider.Sleep);

    /// <summary>Anker in Bildschirmkoordinaten; (offX, offY) = Lage des Overlays.</summary>
    public void SetAnchors(List<Anchor> screenAnchors, SKRect? ime, SKRect? status, float offX, float offY)
    {
        World.OffX = offX;
        World.OffY = offY;
        var list = new List<Anchor>(screenAnchors.Count);
        foreach (var a in screenAnchors) list.Add(a.Offset(-offX, -offY));
        World.Anchors = list;
        World.Ime = Shift(ime, offX, offY);
        World.Status = Shift(status, offX, offY);
        foreach (var s in World.Spiders) s.RevalidateGrips(list);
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
    public void OnWindowChanged() => World.FadeSilk();

    public void Step(float dt)
    {
        if (World.Width <= 0) return;
        World.UpdateSilk(dt);
        foreach (var s in World.Spiders) s.Update(dt);
    }

    public bool Busy => World.SilkGrowing() || World.Spiders.Any(s => s.IsBusy());
    public bool WantsIdleRedraw => World.Silks.Count > 0 || World.Spiders.Any(s => s.WantsIdleRedraw());

    /// <summary>Alles, was gerade gezeichnet wird.</summary>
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
        if (a.IsEmpty) a = b; else a.Union(b);
    }

    /// <summary>
    /// Zeichnet die Szene. Bei partial=true wird nur das veränderte Rechteck gelöscht und neu
    /// gezeichnet; zurückgegeben wird dieses Rechteck (leer = nichts zu tun).
    /// </summary>
    public SKRect Render(SKCanvas c, bool partial)
    {
        var now = ContentBounds();
        var dirty = lastDrawn;
        Union(ref dirty, now);
        lastDrawn = now;
        if (!partial) dirty = new SKRect(0, 0, World.Width, World.Height);
        dirty = SKRect.Intersect(SKRect.Inflate(dirty, 4, 4), new SKRect(0, 0, World.Width, World.Height));
        if (dirty.IsEmpty) return SKRect.Empty;
        dirty = new SKRect(MathF.Floor(dirty.Left), MathF.Floor(dirty.Top), MathF.Ceiling(dirty.Right), MathF.Ceiling(dirty.Bottom));
        c.Save();
        c.ClipRect(dirty);
        c.Clear(SKColors.Transparent);
        DrawContent(c);
        c.Restore();
        return dirty;
    }

    public void DrawContent(SKCanvas c)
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
        foreach (var s in World.Spiders) s.Draw(c);
    }

    /// <summary>Standbild einer Spinne für die Karten im Einstellungsfenster.</summary>
    public static SKBitmap Preview(SpiderKind kind, int size, float density)
    {
        var bmp = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var c = new SKCanvas(bmp);
        var world = new World(density) { ShowLabel = false, Hud = false, Width = size, Height = size };
        world.Scale = size / (density * 205f);
        var spider = new Spider(kind, world);
        spider.Place(size / 2f, size / 2f + 4 * density, -MathF.PI / 2);
        float rad = 6 * density;
        var r = new SKRect(0, 0, size, size);
        using var bg = new SKPaint { IsAntialias = true, Color = kind.Adaptive ? new SKColor(0xFF16161A) : new SKColor(0xFFF4F4F0) };
        c.Clear(SKColors.Transparent);
        c.DrawRoundRect(r, rad, rad, bg);
        if (kind.V2)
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
