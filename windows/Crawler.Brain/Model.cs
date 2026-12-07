using System.Text;

namespace Crawler.Brain;

/// <summary>
/// Kleines Sprachmodell, komplett in C# gerechnet (kein llama.cpp, keine nativen Bibliotheken).
/// Unterstützt Llama-artige Modelle (llama, qwen2, qwen3) und Gemma 3. Die Gewichte bleiben komprimiert in der
/// eingeblendeten Datei und werden zeilenweise beim Rechnen entpackt.
/// </summary>
public sealed unsafe class Model : IDisposable
{
    sealed class Layer
    {
        public Gguf.Tensor AttnNorm, Wq, Wk, Wv, Wo, Bq, Bk, Bv, QNorm, KNorm, FfnNorm, Gate, Up, Down, PostAttnNorm, PostFfnNorm;
        public float RopeBase, RopeScale = 1f;
    }

    public readonly Gguf G;
    public readonly Tokenizer Tok;
    public readonly string Arch;
    public int Dim => dim;
    readonly int nLayer, dim, nHead, nKv, headDim, ffn, vocab;
    public readonly int Ctx;
    readonly float eps, ropeBase;
    readonly bool neox, gemma;
    readonly float embScale = 1f;
    public float RepeatPenalty = 1.15f;
    readonly float[] freqFactors;
    readonly Gguf.Tensor tokEmb, outNorm, output;
    readonly Layer[] layers;
    readonly float[][] kCache, vCache;
    readonly List<int> cached = new();
    readonly int threads;
    readonly Pool pool;
    public Pool Pool => pool;
    public string Info { get; }

