using System.Diagnostics;
using Crawler.Brain;

// Aufruf: tok <gguf> <text>        → Token-IDs
//         gen <gguf> <system> <user> [greedy]
var mode = args[0];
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
