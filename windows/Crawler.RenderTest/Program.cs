using Crawler.Core;
using SkiaSharp;

// Testbilder unter Linux: Bildanalyse ("Sehen"), alle Spinnen, V3-Verhalten, Glitch-Skin, zwei Monitore.
var outDir = args.Length > 0 ? args[0] : "frames";
Directory.CreateDirectory(outDir);
const int W = 1920, H = 1080;
long fakeNow = 1_000_000;

void Save(SKBitmap bmp, string name)
{
    using var img = SKImage.FromBitmap(bmp);
    using var data = img.Encode(SKEncodedImageFormat.Png, 90);
    File.WriteAllBytes(Path.Combine(outDir, name + ".png"), data.ToArray());
}

// ------------------------------------------------------------ künstlicher Desktop mit echter Schrift
SKBitmap Desktop(int w, int h, bool dark, int seed)
{
    var bmp = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var c = new SKCanvas(bmp);
    var r = new Random(seed);
    c.Clear(new SKColor(0xFF2F5D8A));
    using var p = new SKPaint { IsAntialias = true };
    using var font = new SKFont(Fonts.Sans, 15);
    using var small = new SKFont(Fonts.Sans, 12);
    // Desktop-Icons mit Beschriftung
    string[] names = { "Papierkorb", "Chrome", "Steam", "Discord", "Spotify", "Dokumente", "Spiele" };
    for (int i = 0; i < names.Length; i++)
    {
        float x = 24, y = 20 + i * 100;
        p.Color = SKColor.FromHsv(i * 47 % 360, 60, 90);
        c.DrawRoundRect(new SKRect(x + 14, y, x + 62, y + 48), 8, 8, p);
        p.Color = SKColors.White;
        float tw = small.MeasureText(names[i]);
        c.DrawText(names[i], x + 38 - tw / 2, y + 66, small, p);
    }
    // Fenster
    var win = new SKRect(w * 0.3f, h * 0.12f, w * 0.92f, h * 0.86f);
    p.Color = dark ? new SKColor(0xFF1E1F22) : SKColors.White;
    c.DrawRect(win, p);
    p.Color = dark ? new SKColor(0xFF2B2D31) : new SKColor(0xFFEDEDED);
    c.DrawRect(new SKRect(win.Left, win.Top, win.Right, win.Top + 36), p);
    p.Color = dark ? SKColors.White : SKColors.Black;
    c.DrawText("Spinnen im Alltag – Wikipedia", win.Left + 14, win.Top + 24, font, p);
    string text = "Die Spinnen sind eine Ordnung der Spinnentiere mit über 50.000 beschriebenen Arten. "
        + "Sie haben acht Beine und spinnen Fäden aus Seide. Error beim Laden? Kein Problem, lol. "
        + "Viele Arten bauen Netze, andere jagen frei am Boden oder lauern in Verstecken auf Beute. "
        + "Pizza gibt es heute nicht. Der Crawler läuft über Wörter, Icons und Buttons und hält sich fest. ";
    float tx = win.Left + 24, ty = win.Top + 70, lineH = 24;
    foreach (var word in (text + text + text).Split(' '))
    {
        float ww = font.MeasureText(word + " ");
        if (tx + ww > win.Right - 24) { tx = win.Left + 24; ty += lineH; }
        if (ty > win.Bottom - 120) break;
        c.DrawText(word, tx, ty, font, p);
        tx += ww;
    }
    // Buttons
    for (int i = 0; i < 3; i++)
    {
        var b = new SKRect(win.Left + 24 + i * 140, win.Bottom - 70, win.Left + 144 + i * 140, win.Bottom - 34);
        p.Color = new SKColor(0xFF1F6FEB);
        c.DrawRoundRect(b, 6, 6, p);
        p.Color = SKColors.White;
        c.DrawText(new[] { "Speichern", "Abbrechen", "Hilfe" }[i], b.Left + 18, b.Top + 24, font, p);
    }
    // Taskleiste
    p.Color = new SKColor(0xFF202020);
    c.DrawRect(new SKRect(0, h - 48, w, h), p);
    for (int i = 0; i < 9; i++)
    {
        p.Color = SKColor.FromHsv(i * 37 % 360, 50, 95);
        c.DrawRoundRect(new SKRect(w / 2f - 230 + i * 52, h - 40, w / 2f - 198 + i * 52, h - 8), 6, 6, p);
    }
    p.Color = SKColors.White;
    c.DrawText("14:32", w - 70, h - 18, small, p);
    return bmp;
}