    public Model(Gguf g, int ctx = 768, int threads = 0)
    {
        G = g;
        Arch = g.MetaStr("general.architecture");
        if (Arch is not ("llama" or "qwen2" or "qwen3" or "gemma3")) throw new NotSupportedException("Architektur " + Arch);
        Tok = new Tokenizer(g);
        nLayer = g.Arch("block_count", 0);
        dim = g.Arch("embedding_length", 0);
        nHead = g.Arch("attention.head_count", 0);
        nKv = g.Arch("attention.head_count_kv", nHead);
        headDim = g.Arch("attention.key_length", dim / nHead);
        ffn = g.Arch("feed_forward_length", 0);
        eps = g.ArchF("attention.layer_norm_rms_epsilon", 1e-6f);
        ropeBase = g.ArchF("rope.freq_base", 10000f);
        gemma = Arch == "gemma3";
        neox = Arch is "qwen2" or "qwen3" or "gemma3";
        if (gemma) embScale = MathF.Sqrt(dim);
        float globalScale = g.MetaStr(Arch + ".rope.scaling.type") == "linear" ? 1f / g.ArchF("rope.scaling.factor", 1f) : 1f;
        Ctx = Math.Min(ctx, g.Arch("context_length", ctx));
        tokEmb = g.Tensors["token_embd.weight"];
        vocab = (int)tokEmb.Dims[1];
        outNorm = g.Tensors["output_norm.weight"];
        output = g.Tensors.TryGetValue("output.weight", out var o) ? o : tokEmb;
        if (g.Tensors.TryGetValue("rope_freqs.weight", out var rf))
        {
            freqFactors = new float[rf.Elements];
            fixed (float* f = freqFactors) Quant.Row(rf.Type, rf.Data, f, freqFactors.Length);
        }
        layers = new Layer[nLayer];
        for (int i = 0; i < nLayer; i++)
        {
            Gguf.Tensor T(string n) => g.Tensors.TryGetValue($"blk.{i}.{n}.weight", out var t) ? t : null;
            Gguf.Tensor B(string n) => g.Tensors.TryGetValue($"blk.{i}.{n}.bias", out var t) ? t : null;
            layers[i] = new Layer
            {
                AttnNorm = T("attn_norm"), Wq = T("attn_q"), Wk = T("attn_k"), Wv = T("attn_v"), Wo = T("attn_output"),
                Bq = B("attn_q"), Bk = B("attn_k"), Bv = B("attn_v"),
                QNorm = T("attn_q_norm"), KNorm = T("attn_k_norm"),
                FfnNorm = T("ffn_norm"), Gate = T("ffn_gate"), Up = T("ffn_up"), Down = T("ffn_down"),
                PostAttnNorm = T("post_attention_norm"), PostFfnNorm = T("post_ffw_norm"),
                RopeBase = ropeBase,
            };
            if (gemma && (i + 1) % 6 != 0)
            {
                // Gemma 3: 5 lokale Schichten (Fenster, eigene RoPE-Basis), dann 1 globale
                layers[i].RopeBase = g.ArchF("rope.local.freq_base", 10000f);
            }
            else if (gemma) layers[i].RopeScale = globalScale;
        }
        kCache = new float[nLayer][];
        vCache = new float[nLayer][];
        for (int i = 0; i < nLayer; i++)
        {
            kCache[i] = new float[Ctx * nKv * headDim];
            vCache[i] = new float[Ctx * nKv * headDim];
        }
        this.threads = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount / 2);
        pool = new Pool(this.threads);
        Info = $"{g.MetaStr("general.name")} ({Arch}, {nLayer} Schichten, {dim} breit, {output.Type})";
    }

    // ------------------------------------------------------------ Bausteine
    void Parallel_(int n, Action<int, int> body) => pool.Run(n, body);

    public static readonly bool Profile = Environment.GetEnvironmentVariable("CRAWLER_PROFILE") == "1";
    public static readonly Dictionary<string, double> Times = new();
    static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    double mark;
    void Lap(string what)
    {
        if (!Profile) return;
        double now = clock.Elapsed.TotalMilliseconds;
        lock (Times) Times[what] = Times.GetValueOrDefault(what) + now - mark;
        mark = now;
    }

    /// <summary>y[B,out] = x[B,in] · Wᵀ</summary>
    void MatMul(Gguf.Tensor w, float[] x, float[] y, int batch, int inDim, int outDim)
    {
        if (Kernels.Supports(w.Type) && inDim % 256 == 0)
        {
            MatMulInt(w, x, y, batch, inDim, outDim);
            return;
        }
        long rowBytes = Quant.RowBytes(w.Type, inDim);
        var type = w.Type;
        IntPtr data = (IntPtr)w.Data;
        Parallel_(outDim, (r0, r1) =>
        {
            var tmp = new float[inDim];
            fixed (float* t = tmp, xp = x, yp = y)
            {
                byte* row = (byte*)data + r0 * rowBytes;
                for (int r = r0; r < r1; r++, row += rowBytes)
                {
                    Quant.Row(type, row, t, inDim);
                    for (int b = 0; b < batch; b++) yp[b * outDim + r] = Quant.Dot(t, xp + b * inDim, inDim);
                }
            }
        });
    }

    /// <summary>Schneller Weg: Eingabe auf 8 Bit, Ganzzahl-Skalarprodukt auf den gepackten Gewichten.</summary>
    void MatMulInt(Gguf.Tensor w, float[] x, float[] y, int batch, int inDim, int outDim)
    {
        int nb = inDim / 256;
        var xd = new float[batch * nb];
        var xq = new sbyte[batch * inDim];
        fixed (float* xp = x, xdp = xd)
        fixed (sbyte* xqp = xq)
            for (int b = 0; b < batch; b++) Kernels.QuantizeQ8K(xp + b * inDim, inDim, xdp + b * nb, xqp + b * inDim);
        long rowBytes = Quant.RowBytes(w.Type, inDim);
        bool q3 = w.Type == Gguf.T.Q3_K;
        IntPtr data = (IntPtr)w.Data;
        bool unpack = q3 && batch >= 4;
        Parallel_(outDim, (r0, r1) =>
        {
            var uq = unpack ? new sbyte[inDim] : null;
            var us = unpack ? new short[inDim / 2] : null;
            var ud = unpack ? new float[nb] : null;
            fixed (float* xdp = xd, yp = y, udp = ud)
            fixed (sbyte* xqp = xq, uqp = uq)
            fixed (short* usp = us)
            {
                byte* row = (byte*)data + r0 * rowBytes;
                if (unpack)
                {
                    // viele Eingaben: Zeile einmal entpacken, dann nur noch multiplizieren
                    for (int r = r0; r < r1; r++, row += rowBytes)
                    {
                        Kernels.UnpackQ3K(row, nb, uqp, usp, udp);
                        float* o4 = stackalloc float[4];
                        int b = 0;
                        for (; b + 4 <= batch; b += 4)
                        {
                            Kernels.DotUnpacked4(uqp, usp, udp, xdp + b * nb, xqp + b * inDim, inDim, nb, nb, o4);
                            for (int k = 0; k < 4; k++) yp[(b + k) * outDim + r] = o4[k];
                        }
                        for (; b < batch; b++)
                            yp[b * outDim + r] = Kernels.DotUnpacked(uqp, usp, udp, xdp + b * nb, xqp + b * inDim, nb);
                    }
                    return;
                }
                for (int r = r0; r < r1; r++, row += rowBytes)
                    for (int b = 0; b < batch; b++)
                        yp[b * outDim + r] = q3
                            ? Kernels.DotQ3K(row, xdp + b * nb, xqp + b * inDim, nb)
                            : Kernels.DotQ6K(row, xdp + b * nb, xqp + b * inDim, nb);
            }
        });
    }

    void RmsNorm(float[] x, float[] y, Gguf.Tensor w, int batch, int n, int stride, int offset = 0)
    {
        var wt = new float[n];
        fixed (float* wp = wt) Quant.Row(w.Type, w.Data, wp, n);
        for (int b = 0; b < batch; b++)
        {
            int o = b * stride + offset;
            double ss = 0;
            for (int i = 0; i < n; i++) ss += x[o + i] * x[o + i];
            float s = 1f / MathF.Sqrt((float)(ss / n) + eps);
            for (int i = 0; i < n; i++) y[o + i] = x[o + i] * s * wt[i];
        }
    }

    void Rope(float[] v, int batch, int heads, int startPos, float baseFreq, float posScale)
    {
        int half = headDim / 2;
        for (int b = 0; b < batch; b++)
        {
            double pos = (startPos + b) * (double)posScale;
            for (int i = 0; i < half; i++)
            {
                double freq = Math.Pow(baseFreq, -2.0 * i / headDim);
                if (freqFactors != null && i < freqFactors.Length) freq /= freqFactors[i];
                double ang = pos * freq;
                float c = (float)Math.Cos(ang), s = (float)Math.Sin(ang);
                for (int h = 0; h < heads; h++)
                {
                    int o = (b * heads + h) * headDim;
                    int i0 = neox ? o + i : o + 2 * i, i1 = neox ? o + i + half : o + 2 * i + 1;
                    float x0 = v[i0], x1 = v[i1];
                    v[i0] = x0 * c - x1 * s;
                    v[i1] = x0 * s + x1 * c;
                }
            }
        }
    }

    static void AddBias(float[] x, Gguf.Tensor bias, int batch, int n)
    {
        if (bias == null) return;
        var bt = new float[n];
        fixed (float* bp = bt) Quant.Row(bias.Type, bias.Data, bp, n);
        for (int b = 0; b < batch; b++)
            for (int i = 0; i < n; i++) x[b * n + i] += bt[i];
    }

    // ------------------------------------------------------------ Vorwärtslauf
    /// <summary>Verarbeitet Token ab Position startPos und liefert die Logits des letzten.</summary>
    float[] Forward(IReadOnlyList<int> toks, int startPos, float[] embeds = null, bool bidirectional = false)
    {
        int B = embeds != null ? embeds.Length / dim : toks.Count;
        int qDim = nHead * headDim, kvDim = nKv * headDim;
        var x = new float[B * dim];
        var xn = new float[B * dim];
        if (embeds != null) Array.Copy(embeds, x, x.Length); // Bild-Token: schon fertig, nicht skalieren
        else
        {
            fixed (float* xp = x)
                for (int b = 0; b < B; b++)
                    Quant.Row(tokEmb.Type, tokEmb.Data + toks[b] * Quant.RowBytes(tokEmb.Type, dim), xp + b * dim, dim);
            if (embScale != 1f)
                for (int i = 0; i < B * dim; i++) x[i] *= embScale;
        }
        var q = new float[B * qDim];
        var k = new float[B * kvDim];
        var v = new float[B * kvDim];
        var att = new float[B * qDim];
        var tmp = new float[B * dim];
        var g = new float[B * ffn];
        var u = new float[B * ffn];
        float scale = 1f / MathF.Sqrt(headDim);
        int group = nHead / nKv;

        Lap("embed");
        for (int l = 0; l < nLayer; l++)
        {
            var L = layers[l];
            RmsNorm(x, xn, L.AttnNorm, B, dim, dim);
            Lap("norm");
            MatMul(L.Wq, xn, q, B, dim, qDim);
            MatMul(L.Wk, xn, k, B, dim, kvDim);
            MatMul(L.Wv, xn, v, B, dim, kvDim);
            Lap(B > 1 ? "qkv-batch" : "qkv-1");
            AddBias(q, L.Bq, B, qDim);
            AddBias(k, L.Bk, B, kvDim);
            AddBias(v, L.Bv, B, kvDim);
            if (L.QNorm != null)
                for (int h = 0; h < B * nHead; h++) RmsNorm(q, q, L.QNorm, 1, headDim, 0, h * headDim);
            if (L.KNorm != null)
                for (int h = 0; h < B * nKv; h++) RmsNorm(k, k, L.KNorm, 1, headDim, 0, h * headDim);
            Rope(q, B, nHead, startPos, L.RopeBase, L.RopeScale);
            Rope(k, B, nKv, startPos, L.RopeBase, L.RopeScale);
            Lap("qknorm-rope");
            var kc = kCache[l];
            var vc = vCache[l];
            Array.Copy(k, 0, kc, startPos * kvDim, B * kvDim);
            Array.Copy(v, 0, vc, startPos * kvDim, B * kvDim);

            // Aufmerksamkeit (kausal), parallel über Token×Köpfe
            Parallel_(B * nHead, (a0, a1) =>
            {
                var scores = new float[startPos + B];
                fixed (float* qp = q, kp = kc, vp = vc, ap = att)
                {
                    for (int idx = a0; idx < a1; idx++)
                    {
                        int b = idx / nHead, h = idx % nHead, kvh = h / group;
                        int n = bidirectional ? startPos + B : startPos + b + 1;
                        float* qh = qp + (b * nHead + h) * headDim;
                        float max = float.MinValue;
                        for (int t = 0; t < n; t++)
                        {
                            float s = Quant.Dot(qh, kp + (t * nKv + kvh) * headDim, headDim) * scale;
                            scores[t] = s;
                            if (s > max) max = s;
                        }
                        float sum = 0;
                        for (int t = 0; t < n; t++)
                        {
                            scores[t] = MathF.Exp(scores[t] - max);
                            sum += scores[t];
                        }
                        float* outp = ap + (b * nHead + h) * headDim;
                        int W = System.Numerics.Vector<float>.Count;
                        for (int d = 0; d < headDim; d++) outp[d] = 0;
                        float inv = 1f / sum;
                        for (int t = 0; t < n; t++)
                        {
                            var pv = new System.Numerics.Vector<float>(scores[t] * inv);
                            float* vt = vp + (t * nKv + kvh) * headDim;
                            for (int d = 0; d < headDim; d += W)
                            {
                                var o = System.Runtime.CompilerServices.Unsafe.Read<System.Numerics.Vector<float>>(outp + d);
                                var v = System.Runtime.CompilerServices.Unsafe.Read<System.Numerics.Vector<float>>(vt + d);
                                System.Runtime.CompilerServices.Unsafe.Write(outp + d, o + pv * v);
                            }
                        }
                    }
                }
            });
            Lap("attention");
            MatMul(L.Wo, att, tmp, B, qDim, dim);
            Lap(B > 1 ? "wo-batch" : "wo-1");
            if (L.PostAttnNorm != null) RmsNorm(tmp, tmp, L.PostAttnNorm, B, dim, dim);
            for (int i = 0; i < B * dim; i++) x[i] += tmp[i];

            // Feed-Forward (SwiGLU)
            RmsNorm(x, xn, L.FfnNorm, B, dim, dim);
            MatMul(L.Gate, xn, g, B, dim, ffn);
            MatMul(L.Up, xn, u, B, dim, ffn);
            if (gemma)
                for (int i = 0; i < B * ffn; i++)
                {
                    float a = g[i];
                    g[i] = 0.5f * a * (1f + MathF.Tanh(0.7978845608f * (a + 0.044715f * a * a * a))) * u[i];
                }
            else
                for (int i = 0; i < B * ffn; i++)
                {
                    float a = g[i];
                    g[i] = a / (1f + MathF.Exp(-a)) * u[i];
                }
            Lap(B > 1 ? "ffn-up-batch" : "ffn-up-1");
            MatMul(L.Down, g, tmp, B, ffn, dim);
            Lap(B > 1 ? "ffn-down-batch" : "ffn-down-1");
            if (L.PostFfnNorm != null) RmsNorm(tmp, tmp, L.PostFfnNorm, B, dim, dim);
            for (int i = 0; i < B * dim; i++) x[i] += tmp[i];
        }
        // nur das letzte Token braucht Logits
        var last = new float[dim];
        Array.Copy(x, (B - 1) * dim, last, 0, dim);
        RmsNorm(last, last, outNorm, 1, dim, dim);
        var logits = new float[vocab];
        Lap("misc");
        MatMul(output, last, logits, 1, dim, vocab);
        Lap("logits");
        return logits;
    }

    // ------------------------------------------------------------ Erzeugen
    /// <summary>Formatiert System- und Nutzertext im Chatformat des Modells.</summary>
    public string Chat(string system, string user) => Arch switch
    {
        "llama" => $"<|start_header_id|>system<|end_header_id|>\n\n{system}<|eot_id|><|start_header_id|>user<|end_header_id|>\n\n{user}<|eot_id|><|start_header_id|>assistant<|end_header_id|>\n\n",
        "gemma3" => $"<start_of_turn>user\n{system}\n\n{user}<end_of_turn>\n<start_of_turn>model\n",
        "qwen3" => $"<|im_start|>system\n{system}<|im_end|>\n<|im_start|>user\n{user}<|im_end|>\n<|im_start|>assistant\n<think>\n\n</think>\n\n",
        _ => $"<|im_start|>system\n{system}<|im_end|>\n<|im_start|>user\n{user}<|im_end|>\n<|im_start|>assistant\n",
    };

    /// <summary>
    /// Erzeugt Text. Bereits verarbeitete gleiche Anfangsstücke (z.B. der feste Systemtext) werden
    /// aus dem Zwischenspeicher wiederverwendet.
    /// </summary>
    public string Generate(string prompt, int maxTokens = 40, float temperature = 0.8f, float topP = 0.9f,
                           Random rnd = null, Func<bool> cancel = null, Func<string, bool> stopAt = null)
    {
        rnd ??= new Random();
        var toks = Tok.Encode(prompt);
        if (toks.Count + maxTokens >= Ctx) toks = toks.Skip(toks.Count + maxTokens - Ctx + 1).ToList();
        float[] logits = Feed(toks, cancel);
        if (logits == null) return null;
        return Continue(logits, maxTokens, temperature, topP, rnd, cancel, stopAt);
    }

    /// <summary>
    /// Wie Generate, aber mit einem Bild zwischen zwei Textstücken:
    /// before + [Bild-Token] + after. Gemma 3: before endet auf &lt;start_of_image&gt;.
    /// </summary>
    public string GenerateWithImage(string before, float[] image, string after, int maxTokens = 40, float temperature = 0.8f,
                                    float topP = 0.9f, Random rnd = null, Func<bool> cancel = null, Func<string, bool> stopAt = null)
    {
        rnd ??= new Random();
        var t1 = Tok.Encode(before);
        int nImg = image.Length / dim;
        var t2 = Tok.Encode(after, addBos: false);
        if (t1.Count + nImg + t2.Count + maxTokens >= Ctx) throw new InvalidOperationException("Kontext zu klein für das Bild");
        if (Feed(t1, cancel) == null) return null;
        // Bild-Token gemeinsam verarbeiten, untereinander in beide Richtungen sichtbar
        Forward(Array.Empty<int>(), cached.Count, image, bidirectional: true);
        for (int i = 0; i < nImg; i++) cached.Add(-1); // nie wiederverwenden
        float[] logits = null;
        for (int i = 0; i < t2.Count; i += 64)
        {
            if (cancel?.Invoke() == true) return null;
            var part = t2.GetRange(i, Math.Min(64, t2.Count - i));
            logits = Forward(part, cached.Count);
            cached.AddRange(part);
        }
        PromptEnd = cached.Count;
        return Continue(logits, maxTokens, temperature, topP, rnd, cancel, stopAt);
    }

    /// <summary>Wo bei GenerateWithImage die Antwort begann (zum Weiterreden mit Extend).</summary>
    public int PromptEnd { get; private set; }

    /// <summary>Stand des Zwischenspeichers (für Extend).</summary>
    public int Mark => cached.Count;

    /// <summary>
    /// Setzt das Gespräch ab Stand <paramref name="mark"/> mit weiterem Text fort (ohne BOS) und erzeugt
    /// dann Text. Was ab mark schon gleich verarbeitet wurde, wird wiederverwendet.
    /// </summary>
    public string Extend(int mark, string text, int maxTokens = 40, float temperature = 0.8f, float topP = 0.9f,
                         Random rnd = null, Func<bool> cancel = null, Func<string, bool> stopAt = null)
    {
        rnd ??= new Random();
        var toks = Tok.Encode(text, addBos: false);
        if (mark > cached.Count) throw new InvalidOperationException("Stand nicht mehr im Zwischenspeicher");
        if (mark + toks.Count + maxTokens >= Ctx) throw new InvalidOperationException("Kontext zu klein");
        int common = 0;
        while (mark + common < cached.Count && common < toks.Count - 1 && cached[mark + common] == toks[common]) common++;
        cached.RemoveRange(mark + common, cached.Count - mark - common);
        float[] logits = null;
        for (int i = common; i < toks.Count; i += 64)
        {
            if (cancel?.Invoke() == true) return null;
            var part = toks.GetRange(i, Math.Min(64, toks.Count - i));
            logits = Forward(part, cached.Count);
            cached.AddRange(part);
        }
        return Continue(logits, maxTokens, temperature, topP, rnd, cancel, stopAt);
    }

    /// <summary>Token einspeisen; gleicher Anfang wie beim letzten Mal wird wiederverwendet.</summary>
    float[] Feed(List<int> toks, Func<bool> cancel)
    {
        int common = 0;
        while (common < cached.Count && common < toks.Count - 1 && cached[common] == toks[common]) common++;
        cached.RemoveRange(common, cached.Count - common);
        float[] logits = null;
        for (int i = common; i < toks.Count; i += 64)
        {
            if (cancel?.Invoke() == true) return null;
            var part = toks.GetRange(i, Math.Min(64, toks.Count - i));
            logits = Forward(part, i);
            cached.AddRange(part);
        }
        return logits;
    }

    string Continue(float[] logits, int maxTokens, float temperature, float topP, Random rnd, Func<bool> cancel, Func<string, bool> stopAt)
    {
        var bytes = new List<byte>();
        var recent = new List<int>();
        for (int n = 0; n < maxTokens; n++)
        {
            if (cancel?.Invoke() == true) return null;
            int next = Sample(logits, temperature, topP, rnd, recent, RepeatPenalty);
            if (Tok.StopTokens.Contains(next)) break;
            bytes.AddRange(Tok.Bytes(next));
            recent.Add(next);
            if (stopAt != null && stopAt(Encoding.UTF8.GetString(bytes.ToArray()))) break;
            if (cached.Count >= Ctx - 1) break;
            logits = Forward(new[] { next }, cached.Count);
            cached.Add(next);
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    static int Sample(float[] logits, float temp, float topP, Random rnd, List<int> recent, float penalty)
    {
        // leichte Wiederholungsstrafe
        if (penalty != 1f)
            foreach (int t in recent.TakeLast(32).Distinct())
                logits[t] = logits[t] > 0 ? logits[t] / penalty : logits[t] * penalty;
        if (temp <= 0)
        {
            int best = 0;
            for (int i = 1; i < logits.Length; i++) if (logits[i] > logits[best]) best = i;
            return best;
        }
        // Top-k 40, dann Top-p
        const int K = 40;
        var idx = new int[K];
        var val = new float[K];
        int cnt = 0;
        for (int i = 0; i < logits.Length; i++)
        {
            float l = logits[i];
            if (cnt < K)
            {
                idx[cnt] = i;
                val[cnt++] = l;
                continue;
            }
            int min = 0;
            for (int j = 1; j < K; j++) if (val[j] < val[min]) min = j;
            if (l > val[min])
            {
                idx[min] = i;
                val[min] = l;
            }
        }
        Array.Sort(val, idx);
        Array.Reverse(val);
        Array.Reverse(idx);
        float max = val[0];
        var p = new double[cnt];
        double sum = 0;
        for (int i = 0; i < cnt; i++) sum += p[i] = Math.Exp((val[i] - max) / temp);
        double acc = 0;
        int cut = cnt;
        for (int i = 0; i < cnt; i++)
        {
            acc += p[i] / sum;
            if (acc >= topP)
            {
                cut = i + 1;
                break;
            }
        }
        double total = 0;
        for (int i = 0; i < cut; i++) total += p[i];
        double r = rnd.NextDouble() * total;
        for (int i = 0; i < cut; i++)
        {
            r -= p[i];
            if (r <= 0) return idx[i];
        }
        return idx[0];
    }

    public void Dispose()
    {
        pool.Dispose();
        G.Dispose();
    }
}
