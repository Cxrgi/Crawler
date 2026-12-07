using System.Diagnostics;
using Crawler.Brain;

// Aufruf: tok <gguf> <text>        → Token-IDs
//         gen <gguf> <system> <user> [greedy]
var mode = args[0];
if (mode == "see")
{
    // see <modell> <augen> <bild.png> <größe 896|448> <token pro Seite 16|8> <frage>
    using var gm = new Gguf(args[1]);
    var lm = new Model(gm, 768, Environment.ProcessorCount);
    lm.RepeatPenalty = 1f;
    var sw = Stopwatch.StartNew();
    using var eyes = new Eyes(new Gguf(args[2]), lm.Pool);
    Console.WriteLine($"Augen geladen in {sw.Elapsed.TotalSeconds:0.0}s: {eyes.Info}");
    int size = int.Parse(args[4]), per = int.Parse(args[5]);
    using var src = SkiaSharp.SKBitmap.Decode(args[3]);
    using var img = src.Resize(new SkiaSharp.SKImageInfo(size, size), new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear));
    var rgb = new byte[size * size * 3];
    for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var c = img.GetPixel(x, y);
            int o = (y * size + x) * 3;
            rgb[o] = c.Red; rgb[o + 1] = c.Green; rgb[o + 2] = c.Blue;
        }
    sw.Restart();
    var emb = eyes.Encode(rgb, size, per, out int nTok);
    double tEnc = sw.Elapsed.TotalSeconds;
    sw.Restart();
    var answer = lm.GenerateWithImage("<start_of_turn>user\n<start_of_image>", emb, "<end_of_image>\n" + args[6] + "<end_of_turn>\n<start_of_turn>model\n", 60, 0);
    Console.WriteLine($"Bild {size}px → {nTok} Token: Augen {tEnc:0.0}s (Matrizen {Eyes.LastMatMul:0.0}s, Aufmerksamkeit {Eyes.LastAttention:0.0}s), Sprachmodell {sw.Elapsed.TotalSeconds:0.0}s\n{answer}");
    return;
}
if (mode == "look")
{
    // look <modell> <augen> <app> <fenstertitel> <bild.png>... : echte Thinker-Pipeline mit Bildschirmfoto
    var mf = args[1]; var ef = args[2];
    using var th = new Thinker(Crawler.Core.AiContext.System, () => (mf, 0L, new FileInfo(mf).Length), () => (ef, 0L, new FileInfo(ef).Length));
    var sw0 = Stopwatch.StartNew();
    while (!th.CanSee && !th.EyesStatus.StartsWith("Fehler") && !th.EyesStatus.StartsWith("kein")) Thread.Sleep(200);
    Console.WriteLine($"{th.Status} · Augen: {th.EyesStatus} ({sw0.Elapsed.TotalSeconds:0}s)");
    var scene = new Crawler.Core.Scene(1f);
    scene.SetSize(1920, 1080);
    scene.SetLook(100, 100, true, true, false, true);
    scene.SetActive(new[] { 5 });
    var sp = scene.World.Spiders[0];
    var done = new AutoResetEvent(false);
    string got = null;
    th.Done += (tag, text) => { got = text; done.Set(); };
    for (int i = 5; i < args.Length; i++)
    {
        scene.SetAppInfo(args[3], 12, 0, args[4]);
        using var src = SkiaSharp.SKBitmap.Decode(args[i]);
        int n = Thinker.ImageSize;
        using var img = src.Resize(new SkiaSharp.SKImageInfo(n, n), new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear));
        var rgb = new byte[n * n * 3];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var c = img.GetPixel(x, y);
                int o = (y * n + x) * 3;
                rgb[o] = c.Red; rgb[o + 1] = c.Green; rgb[o + 2] = c.Blue;
            }
        for (int k = 0; k < 3; k++)
        {
            var ticket = new Crawler.Core.AiTicket(sp, k, false, sp.AiRecent.ToArray(), true);
            var brief = Crawler.Core.AiContext.Build(sp, "look", null, scene.World);
            if (i == 5 && k == 0) Console.WriteLine("---- Steckbrief ----\n" + brief + "\n----");
            var sw = Stopwatch.StartNew();
            th.Request(ticket, brief, raw => Crawler.Core.AiContext.Accept(raw, ticket), () => rgb);
            done.WaitOne();
            Console.WriteLine($"[{Path.GetFileName(args[i])} {sw.Elapsed.TotalSeconds:0}s] gesehen: {th.LastSeen}\n   → {got ?? "(verworfen)"}");
            if (got != null) sp.AiRecent.Add(got);
        }
    }
    return;
}
if (mode == "session")
{
    // simulierte Sitzung mit echtem App-Code (Kontext, Themen, Filter) und eingebautem Modell
    var where = Thinker.FindAppended(args[1]);
    using var th = new Thinker(Crawler.Core.AiContext.System, () => where);
    while (!th.Ready) Thread.Sleep(200);
    var scene = new Crawler.Core.Scene(1f);
    scene.SetSize(1920, 1080);
    scene.SetLook(100, 100, true, true, false, true);
    scene.SetActive(new[] { 5 });
    var sp = scene.World.Spiders[0];
    var rnd = new Random(5);
    var apps = new[] { ("chrome", "Spinnen im Alltag – Wikipedia"), ("chrome", "Lo-Fi Beats zum Lernen - YouTube"), ("discord", "#allgemein | Zockerbude"),
        ("code", "main.py – projekt"), ("winword", "Bewerbung_Anschreiben.docx"), ("steam", "Steam – Bibliothek"), ("spotify", "Spotify – Daily Mix 2"),
        ("explorer", "Downloads"), ("excel", "Haushaltsbuch 2026.xlsx"), ("javaw", "Minecraft 1.22") };
    var evs = new[] { "idle", "idle", "idle", "idle", "idle", "idle", "pet", "caught", "scared", "monitor", "typing", "ride", "leap", "notify" };
    var food = new System.Text.RegularExpressions.Regex("(hunger|hungrig|essen|fress|fliege|snack|futter|lecker|popcorn|schmeck|pizza|magen|käse|mücke)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    int nFood = 0, n = 0, fallback = 0;
    var done = new ManualResetEvent(false);
    string answer = null;
    th.Done += (_, t) => { answer = t; done.Set(); };
    for (int i = 0; i < 24; i++)
    {
        var (app, title) = apps[rnd.Next(apps.Length)];
        scene.SetAppInfo(app, rnd.Next(1, 180), 20, title);
        scene.SetWords(title.Split(' ', '–', '-', '|').Where(w => w.Length > 2).Select((w, k) => new Crawler.Core.SeenWord(new SkiaSharp.SKRect(sp.X + 20 * k, sp.Y, sp.X + 20 * k + 15, sp.Y + 10), w)).ToList());
        sp.Energy = rnd.Next(20, 95); sp.Hunger = rnd.Next(25, 90); sp.Curiosity = rnd.Next(20, 90);
        var ev = evs[rnd.Next(evs.Length)];
        var ticket = new Crawler.Core.AiTicket(sp, i, Crawler.Core.AiContext.FoodAllowed(sp, ev), sp.AiRecent.ToArray());
        var text = Crawler.Core.AiContext.Build(sp, ev, null, scene.World);
        done.Reset();
        th.Request(ticket, text, raw => Crawler.Core.AiContext.Accept(raw, ticket));
        done.WaitOne(120000);
        n++;
        if (answer == null) fallback++;
        else
        {
            sp.AiRecent.Add(answer);
            if (food.IsMatch(answer)) nFood++;
        }
        Console.WriteLine($"{(answer != null && food.IsMatch(answer) ? "🍔" : "  ")} [{th.LastSeconds,4:0.0}s] {app,-8} H{sp.Hunger,2:0} {ev,-8} → {answer ?? "(fester Spruch)"}");
    }
    Console.WriteLine($"Essen: {nFood}/{n}, feste Sprüche statt KI: {fallback}");
    return;
}
if (mode == "bench")
{
    using var gb = new Gguf(args[1]);
    var t = gb.Tensors["blk.0.ffn_up.weight"];
    int inDim = (int)t.Dims[0], rows = 2000, B = 64, nb = inDim / 256;
    long rowBytes = Quant.RowBytes(t.Type, inDim);
    var rnd = new Random(1);
    var x = new float[B * inDim];
    for (int i = 0; i < x.Length; i++) x[i] = (float)(rnd.NextDouble() * 2 - 1);
    var xd = new float[B * nb];
    var xq = new sbyte[B * inDim];
    var uq = new sbyte[inDim];
    var us = new short[inDim / 2];
    var ud = new float[nb];
    var tmp = new float[inDim];
    unsafe
    {
        fixed (float* xp = x, xdp = xd, udp = ud, tp = tmp)
        fixed (sbyte* xqp = xq, uqp = uq)
        fixed (short* usp = us)
        {
            for (int b = 0; b < B; b++) Kernels.QuantizeQ8K(xp + b * inDim, inDim, xdp + b * nb, xqp + b * inDim);
            double s1 = 0, s2 = 0, s3 = 0;
            var sw = Stopwatch.StartNew();
            for (int r = 0; r < rows; r++)
                for (int b = 0; b < B; b++) s1 += Kernels.DotQ3K(t.Data + r * rowBytes, xdp + b * nb, xqp + b * inDim, nb);
            double t1 = sw.Elapsed.TotalSeconds; sw.Restart();
            for (int r = 0; r < rows; r++)
            {
                Kernels.UnpackQ3K(t.Data + r * rowBytes, nb, uqp, usp, udp);
                for (int b = 0; b < B; b++) s2 += Kernels.DotUnpacked(uqp, usp, udp, xdp + b * nb, xqp + b * inDim, nb);
            }
            double t2 = sw.Elapsed.TotalSeconds; sw.Restart();
            float* o4 = stackalloc float[4];
            double s4 = 0;
            for (int r = 0; r < rows; r++)
            {
                Kernels.UnpackQ3K(t.Data + r * rowBytes, nb, uqp, usp, udp);
                for (int b = 0; b < B; b += 4)
                {
                    Kernels.DotUnpacked4(uqp, usp, udp, xdp + b * nb, xqp + b * inDim, inDim, nb, nb, o4);
                    s4 += o4[0] + o4[1] + o4[2] + o4[3];
                }
            }
            double t4 = sw.Elapsed.TotalSeconds; sw.Restart();
            Console.WriteLine($"4er-Kachel {(double)rows * B * inDim / t4 / 1e9:0.0} GMAC/s, Summe {s4:0}");
            for (int r = 0; r < 200; r++)
            {
                Quant.Row(t.Type, t.Data + r * rowBytes, tp, inDim);
                for (int b = 0; b < B; b++) s3 += Quant.Dot(tp, xp + b * inDim, inDim);
            }
            double t3 = sw.Elapsed.TotalSeconds * 10;
            double mac = (double)rows * B * inDim;
            Console.WriteLine($"Avx2={System.Runtime.Intrinsics.X86.Avx2.IsSupported} DotQ3K {mac / t1 / 1e9:0.0} GMAC/s, entpackt {mac / t2 / 1e9:0.0} GMAC/s, float {mac / t3 / 1e9:0.0} GMAC/s; Summen {s1:0} {s2:0} {s3 * 10:0}");
        }
    }
    return;
}
if (mode == "embedded")
{
    // EXE mit angehängtem Modell testen
    var where = Thinker.FindAppended(args[1]);
    Console.WriteLine(where == null ? "kein Modell angehängt" : $"Modell bei {where.Value.Item2}, {where.Value.Item3 / 1e9:0.00} GB");
    using var th = new Thinker(Crawler.Core.AiContext.System, () => where);
    var done = new ManualResetEvent(false);
    string answer = null;
    th.Done += (_, t) => { answer = t; done.Set(); };
    var sw0 = Stopwatch.StartNew();
    while (!th.Ready && sw0.Elapsed.TotalSeconds < 120) Thread.Sleep(200);
    Console.WriteLine($"Status: {th.Status}");
    foreach (var user in args.Skip(2))
    {
        done.Reset();
        th.Request(null, user);
        done.WaitOne(60000);
        Console.WriteLine($"[{th.LastSeconds:0.0}s] {Crawler.Core.AiContext.Clean(answer)}   (roh: {answer?.Trim()})");
        if (Model.Profile)
        {
            lock (Model.Times)
            {
                Console.WriteLine("   " + string.Join(" | ", Model.Times.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value / 1000:0.0}s")));
                Model.Times.Clear();
            }
        }
    }
    return;
}
using var g = new Gguf(args[1]);
var model = new Model(g, 768, Environment.ProcessorCount);
Console.WriteLine(model.Info);
if (mode == "tok")
{
    Console.WriteLine(string.Join(" ", model.Tok.Encode(args[2])));
    return;
}
var prompt = model.Chat(args[2], args[3]);
bool greedy = args.Length > 4 && args[4] == "greedy";
if (greedy) model.RepeatPenalty = 1f;
for (int run = 0; run < 2; run++)
{
    var sw = Stopwatch.StartNew();
    var text = model.Generate(prompt, 40, greedy ? 0 : 0.8f, 0.9f, new Random(1));
    Console.WriteLine($"[{sw.Elapsed.TotalSeconds:0.0}s] {text}");
}
