using Crawler.Core;
using SkiaSharp;

// Rendert die Spinnen auf einen künstlichen Desktop (nur zur optischen Kontrolle).
var outDir = args.Length > 0 ? args[0] : "frames";
Directory.CreateDirectory(outDir);
const int W = 1920, H = 1080;
long fakeNow = 1_000_000;

List<Anchor> Desktop(SKRect? typing)
{
    var list = new List<Anchor>();
    var r = new Random(3);
    // Desktop-Icons links
    for (int col = 0; col < 2; col++)
        for (int row = 0; row < 7; row++)
            list.Add(new Anchor(new SKRect(20 + col * 100, 20 + row * 110, 100 + col * 100, 110 + row * 110), Anchor.Item));
    // Taskleiste
    for (int i = 0; i < 12; i++)
        list.Add(new Anchor(new SKRect(700 + i * 48, H - 44, 740 + i * 48, H - 4), Anchor.Item));
    // Fenster mit Text
    int words = 0;
    for (int line = 0; line < 18; line++)
    {
        float y = 260 + line * 34, x = 640;
        while (x < 1700)
        {
            float ww = 30 + r.Next(110);
            if (x + ww > 1720) break;
            var a = new Anchor(new SKRect(x, y, x + ww, y + 20), Anchor.Word);
            if (words++ == 61) { a.Fav = true; a.Text = "Spinne"; }
            list.Add(a);
            x += ww + 12;
        }
    }
    // Buttons in der Titelleiste
    for (int i = 0; i < 3; i++) list.Add(new Anchor(new SKRect(1600 + i * 46, 180, 1640 + i * 46, 210), Anchor.Item));
    return list;
}

void Background(SKCanvas c, List<Anchor> anchors, bool dark = false)
{
    c.Clear(new SKColor(0xFF3A6EA5));
    using var p = new SKPaint { IsAntialias = true };
    p.Color = dark ? new SKColor(0xFF1E1E22) : SKColors.White;
    c.DrawRect(new SKRect(600, 170, 1760, 900), p);
    p.Color = dark ? new SKColor(0xFF2B2B30) : new SKColor(0xFFEDEDED);
    c.DrawRect(new SKRect(600, 170, 1760, 220), p);
    p.Color = new SKColor(0xFF202020);
    c.DrawRect(new SKRect(0, H - 48, W, H), p);
    foreach (var a in anchors)
    {
        if (a.Kind == Anchor.Item)
        {
            p.Color = SKColor.FromHsv((a.R.Left * 7 + a.R.Top) % 360, 45, 95);
            c.DrawRoundRect(SKRect.Inflate(a.R, -10, -10), 8, 8, p);
        }
        else
        {
            p.Color = a.Fav ? new SKColor(0xFFFF9DB5) : (dark ? new SKColor(0xFF6A6A70) : new SKColor(0xFFB8B8B8));
            c.DrawRect(new SKRect(a.R.Left, a.R.Top + 4, a.R.Right, a.R.Bottom - 4), p);
        }
    }
}

void Save(SKBitmap bmp, string name)
{
    using var img = SKImage.FromBitmap(bmp);
    using var data = img.Encode(SKEncodedImageFormat.Png, 90);
    File.WriteAllBytes(Path.Combine(outDir, name + ".png"), data.ToArray());
}

Scene NewScene(params int[] ids)
{
    var s = new Scene(1.0f);
    s.World.Clock = () => fakeNow;
    s.World.LastUserActivity = fakeNow;
    s.SetActive(ids);
    s.SetSize(W, H);
    s.SetLook(80, 100, true, true);
    return s;
}

void Run(Scene s, float sec, Action<int> each = null)
{
    for (int i = 0; i < sec * 60; i++)
    {
        fakeNow += 16;
        s.Step(1f / 60);
        each?.Invoke(i);
    }
}

using var bmp = new SKBitmap(W, H, SKColorType.Bgra8888, SKAlphaType.Premul);
using var canvas = new SKCanvas(bmp);

