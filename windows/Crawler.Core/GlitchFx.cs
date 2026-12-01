using SkiaSharp;

namespace Crawler.Core;

/// <summary>
/// Glitch-Effekte für "Crawler V2 Glitch" im Comic-/Multiversum-Stil: Die Spinne wird in eine
/// Ebene gezeichnet, die dann zerschnitten, eingefärbt, verpixelt, invertiert, als Farbgeister
/// wiederholt und mit Rasterpunkten, Kästchen und Rissen überlagert wird. Während eines Glitches
/// läuft alles "auf Zweien" (12 Bilder/s).
/// </summary>
public sealed class GlitchFx
{
    const int Slice = 0, Echo = 1, Pixel = 2, Invert = 3, Shatter = 4;
    static readonly SKColor Cyan = new(0xFF00E5FF), Magenta = new(0xFFFF2D95), Yellow = new(0xFFFFE600);
    const float Step = 1f / 12f;

    readonly float density;
    readonly Random r = new();
    float timer = 1.2f, burst, stepClock, intensity;
    int mode;
    bool pendingDouble;
    int seed;
    bool layerDirty = true;

    SKSurface layer, small;
    SKImage layerImg;
    int layerPx;
    float layerR, layerX, layerY;

    readonly SKPaint plain = new();
    readonly SKPaint cyan = Tint(Cyan), magenta = Tint(Magenta), yellow = Tint(Yellow);
    readonly SKPaint invert = new()
    {
        ColorFilter = SKColorFilter.CreateColorMatrix(new float[]
        {
            -1, 0, 0, 0, 1,
            0, -1, 0, 0, 1,
            0, 0, -1, 0, 1,
            0, 0, 0, 1, 0,
        })
    };
    readonly SKPaint box = new();
    readonly SKPaint dots = new() { IsAntialias = true };
    readonly SKBitmap dotTile;
    static readonly SKSamplingOptions Linear = new(SKFilterMode.Linear);
    static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest);

    public GlitchFx(float density)
    {
        this.density = density;
        int t = Math.Max(6, (int)MathF.Round(5 * density));
        dotTile = new SKBitmap(t, t);
        using (var tc = new SKCanvas(dotTile))
        using (var dp = new SKPaint { IsAntialias = true, Color = SKColors.White })
        {
            tc.Clear(SKColors.Transparent);
            tc.DrawCircle(t / 2f, t / 2f, t * 0.3f, dp);
        }
        dots.Shader = SKShader.CreateBitmap(dotTile, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat);
    }

    static SKPaint Tint(SKColor c) => new() { ColorFilter = SKColorFilter.CreateBlendMode(c, SKBlendMode.SrcIn) };

    public bool Active => burst > 0;

    /// <returns>true, wenn gerade ein neuer Glitch beginnt</returns>
    public bool Update(float dt, bool asleep)
    {
        if (asleep)
        {
            burst = 0;
            Release();
            return false;
        }
        if (burst > 0)
        {
            burst -= dt;
            stepClock += dt;
            if (stepClock >= Step)
            {
                stepClock -= Step;
                seed = r.Next();
                layerDirty = true;
            }
            if (burst <= 0 && pendingDouble)
            {
                pendingDouble = false;
                timer = 0.08f + r.NextSingle() * 0.15f;
            }
            return false;
        }
        timer -= dt;
        if (timer > 0) return false;
        if (r.NextSingle() < 0.5f)
        {
            Start(r.Next(2) == 0 ? Slice : Pixel, 0.06f + r.NextSingle() * 0.1f, 0.45f);
            timer = 0.9f + r.NextSingle() * 1.8f;
        }
        else
        {
            float roll = r.NextSingle();
            int m = roll < 0.28f ? Slice : roll < 0.52f ? Echo : roll < 0.7f ? Shatter : roll < 0.86f ? Pixel : Invert;
            Start(m, 0.25f + r.NextSingle() * 0.55f, 0.75f + r.NextSingle() * 0.6f);
            pendingDouble = r.NextSingle() < 0.35f;
            timer = 2.2f + r.NextSingle() * 4f;
        }
        return true;
    }

    /// <summary>Großer Glitch auf Kommando (z.B. beim Teleport-Sprung).</summary>
    public void Trigger(bool big)
    {
        if (big) Start(r.Next(2) == 0 ? Echo : Shatter, 0.35f + r.NextSingle() * 0.25f, 1.3f);
        else Start(Slice, 0.18f, 0.9f);
        timer = Math.Max(timer, 1.2f);
    }

    void Start(int m, float len, float inten)
    {
        mode = m;
        burst = len;
        intensity = inten;
        stepClock = 0;
        seed = r.Next();
        layerDirty = true;
    }

    public Random StepRandom(int salt) => new(seed * 31 + salt);

    public void Draw(SKCanvas c, Action<SKCanvas> figure, float cx, float cy, float radius, float dp)
    {
        EnsureLayer(radius);
        if (layerDirty || layerImg == null)
        {
            layerDirty = false;
            layerX = cx;
            layerY = cy;
            var lc = layer.Canvas;
            lc.Clear(SKColors.Transparent);
            lc.Save();
            float s = layerPx / (radius * 2);
            lc.Scale(s, s);
            lc.Translate(-(cx - radius), -(cy - radius));
            figure(lc);
            lc.Restore();
            layerImg?.Dispose();
            layerImg = layer.Snapshot();
        }
        var L = new Random(seed);
        float k = intensity;
        float ox = layerX - radius, oy = layerY - radius;
        float size = radius * 2;

        if (L.NextSingle() < 0.55f)
        {
            ox += (L.NextSingle() - 0.5f) * 18 * dp * k;
            oy += (L.NextSingle() - 0.5f) * 6 * dp * k;
        }

        float off = (3 + L.NextSingle() * 7) * dp * k;
        DrawLayer(c, cyan, ox - off, oy + (L.NextSingle() - 0.5f) * off, size, 200);
        DrawLayer(c, magenta, ox + off, oy + (L.NextSingle() - 0.5f) * off, size, 200);

        switch (mode)
        {
            case Echo:
            {
                SKPaint[] ghosts = { cyan, magenta, yellow };
                int n = 2 + L.Next(3);
                for (int i = 0; i < n; i++)
                {
                    float gx = (L.NextSingle() - 0.5f) * 60 * dp * k;
                    float gy = (L.NextSingle() - 0.5f) * 34 * dp * k;
                    float gs = 0.85f + L.NextSingle() * 0.35f;
                    float pad = size * (gs - 1) / 2;
                    var gp = ghosts[i % 3];
                    gp.Color = SKColors.Black.WithAlpha((byte)(110 + L.Next(90)));
                    c.DrawImage(layerImg, new SKRect(ox + gx - pad, oy + gy - pad, ox + gx + size + pad, oy + gy + size + pad), Linear, gp);
                    gp.Color = SKColors.Black;
                }
                DrawSlices(c, L, ox, oy, size, dp, k * 0.5f, plain);
                break;
            }
            case Pixel:
                DrawPixelated(c, L, ox, oy, size, dp, k);
                break;
            case Invert:
                DrawSlices(c, L, ox, oy, size, dp, k, L.Next(2) == 0 ? invert : plain);
                if (L.NextSingle() < 0.6f) DrawLayer(c, invert, ox, oy, size, 255);
                break;
            case Shatter:
                DrawShatter(c, L, ox, oy, size, dp, k);
                break;
            default:
                DrawSlices(c, L, ox, oy, size, dp, k, plain);
                break;
        }
        DrawDebris(c, L, layerX, layerY, radius, dp, k);
    }

    void DrawLayer(SKCanvas c, SKPaint p, float x, float y, float size, byte alpha)
    {
        var old = p.Color;
        p.Color = SKColors.Black.WithAlpha(alpha);
        c.DrawImage(layerImg, new SKRect(x, y, x + size, y + size), Linear, p);
        p.Color = old;
    }

    void DrawSlices(SKCanvas c, Random L, float ox, float oy, float size, float dp, float k, SKPaint basePaint)
    {
        int bands = 5 + L.Next(6);
        float y = 0;
        float scale = layerPx / size;
        for (int i = 0; i < bands && y < size; i++)
        {
            float h = i == bands - 1 ? size - y : size / bands * (0.4f + L.NextSingle() * 1.2f);
            h = Math.Min(h, size - y);
            float shift = L.NextSingle() < 0.4f ? 0 : (L.NextSingle() - 0.5f) * 34 * dp * k;
            var p = basePaint;
            float roll = L.NextSingle();
            if (roll < 0.12f * k) p = cyan;
            else if (roll < 0.24f * k) p = magenta;
            else if (roll < 0.29f * k) p = yellow;
            float stretch = L.NextSingle() < 0.15f * k ? 1.15f + L.NextSingle() * 0.35f : 1f;
            var src = new SKRect(0, y * scale, layerPx, (y + h) * scale);
            float wdt = size * stretch;
            var dst = new SKRect(ox + shift - (wdt - size) / 2, oy + y, ox + shift + size + (wdt - size) / 2, oy + y + h);
            c.DrawImage(layerImg, src, dst, Linear, p);
            y += h;
        }
    }

    void DrawShatter(SKCanvas c, Random L, float ox, float oy, float size, float dp, float k)
    {
        DrawLayer(c, plain, ox, oy, size, 255);
        int n = 5 + L.Next(6);
        float s = layerPx / size;
        for (int i = 0; i < n; i++)
        {
            float bw = (18 + L.NextSingle() * 70) * dp, bh = (6 + L.NextSingle() * 30) * dp;
            float bx = size * 0.15f + L.NextSingle() * Math.Max(1, size * 0.7f - bw);
            float by = size * 0.15f + L.NextSingle() * Math.Max(1, size * 0.7f - bh);
            var src = new SKRect(bx * s, by * s, (bx + bw) * s, (by + bh) * s);
            float dx = (L.NextSingle() - 0.5f) * 46 * dp * k, dy = (L.NextSingle() - 0.5f) * 18 * dp * k;
            var dst = new SKRect(ox + bx + dx, oy + by + dy, ox + bx + bw + dx, oy + by + bh + dy);
            float roll = L.NextSingle();
            var p = roll < 0.25f ? cyan : roll < 0.5f ? magenta : roll < 0.6f ? invert : plain;
            c.DrawImage(layerImg, src, dst, Linear, p);
        }
    }

    void DrawPixelated(SKCanvas c, Random L, float ox, float oy, float size, float dp, float k)
    {
        float block = (3 + L.NextSingle() * 5 * k) * dp;
        int sw = Math.Max(8, (int)(size / block));
        if (small == null || small.Canvas.DeviceClipBounds.Width != sw)
        {
            small?.Dispose();
            small = SKSurface.Create(new SKImageInfo(sw, sw, SKColorType.Bgra8888, SKAlphaType.Premul));
        }
        small.Canvas.Clear(SKColors.Transparent);
        small.Canvas.DrawImage(layerImg, new SKRect(0, 0, sw, sw), Linear, plain);
        using (var img = small.Snapshot())
            c.DrawImage(img, new SKRect(ox, oy, ox + size, oy + size), Nearest, plain);
        if (L.NextSingle() < 0.7f)
        {
            float y = size * (0.25f + L.NextSingle() * 0.5f), h = size * (0.06f + L.NextSingle() * 0.12f);
            float scale = layerPx / size;
            float shift = (L.NextSingle() - 0.5f) * 20 * dp;
            c.DrawImage(layerImg, new SKRect(0, y * scale, layerPx, (y + h) * scale),
                new SKRect(ox + shift, oy + y, ox + shift + size, oy + y + h), Linear, plain);
        }
    }

    void DrawDebris(SKCanvas c, Random L, float cx, float cy, float radius, float dp, float k)
    {
        SKColor[] cols = { Cyan, Magenta, Yellow, new(0xFF0E0E0E), SKColors.White };
        int boxes = 2 + L.Next(4);
        for (int i = 0; i < boxes; i++)
        {
            float bw = (6 + L.NextSingle() * 40) * dp, bh = (3 + L.NextSingle() * 12) * dp;
            float bx = cx + (L.NextSingle() - 0.5f) * radius * 1.4f, by = cy + (L.NextSingle() - 0.5f) * radius * 1.4f;
            box.Color = cols[L.Next(cols.Length)].WithAlpha((byte)(150 + L.Next(100)));
            box.Style = L.NextSingle() < 0.35f ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
            box.StrokeWidth = Math.Max(1f, 1.2f * density);
            c.DrawRect(new SKRect(bx, by, bx + bw, by + bh), box);
        }
        box.Style = SKPaintStyle.Fill;
        int streaks = 1 + L.Next(3);
        for (int i = 0; i < streaks; i++)
        {
            float sw = (40 + L.NextSingle() * 110) * dp * k, sh = Math.Max(1.5f * density, (1 + L.NextSingle() * 2) * dp);
            float sx = cx + (L.NextSingle() - 0.7f) * radius, sy = cy + (L.NextSingle() - 0.5f) * radius;
            box.Color = (L.Next(2) == 0 ? Cyan : Magenta).WithAlpha(200);
            c.DrawRect(new SKRect(sx, sy, sx + sw, sy + sh), box);
        }
        if (L.NextSingle() < 0.55f * k)
        {
            float bw = (30 + L.NextSingle() * 60) * dp, bh = (20 + L.NextSingle() * 50) * dp;
            float bx = cx + (L.NextSingle() - 0.5f) * radius, by = cy + (L.NextSingle() - 0.5f) * radius;
            dots.ColorFilter = SKColorFilter.CreateBlendMode((L.Next(2) == 0 ? Magenta : Cyan).WithAlpha(170), SKBlendMode.SrcIn);
            c.DrawRect(new SKRect(bx, by, bx + bw, by + bh), dots);
        }
    }

    void EnsureLayer(float radius)
    {
        float size = radius * 2;
        int px = Math.Max(16, (int)Math.Min(size, 1100f));
        if (layer == null || layerPx != px || layerR != radius)
        {
            layer?.Dispose();
            layer = SKSurface.Create(new SKImageInfo(px, px, SKColorType.Bgra8888, SKAlphaType.Premul));
            layerPx = px;
            layerR = radius;
            layerDirty = true;
        }
    }

    /// <summary>Speicher freigeben, wenn länger nichts los ist.</summary>
    public void Release()
    {
        layerImg?.Dispose();
        layerImg = null;
        layer?.Dispose();
        layer = null;
        small?.Dispose();
        small = null;
    }
}