List<Anchor> See(SKBitmap desktop, float ox, float oy, Vision v)
{
    var t0 = DateTime.Now;
    var res = v.Analyze(desktop.Bytes, desktop.Width, desktop.Height, desktop.RowBytes, ox, oy, 1f);
    Console.WriteLine($"Analyse {desktop.Width}x{desktop.Height}: {(DateTime.Now - t0).TotalMilliseconds:0} ms, {res.Anchors.Count} Halte-Punkte " +
                      $"({res.Anchors.Count(a => a.Kind == Anchor.Word)} Wörter)");
    return res.Anchors;
}

Scene NewScene(int[] ids, int v3 = 1, bool glitch = false, bool thoughts = true)
{
    var s = new Scene(1.0f);
    s.World.Clock = () => fakeNow;
    s.World.LastUserActivity = fakeNow;
    s.SetLook(100, 100, true, true, glitch, thoughts);
    s.SetActive(ids, v3);
    return s;
}

void Run(Scene s, float sec, Action<int> each = null)
{
    for (int i = 0; i < sec * 60; i++)
    {
        fakeNow += 16;
        s.World.LastUserActivity = fakeNow;
        s.Step(1f / 60);
        each?.Invoke(i);
    }
}

void Frame(SKBitmap bg, Scene s, string name)
{
    using var bmp = bg.Copy();
    using var c = new SKCanvas(bmp);
    s.DrawContent(c);
    Save(bmp, name);
}

// 1) Sehen
using var desk = Desktop(W, H, false, 1);
var vision = new Vision();
var anchors = See(desk, 0, 0, vision);
using (var dbg = desk.Copy())
using (var c = new SKCanvas(dbg))
using (var p = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f })
{
    foreach (var a in anchors)
    {
        p.Color = a.Kind == Anchor.Word ? new SKColor(0xFFFF2D95) : new SKColor(0xFF00E5FF);
        c.DrawRect(a.R, p);
    }
    Save(dbg, "vision");
}

// 2) V3 mit Gedanken und Maus
{
    var s = NewScene(new[] { 5 }, 2);
    s.SetSize(W, H);
    s.SetAnchors(anchors, null, new SKRect(W - 380, H - 200, W - 20, H - 60));
    s.SetAppInfo("chrome", 42, 0);
    var a = s.World.Spiders[0];
    var b = s.World.Spiders[1];
    a.Place(900, 500, 0);
    b.Place(1300, 600, 0);
    Run(s, 3);
    Frame(desk, s, "v3_hello");
    s.SetAppInfo("chrome", 42, 30, "Spinnen im Alltag – Wikipedia – Google Chrome");
    s.SetWords(new List<SeenWord> { new(new SKRect(a.X + 10, a.Y, a.X + 60, a.Y + 20), "Spinnentiere"), new(new SKRect(a.X - 80, a.Y + 30, a.X - 20, a.Y + 50), "Seide") });
    Console.WriteLine("---- Steckbrief für die KI ----\n" + AiContext.Build(a, "caught", null, s.World) + "\n------");
    var asked = new List<string>();
    int lastSeq = 0;
    s.World.AiRequest = (ticket, text) => { asked.Add(text); lastSeq = ticket.Seq; return true; };
    s.World.Thoughts = true;
    Run(s, 7);
    a.OnTap(a.X, a.Y); // tot stellen → Gedanke anfragen
    Console.WriteLine($"KI-Anfragen nach Klick: {asked.Count}" + (asked.Count > 0 ? "\n" + asked[^1].Split('\n')[0] : ""));
    a.AiThought(lastSeq, "Ich bin tot. Wirklich. Geh weiter.");
    Run(s, 0.5f);
    Frame(desk, s, "v3_ai_bubble");
    // Augen: mit CanSee kommt nach spätestens ein paar Minuten eine Anfrage zum Hinschauen
    int looks = 0, plain = 0;
    s.World.CanSee = () => true;
    s.World.AiRequest = (ticket, text) =>
    {
        if (ticket.Look) { looks++; if (looks == 1) Console.WriteLine("Hinschau-Steckbrief:\n" + text); }
        else plain++;
        a.AiThought(ticket.Seq, ticket.Look ? "Division durch Null? Was für ein Drama." : "Hm.");
        return true;
    };
    a.Energy = 90; a.Hunger = 10;
    Run(s, 420);
    Console.WriteLine($"In 7 Minuten: {looks}× hingeschaut, {plain}× normal nachgedacht");
    if (looks < 1 || looks > 3) throw new Exception("Hinschauen kommt nicht im erwarteten Takt");
    s.World.CanSee = null;
    s.World.AiRequest = null;
    // Wörter in der Nähe (wie von der Texterkennung)
    s.SetWords(new List<SeenWord> { new(new SKRect(950, 480, 1000, 500), "Error"), new(new SKRect(1330, 560, 1360, 580), "lol") });
    Run(s, 1.2f);
    Frame(desk, s, "v3_words");
    // Hunger → jagt den Mauszeiger
    a.Hunger = 90;
    Run(s, 6, i =>
    {
        float t = i / 60f;
        s.SetCursor(true, 1100 + MathF.Sin(t) * 200, 400 + MathF.Cos(t * 0.7f) * 120, 30, 10);
    });
    Frame(desk, s, "v3_hunt");
    // streicheln
    a.Hunger = 10;
    Run(s, 4, _ => s.SetCursor(true, a.X, a.Y, 0, 0));
    Frame(desk, s, "v3_pet");
    // direkt anklicken → tot stellen
    s.OnTap(a.X, a.Y);
    Run(s, 1.5f, _ => s.SetCursor(true, 200, 900, 0, 0));
    Frame(desk, s, "v3_dead");
    // Video
    s.SetMotion(new SKRect(1100, 250, 1600, 550), 0.9f);
    fakeNow += 4000;
    a.Curiosity = 90;
    Run(s, 12);
    Frame(desk, s, "v3_watch");
    s.SetMotion(null, 0);
    // müde → nach Hause und schlafen
    a.Energy = 10;
    Run(s, 14);
    Frame(desk, s, "v3_home");
    // Wege mit Sprüngen: Ziel hinter großer leerer Fläche
    b.Place(1300, 300, 0);
    var sp = new List<Anchor>(anchors) { new(new SKRect(200, 950, 260, 990), Anchor.Item) };
    s.SetAnchors(sp, null, null);
    int n = 0;
    Run(s, 20, i => { if (b.State == Spider.Leap && n < 3 && i % 6 == 0) Frame(desk, s, $"v3_leap_{n++}"); });
}