// 1) alle Spinnen
{
    var anchors = Desktop(null);
    var s = NewScene(1, 2, 3, 4);
    s.SetAnchors(anchors, null, new SKRect(W - 380, H - 200, W - 20, H - 60), 0, 0);
    int n = 0;
    Run(s, 30, i =>
    {
        s.World.LastUserActivity = fakeNow;
        if (i % 150 == 0)
        {
            Background(canvas, anchors);
            s.DrawContent(canvas);
            Save(bmp, $"all_{n++:00}");
        }
    });
}
// 2) V2 Launen
{
    var anchors = Desktop(null);
    var s = NewScene(2);
    s.SetAnchors(anchors, null, new SKRect(W - 380, H - 200, W - 20, H - 60), 0, 0);
    Run(s, 8, _ => s.World.LastUserActivity = fakeNow);
    var sp = s.World.Spiders[0];
    sp.Place(1100, 400, 0);
    for (int i = 0; i < 20 && sp.State != Spider.Rappel; i++) sp.OnScroll();
    Run(s, 0.8f);
    Background(canvas, anchors); s.DrawContent(canvas); Save(bmp, "v2_rappel");
    Run(s, 4f);
    s.OnNotification();
    Run(s, 3f);
    Background(canvas, anchors); s.DrawContent(canvas); Save(bmp, "v2_notify");
    var typing = new SKRect(900, 400, 1500, 560);
    s.SetAnchors(anchors, typing, null, 0, 0);
    Run(s, 3f);
    for (int i = 0; i < 10; i++) { s.OnTyping(); Run(s, 0.4f, _ => s.World.LastUserActivity = fakeNow); }
    Background(canvas, anchors); s.DrawContent(canvas); Save(bmp, "v2_typing");
    s.SetAnchors(anchors, null, null, 0, 0);
    s.World.LastUserActivity = fakeNow - 120_000;
    Run(s, 8f);
    Background(canvas, anchors); s.DrawContent(canvas); Save(bmp, "v2_sleep");
}
// 3) Shade auf dunklem Fenster
{
    var anchors = Desktop(null);
    var s = NewScene(3);
    s.SetAnchors(anchors, null, null, 0, 0);
    int cell = 16, cols = W / cell, rows = H / cell;
    var grid = new float[cols * rows];
    for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++)
    {
        int x = c * cell, y = r * cell;
        grid[r * cols + c] = (x >= 600 && x < 1760 && y >= 170 && y < 900) ? 0.1f : 0.45f;
    }
    s.World.Spiders[0].Place(1100, 500, 0);
    int n = 0;
    Run(s, 20, i =>
    {
        s.World.LastUserActivity = fakeNow;
        if (i % 30 == 0) s.World.SetLuminance(grid, cols, rows, cell);
        if (i % 200 == 0) { Background(canvas, anchors, true); s.DrawContent(canvas); Save(bmp, $"shade_{n++:00}"); }
    });
}
// 4) Glitch
{
    var anchors = Desktop(null);
    var s = NewScene(4);
    s.SetAnchors(anchors, null, null, 0, 0);
    var sp = s.World.Spiders[0];
    int n = 0, act = 0;
    using var crop = new SKBitmap(600, 600);
    Run(s, 80, i =>
    {
        s.World.LastUserActivity = fakeNow;
        if (n < 24 && sp.Glitching() && act++ % 4 == 0)
        {
            Background(canvas, anchors); s.DrawContent(canvas);
            int x0 = (int)Math.Clamp(sp.X - 300, 0, W - 600), y0 = (int)Math.Clamp(sp.Y - 300, 0, H - 600);
            bmp.ExtractSubset(crop, new SKRectI(x0, y0, x0 + 600, y0 + 600));
            Save(crop, $"glitch_{n++:00}");
        }
    });
}
// 5) Vorschauen + Teilneuzeichnen prüfen
{
    for (int i = 0; i < SpiderKind.All.Length; i++)
    {
        using var p = Scene.Preview(SpiderKind.All[i], 184, 2f);
        Save(p, $"preview_{i + 1}");
    }
    var s = NewScene(1, 2);
    s.SetAnchors(Desktop(null), null, null, 0, 0);
    using var layer = new SKBitmap(W, H, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var lc = new SKCanvas(layer);
    lc.Clear(SKColors.Transparent);
    s.Render(lc, false);
    double area = 0; int frames = 0;
    Run(s, 10, i => { var d = s.Render(lc, true); area += d.Width * d.Height; frames++; s.World.LastUserActivity = fakeNow; });
    Console.WriteLine($"Teilneuzeichnen: im Schnitt {area / frames / (W * H) * 100:0.0}% der Fläche pro Bild");
    Save(layer, "overlay_layer");
}
using (var ic = Scene.Preview(SpiderKind.All[0], 256, 2.8f)) Save(ic, "icon_256");
Console.WriteLine("fertig: " + Path.GetFullPath(outDir));