// 3) alle Spinnen + Glitch-Skin
{
    var s = NewScene(new[] { 1, 2, 3, 5 }, 1, glitch: true);
    s.SetSize(W, H);
    s.SetAnchors(anchors, null, null);
    int n = 0;
    Run(s, 20, i => { if (i % 200 == 0) Frame(desk, s, $"skin_{n++:00}"); });
}

// 4) zwei Monitore (rechts kleiner und tiefer)
{
    const int W2 = 1280, H2 = 1024;
    using var desk2 = Desktop(W2, H2, true, 2);
    var v2 = new Vision();
    var all = new List<Anchor>(anchors);
    all.AddRange(See(desk2, W, 200, v2));
    var s = NewScene(new[] { 1, 5 }, 2);
    s.SetAreas(new List<SKRect> { new(0, 0, W, H), new(W, 200, W + W2, 200 + H2) }, W + W2, 200 + H2);
    s.SetAnchors(all, null, null);
    using var big = new SKBitmap(W + W2, 200 + H2);
    using (var c = new SKCanvas(big))
    {
        c.Clear(SKColors.Black);
        c.DrawBitmap(desk, 0, 0);
        c.DrawBitmap(desk2, W, 200);
    }
    int n = 0, crossings = 0;
    var side = s.World.Spiders.Select(sp => sp.X < W).ToArray();
    Run(s, 120, i =>
    {
        if (i % 1200 == 0) Frame(big, s, $"dual_{n++:00}");
        for (int k = 0; k < side.Length; k++)
        {
            bool now = s.World.Spiders[k].X < W;
            if (now != side[k]) { crossings++; side[k] = now; }
        }
    });
    Console.WriteLine($"Monitorwechsel in 120 s: {crossings}");
    // Teil-Neuzeichnen pro Monitor
    using var l1 = new SKBitmap(W, H);
    using var l2 = new SKBitmap(W2, H2);
    using var c1 = new SKCanvas(l1);
    using var c2 = new SKCanvas(l2);
    double area = 0;
    int frames = 0;
    Run(s, 5, _ =>
    {
        var d1 = s.Render(c1, new SKRect(0, 0, W, H), 0, frames > 0);
        var d2 = s.Render(c2, new SKRect(W, 200, W + W2, 200 + H2), 1, frames > 0);
        area += d1.Width * d1.Height + d2.Width * d2.Height;
        frames++;
    });
    Console.WriteLine($"Teilneuzeichnen (2 Monitore): {area / frames / (W * H + W2 * H2) * 100:0.0}% der Fläche pro Bild");
}

// 5) Vorschauen
foreach (var k in SpiderKind.All)
{
    using var p = Scene.Preview(k, 184, 2f);
    Save(p, $"preview_{k.Id}");
}
using (var p = Scene.Preview(SpiderKind.All[0], 184, 2f, glitchSkin: true)) Save(p, "preview_glitch");
using (var ic = Scene.Preview(SpiderKind.All[0], 256, 2.8f)) Save(ic, "icon_256");
Console.WriteLine("fertig: " + Path.GetFullPath(outDir));
