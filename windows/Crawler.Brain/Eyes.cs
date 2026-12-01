using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Crawler.Brain;

/// <summary>Gewichtsmatrix als int8 in 32er-Blöcken (eine Zeile pro Ausgabe), Länge auf 32 aufgefüllt.</summary>
public sealed unsafe class Q8Mat
{
    public readonly int Rows, K, Kp;
    public readonly sbyte[] Q;
    public readonly float[] D;

    Q8Mat(int rows, int k)
    {
        Rows = rows;
        K = k;
        Kp = (k + 31) / 32 * 32;
        Q = new sbyte[(long)rows * Kp];
        D = new float[(long)rows * Kp / 32];
    }

    /// <summary>Aus einem GGUF-Tensor (F16/F32). transposed = Tensor ist als [in][out] gespeichert.</summary>
    public static Q8Mat From(Gguf.Tensor t, bool transposed = false)
    {
        int ne0 = (int)t.Dims[0], ne1 = (int)t.Dims[1];
        int rows = transposed ? ne0 : ne1, k = transposed ? ne1 : ne0;
        var m = new Q8Mat(rows, k);
        var row = new float[m.Kp];
        fixed (float* rp = row)
        fixed (sbyte* q = m.Q)
        fixed (float* d = m.D)
        {
            for (int r = 0; r < rows; r++)
            {
                Array.Clear(row);
                for (int i = 0; i < k; i++)
                {
                    long idx = transposed ? (long)i * ne0 + r : (long)r * ne0 + i;
                    rp[i] = t.Type == Gguf.T.F16 ? (float)((Half*)t.Data)[idx] : ((float*)t.Data)[idx];
                }
                Kernels.QuantizeQ8(rp, m.Kp, d + (long)r * m.Kp / 32, q + (long)r * m.Kp);
            }
        }
        return m;
    }
}

/// <summary>
/// Die Augen: SigLIP-Bildkodierer von Gemma 3 (27 Schichten) plus Projektor. Macht aus einem
/// Bildschirmfoto Bild-Token für das Sprachmodell. Läuft wahlweise in voller Auflösung (896 px,
/// 256 Token) oder schneller in halber (448 px, Positionen gemittelt).
/// </summary>
public sealed unsafe class Eyes : IDisposable
{
    sealed class Layer
    {
        public float[] Ln1W, Ln1B, Ln2W, Ln2B, Qb, Kb, Vb, Ob, UpB, DownB;
        public Q8Mat Q, K, V, O, Up, Down;
    }

    readonly Gguf g;
    readonly int dim, ffn, heads, headDim, layers, patch, fullSize;
    readonly float eps;
    readonly float[] patchW, patchB, posEmb, postW, postB, softNorm;
    readonly Layer[] L;
    readonly Q8Mat proj;
    readonly Pool pool;
    public readonly int OutDim;
    public string Info { get; }

    public Eyes(Gguf g, Pool pool)
    {
        this.g = g;
        this.pool = pool;
        if (g.MetaStr("clip.projector_type") != "gemma3") throw new NotSupportedException("Nur Gemma-3-Augen");
        dim = g.MetaI("clip.vision.embedding_length", 1152);
        ffn = g.MetaI("clip.vision.feed_forward_length", 4304);
        heads = g.MetaI("clip.vision.attention.head_count", 16);
        layers = g.MetaI("clip.vision.block_count", 27);
        patch = g.MetaI("clip.vision.patch_size", 14);
        fullSize = g.MetaI("clip.vision.image_size", 896);
        eps = g.MetaF("clip.vision.attention.layer_norm_epsilon", 1e-6f);
        headDim = dim / heads;
        OutDim = g.MetaI("clip.vision.projection_dim", 2560);
        patchW = F("v.patch_embd.weight");
        patchB = F("v.patch_embd.bias");
        posEmb = F("v.position_embd.weight");
        postW = F("v.post_ln.weight");
        postB = F("v.post_ln.bias");
        softNorm = F("mm.soft_emb_norm.weight");
        proj = Q8Mat.From(g.Tensors["mm.input_projection.weight"], transposed: true);
        L = new Layer[layers];
        for (int i = 0; i < layers; i++)
        {
            string p = $"v.blk.{i}.";
            L[i] = new Layer
            {
                Ln1W = F(p + "ln1.weight"), Ln1B = F(p + "ln1.bias"), Ln2W = F(p + "ln2.weight"), Ln2B = F(p + "ln2.bias"),
                Qb = F(p + "attn_q.bias"), Kb = F(p + "attn_k.bias"), Vb = F(p + "attn_v.bias"), Ob = F(p + "attn_out.bias"),
                UpB = F(p + "ffn_up.bias"), DownB = F(p + "ffn_down.bias"),
                Q = Q8Mat.From(g.Tensors[p + "attn_q.weight"]), K = Q8Mat.From(g.Tensors[p + "attn_k.weight"]),
                V = Q8Mat.From(g.Tensors[p + "attn_v.weight"]), O = Q8Mat.From(g.Tensors[p + "attn_out.weight"]),
                Up = Q8Mat.From(g.Tensors[p + "ffn_up.weight"]), Down = Q8Mat.From(g.Tensors[p + "ffn_down.weight"]),
            };
        }
        Info = $"SigLIP {layers} Schichten, {dim} breit";
    }

    float[] F(string name)
    {
        var t = g.Tensors[name];
        var a = new float[t.Elements];
        fixed (float* p = a)
            for (long i = 0; i < a.Length; i++)
                p[i] = t.Type == Gguf.T.F16 ? (float)((Half*)t.Data)[i] : ((float*)t.Data)[i];
        return a;
    }

    /// <summary>
    /// Bild (RGB, 0..255, size×size, zeilenweise) → Bild-Token [n × OutDim].
    /// size = 896 (voll, 256 Token) oder 448 (halb). tokensPerSide = 16 (Standard) oder 8.
    /// </summary>
    public float[] Encode(byte[] rgb, int size, int tokensPerSide, out int nTokens, Func<bool> cancel = null)
    {
        nTokens = 0;
        int grid = size / patch;              // 64 oder 32
        int n = grid * grid;
        int full = fullSize / patch;          // 64
        // 1) Bildstücke einbetten (Faltung 14×14) + Position
        var x = new float[n * dim];
        int pk = 3 * patch * patch;
        IntPtr xpt;
        fixed (float* xp0 = x) xpt = (IntPtr)xp0;
        pool.Run(n, (a, b) =>
        {
            var vec = new float[pk];
            fixed (float* vp = vec, wp = patchW, xp = x)
                for (int pi = a; pi < b; pi++)
                {
                    int py = pi / grid, px = pi % grid;
                    for (int c = 0; c < 3; c++)
                        for (int ky = 0; ky < patch; ky++)
                            for (int kx = 0; kx < patch; kx++)
                            {
                                int yy = py * patch + ky, xx = px * patch + kx;
                                vec[(c * patch + ky) * patch + kx] = (rgb[(yy * size + xx) * 3 + c] / 255f - 0.5f) / 0.5f;
                            }
                    for (int o = 0; o < dim; o++) xp[pi * dim + o] = Quant.Dot(vp, wp + o * pk, pk) + patchB[o];
                }
        });
        int f = full / grid; // 1 oder 2: Positionen mitteln
        for (int pi = 0; pi < n; pi++)
        {
            int py = pi / grid, px = pi % grid;
            for (int dy = 0; dy < f; dy++)
                for (int dx = 0; dx < f; dx++)
                {
                    int src = (py * f + dy) * full + px * f + dx;
                    for (int o = 0; o < dim; o++) x[pi * dim + o] += posEmb[src * dim + o] / (f * f);
                }
        }

        // 2) 27 Transformer-Schichten
        var h = new float[n * dim];
        var q = new float[n * dim];
        var k = new float[n * dim];
        var v = new float[n * dim];
        var att = new float[n * dim];
        var up = new float[n * ffn];
        var tmp = new float[n * dim];
        float scale = 1f / MathF.Sqrt(headDim);
        var clk = System.Diagnostics.Stopwatch.StartNew();
        double tm = 0, ta = 0;
        foreach (var l in L)
        {
            if (cancel?.Invoke() == true) return null;
            LayerNorm(x, h, l.Ln1W, l.Ln1B, n);
            double t0 = clk.Elapsed.TotalSeconds;
            MatMul(l.Q, h, q, n, l.Qb);
            MatMul(l.K, h, k, n, l.Kb);
            MatMul(l.V, h, v, n, l.Vb);
            double t1 = clk.Elapsed.TotalSeconds;
            Attention(q, k, v, att, n, scale);
            double t2 = clk.Elapsed.TotalSeconds;
            tm += t1 - t0;
            ta += t2 - t1;
            MatMul(l.O, att, tmp, n, l.Ob);
            AddInto(x, tmp);
            LayerNorm(x, h, l.Ln2W, l.Ln2B, n);
            MatMul(l.Up, h, up, n, l.UpB);
            Gelu(up);
            MatMul(l.Down, up, tmp, n, l.DownB);
            AddInto(x, tmp);
        }
        LayerNorm(x, x, postW, postB, n);
        LastAttention = ta;
        LastMatMul = clk.Elapsed.TotalSeconds - ta;

        // 3) Projektor: mitteln auf tokensPerSide², RMS-Norm, auf die Breite des Sprachmodells
        int t = tokensPerSide, kp = grid / t;
        nTokens = t * t;
        var pooled = new float[nTokens * dim];
        for (int ty = 0; ty < t; ty++)
            for (int tx = 0; tx < t; tx++)
            {
                int o = (ty * t + tx) * dim;
                for (int dy = 0; dy < kp; dy++)
                    for (int dx = 0; dx < kp; dx++)
                    {
                        int src = ((ty * kp + dy) * grid + tx * kp + dx) * dim;
                        for (int c = 0; c < dim; c++) pooled[o + c] += x[src + c];
                    }
                for (int c = 0; c < dim; c++) pooled[o + c] /= kp * kp;
                double ss = 0;
                for (int c = 0; c < dim; c++) ss += pooled[o + c] * pooled[o + c];
                float sc = 1f / MathF.Sqrt((float)(ss / dim) + eps);
                for (int c = 0; c < dim; c++) pooled[o + c] *= sc * softNorm[c];
            }
        var outp = new float[nTokens * OutDim];
        MatMul(proj, pooled, outp, nTokens, null);
        return outp;
    }

    void AddInto(float[] x, float[] t)
    {
        int chunks = (x.Length + 65535) / 65536;
        pool.Run(chunks, (a, b) =>
        {
            fixed (float* xp = x, tp = t)
                for (int c = a; c < b; c++)
                {
                    int i = c * 65536, e = Math.Min(x.Length, i + 65536);
                    for (; i + 8 <= e; i += 8) Avx.Store(xp + i, Avx.Add(Avx.LoadVector256(xp + i), Avx.LoadVector256(tp + i)));
                    for (; i < e; i++) xp[i] += tp[i];
                }
        });
    }

    /// <summary>GELU (tanh-Näherung) parallel und vektorisiert: tanh(u) = 1 − 2/(e^(2u)+1).</summary>
    void Gelu(float[] x)
    {
        int chunks = (x.Length + 65535) / 65536;
        pool.Run(chunks, (a, b) =>
        {
            var half = Vector256.Create(0.5f);
            var one = Vector256.Create(1f);
            var two = Vector256.Create(2f);
            var c0 = Vector256.Create(0.7978845608f * 2f);
            var c1 = Vector256.Create(0.044715f);
            fixed (float* xp = x)
                for (int c = a; c < b; c++)
                {
                    int i = c * 65536, e = Math.Min(x.Length, i + 65536);
                    for (; i + 8 <= e; i += 8)
                    {
                        var v = Avx.LoadVector256(xp + i);
                        var u2 = Avx.Multiply(c0, Fma.MultiplyAdd(Avx.Multiply(c1, Avx.Multiply(v, v)), v, v));
                        var th = Avx.Subtract(one, Avx.Divide(two, Avx.Add(Exp(u2), one)));
                        Avx.Store(xp + i, Avx.Multiply(Avx.Multiply(half, v), Avx.Add(one, th)));
                    }
                    for (; i < e; i++)
                    {
                        float v = xp[i];
                        xp[i] = 0.5f * v * (1f + MathF.Tanh(0.7978845608f * (v + 0.044715f * v * v * v)));
                    }
                }
        });
    }

    void LayerNorm(float[] x, float[] y, float[] w, float[] b, int n)
    {
        pool.Run(n, (a, e) =>
        {
            for (int r = a; r < e; r++)
            {
                int o = r * dim;
                double mean = 0, var = 0;
                for (int i = 0; i < dim; i++) mean += x[o + i];
                mean /= dim;
                for (int i = 0; i < dim; i++)
                {
                    double d = x[o + i] - mean;
                    var += d * d;
                }
                float inv = 1f / MathF.Sqrt((float)(var / dim) + eps);
                for (int i = 0; i < dim; i++) y[o + i] = (float)(x[o + i] - mean) * inv * w[i] + b[i];
            }
        });
    }

    /// <summary>y[n,rows] = x[n,K] · Wᵀ (+ bias), int8, in Kacheln (Eingaben im Cache halten).</summary>
    void MatMul(Q8Mat w, float[] x, float[] y, int n, float[] bias)
    {
        int Kp = w.Kp, nb = Kp / 32, K = w.K, rows = w.Rows;
        var xq = new sbyte[(long)n * Kp];
        var xd = new float[(long)n * nb];
        pool.Run(n, (a, b) =>
        {
            var buf = new float[Kp];
            fixed (float* xp = x, bp = buf, dp = xd)
            fixed (sbyte* qp = xq)
                for (int r = a; r < b; r++)
                {
                    Buffer.MemoryCopy(xp + (long)r * K, bp, K * 4, K * 4);
                    Kernels.QuantizeQ8(bp, Kp, dp + (long)r * nb, qp + (long)r * Kp);
                }
        });
        const int TileTok = 64;
        int tokTiles = (n + TileTok - 1) / TileTok;
        int rowTiles = (rows + 63) / 64;
        pool.Run(tokTiles * rowTiles, (a, b) =>
        {
            float* o4 = stackalloc float[4];
            fixed (sbyte* wq = w.Q, qp = xq)
            fixed (float* wd = w.D, dp = xd, yp = y)
                for (int job = a; job < b; job++)
                {
                    int tt = job % tokTiles, rt = job / tokTiles;
                    int t0 = tt * TileTok, t1 = Math.Min(n, t0 + TileTok);
                    int r0 = rt * 64, r1 = Math.Min(rows, r0 + 64);
                    for (int r = r0; r < r1; r++)
                    {
                        sbyte* wr = wq + (long)r * Kp;
                        float* wdr = wd + (long)r * nb;
                        float bv = bias == null ? 0 : bias[r];
                        int t = t0;
                        for (; t + 4 <= t1; t += 4)
                        {
                            Kernels.DotQ8x4(wr, wdr, qp + (long)t * Kp, dp + (long)t * nb, Kp, nb, nb, o4);
                            for (int j = 0; j < 4; j++) yp[(long)(t + j) * rows + r] = o4[j] + bv;
                        }
                        for (; t < t1; t++) yp[(long)t * rows + r] = Kernels.DotQ8(wr, wdr, qp + (long)t * Kp, dp + (long)t * nb, nb) + bv;
                    }
                }
        });
    }

    /// <summary>
    /// Aufmerksamkeit über alle Bildstücke, blockweise mit laufendem Softmax („Flash“-Art): je 64 Anfragen
    /// gegen Blöcke von 256 Schlüsseln, sodass K, V und die Zwischenwerte im Cache bleiben. In den
    /// Kacheln teilen sich je 4 Anfragen jeden geladenen Schlüssel- bzw. Wertvektor.
    /// K liegt pro Kopf transponiert ([d][j]), V pro Kopf dicht ([j][d]).
    /// </summary>
    void Attention(float[] q, float[] k, float[] v, float[] outp, int n, float scale)
    {
        const int W = 8, QB = 64, KB = 256;
        int hdim = headDim;
        int np = (n + KB - 1) / KB * KB;
        var kt = new float[heads * hdim * np];
        var vh = new float[heads * np * hdim];
        pool.Run(heads * hdim, (a, b) =>
        {
            for (int job = a; job < b; job++)
            {
                int hd = job / hdim, d = job % hdim;
                int o = (hd * hdim + d) * np;
                for (int j = 0; j < n; j++) kt[o + j] = k[j * dim + hd * hdim + d];
            }
        });
        pool.Run(heads * n, (a, b) =>
        {
            for (int job = a; job < b; job++)
            {
                int hd = job / n, j = job % n;
                Array.Copy(v, j * dim + hd * hdim, vh, (hd * np + j) * hdim, hdim);
            }
        });
        int qBlocks = (n + QB - 1) / QB;
        pool.Run(heads * qBlocks, (a, b) =>
        {
            var S = new float[QB * KB];
            var qs = new float[QB * hdim];
            var O = new float[QB * hdim];
            var M = new float[QB];
            var L = new float[QB];
            fixed (float* qp = q, ktp = kt, vhp = vh, op = outp, sp = S, qsp = qs, Op = O, Mp = M, Lp = L)
                for (int job = a; job < b; job++)
                {
                    int hd = job / qBlocks, i0 = job % qBlocks * QB;
                    int cnt = Math.Min(QB, n - i0);
                    float* kth = ktp + (long)hd * hdim * np;
                    float* vhh = vhp + (long)hd * np * hdim;
                    for (int r = 0; r < QB; r++)
                    {
                        for (int d = 0; d < hdim; d++)
                            qsp[r * hdim + d] = r < cnt ? qp[(long)(i0 + r) * dim + hd * hdim + d] * scale : 0;
                        Mp[r] = float.MinValue;
                        Lp[r] = 0;
                    }
                    new Span<float>(Op, QB * hdim).Clear();

                    for (int j0 = 0; j0 < n; j0 += KB)
                    {
                        int kn = Math.Min(KB, n - j0);
                        // 1) Punktprodukte: 4 Anfragen × 16 Schlüssel pro Kachel
                        for (int jt = 0; jt < KB; jt += 2 * W)
                        {
                            float* kc = kth + j0 + jt;
                            for (int g0 = 0; g0 < QB; g0 += 4)
                            {
                                float* q0 = qsp + g0 * hdim, q1 = q0 + hdim, q2 = q1 + hdim, q3 = q2 + hdim;
                                Vector256<float> a00 = default, a01 = default, a10 = default, a11 = default,
                                    a20 = default, a21 = default, a30 = default, a31 = default;
                                float* kr = kc;
                                for (int d = 0; d < hdim; d++, kr += np)
                                {
                                    var k0 = Avx.LoadVector256(kr);
                                    var k1 = Avx.LoadVector256(kr + W);
                                    var b0 = Vector256.Create(q0[d]);
                                    a00 = Fma.MultiplyAdd(b0, k0, a00); a01 = Fma.MultiplyAdd(b0, k1, a01);
                                    var b1 = Vector256.Create(q1[d]);
                                    a10 = Fma.MultiplyAdd(b1, k0, a10); a11 = Fma.MultiplyAdd(b1, k1, a11);
                                    var b2 = Vector256.Create(q2[d]);
                                    a20 = Fma.MultiplyAdd(b2, k0, a20); a21 = Fma.MultiplyAdd(b2, k1, a21);
                                    var b3 = Vector256.Create(q3[d]);
                                    a30 = Fma.MultiplyAdd(b3, k0, a30); a31 = Fma.MultiplyAdd(b3, k1, a31);
                                }
                                float* s0 = sp + g0 * KB + jt;
                                Avx.Store(s0, a00); Avx.Store(s0 + W, a01);
                                Avx.Store(s0 + KB, a10); Avx.Store(s0 + KB + W, a11);
                                Avx.Store(s0 + 2 * KB, a20); Avx.Store(s0 + 2 * KB + W, a21);
                                Avx.Store(s0 + 3 * KB, a30); Avx.Store(s0 + 3 * KB + W, a31);
                            }
                        }
                        // 2) laufender Softmax: neues Maximum, alte Summe und Ausgabe umskalieren
                        for (int r = 0; r < QB; r++)
                        {
                            float* row = sp + r * KB;
                            for (int j = kn; j < KB; j++) row[j] = float.MinValue;
                            var mx = Vector256.Create(float.MinValue);
                            for (int j = 0; j < KB; j += W) mx = Avx.Max(mx, Avx.LoadVector256(row + j));
                            float mNew = MathF.Max(Mp[r], HMax(mx));
                            float corr = MathF.Exp(Mp[r] - mNew);
                            Mp[r] = mNew;
                            var mv = Vector256.Create(mNew);
                            var sum = Vector256<float>.Zero;
                            for (int j = 0; j < KB; j += W)
                            {
                                var e = Exp(Avx.Subtract(Avx.LoadVector256(row + j), mv));
                                Avx.Store(row + j, e);
                                sum = Avx.Add(sum, e);
                            }
                            for (int j = kn; j < KB; j++) row[j] = 0;
                            Lp[r] = Lp[r] * corr + Vector256.Sum(sum);
                            if (corr != 1f)
                            {
                                var cv = Vector256.Create(corr);
                                float* orow = Op + r * hdim;
                                for (int d = 0; d < hdim; d += W) Avx.Store(orow + d, Avx.Multiply(cv, Avx.LoadVector256(orow + d)));
                            }
                        }
                        // 3) Summe über V: 4 Anfragen × 24 Dimensionen pro Kachel
                        float* vb = vhh + (long)j0 * hdim;
                        for (int g0 = 0; g0 < QB; g0 += 4)
                        {
                            float* p0 = sp + g0 * KB, p1 = p0 + KB, p2 = p1 + KB, p3 = p2 + KB;
                            float* o0 = Op + g0 * hdim, o1 = o0 + hdim, o2 = o1 + hdim, o3 = o2 + hdim;
                            int c = 0;
                            for (; c + 3 * W <= hdim; c += 3 * W)
                            {
                                var a00 = Avx.LoadVector256(o0 + c); var a01 = Avx.LoadVector256(o0 + c + W); var a02 = Avx.LoadVector256(o0 + c + 2 * W);
                                var a10 = Avx.LoadVector256(o1 + c); var a11 = Avx.LoadVector256(o1 + c + W); var a12 = Avx.LoadVector256(o1 + c + 2 * W);
                                var a20 = Avx.LoadVector256(o2 + c); var a21 = Avx.LoadVector256(o2 + c + W); var a22 = Avx.LoadVector256(o2 + c + 2 * W);
                                var a30 = Avx.LoadVector256(o3 + c); var a31 = Avx.LoadVector256(o3 + c + W); var a32 = Avx.LoadVector256(o3 + c + 2 * W);
                                float* vr = vb + c;
                                for (int j = 0; j < kn; j++, vr += hdim)
                                {
                                    var v0 = Avx.LoadVector256(vr);
                                    var v1 = Avx.LoadVector256(vr + W);
                                    var v2 = Avx.LoadVector256(vr + 2 * W);
                                    var b0 = Vector256.Create(p0[j]);
                                    a00 = Fma.MultiplyAdd(b0, v0, a00); a01 = Fma.MultiplyAdd(b0, v1, a01); a02 = Fma.MultiplyAdd(b0, v2, a02);
                                    var b1 = Vector256.Create(p1[j]);
                                    a10 = Fma.MultiplyAdd(b1, v0, a10); a11 = Fma.MultiplyAdd(b1, v1, a11); a12 = Fma.MultiplyAdd(b1, v2, a12);
                                    var b2 = Vector256.Create(p2[j]);
                                    a20 = Fma.MultiplyAdd(b2, v0, a20); a21 = Fma.MultiplyAdd(b2, v1, a21); a22 = Fma.MultiplyAdd(b2, v2, a22);
                                    var b3 = Vector256.Create(p3[j]);
                                    a30 = Fma.MultiplyAdd(b3, v0, a30); a31 = Fma.MultiplyAdd(b3, v1, a31); a32 = Fma.MultiplyAdd(b3, v2, a32);
                                }
                                Avx.Store(o0 + c, a00); Avx.Store(o0 + c + W, a01); Avx.Store(o0 + c + 2 * W, a02);
                                Avx.Store(o1 + c, a10); Avx.Store(o1 + c + W, a11); Avx.Store(o1 + c + 2 * W, a12);
                                Avx.Store(o2 + c, a20); Avx.Store(o2 + c + W, a21); Avx.Store(o2 + c + 2 * W, a22);
                                Avx.Store(o3 + c, a30); Avx.Store(o3 + c + W, a31); Avx.Store(o3 + c + 2 * W, a32);
                            }
                            for (; c < hdim; c += W)
                            {
                                var a0 = Avx.LoadVector256(o0 + c); var a1 = Avx.LoadVector256(o1 + c);
                                var a2 = Avx.LoadVector256(o2 + c); var a3 = Avx.LoadVector256(o3 + c);
                                float* vr = vb + c;
                                for (int j = 0; j < kn; j++, vr += hdim)
                                {
                                    var v0 = Avx.LoadVector256(vr);
                                    a0 = Fma.MultiplyAdd(Vector256.Create(p0[j]), v0, a0);
                                    a1 = Fma.MultiplyAdd(Vector256.Create(p1[j]), v0, a1);
                                    a2 = Fma.MultiplyAdd(Vector256.Create(p2[j]), v0, a2);
                                    a3 = Fma.MultiplyAdd(Vector256.Create(p3[j]), v0, a3);
                                }
                                Avx.Store(o0 + c, a0); Avx.Store(o1 + c, a1); Avx.Store(o2 + c, a2); Avx.Store(o3 + c, a3);
                            }
                        }
                    }
                    // 4) durch die Summe teilen und zurückschreiben
                    for (int r = 0; r < cnt; r++)
                    {
                        float inv = 1f / Lp[r];
                        float* dst = op + (long)(i0 + r) * dim + hd * hdim;
                        for (int d = 0; d < hdim; d++) dst[d] = Op[r * hdim + d] * inv;
                    }
                }
        });
    }

    static float HMax(Vector256<float> v)
    {
        var m = Sse.Max(v.GetLower(), v.GetUpper());
        m = Sse.Max(m, Sse.Shuffle(m, m, 0b01_00_11_10));
        m = Sse.Max(m, Sse.Shuffle(m, m, 0b10_11_00_01));
        return m.ToScalar();
    }

    /// <summary>e^x für 8 Werte (Cephes-Polynom, relativ ~1e-7).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector256<float> Exp(Vector256<float> x)
    {
        x = Avx.Min(Avx.Max(x, Vector256.Create(-87.3f)), Vector256.Create(88.3f));
        var fx = Avx.RoundToNearestInteger(Avx.Multiply(x, Vector256.Create(1.44269504088896341f)));
        var r = Fma.MultiplyAddNegated(fx, Vector256.Create(0.693359375f), x);
        r = Fma.MultiplyAddNegated(fx, Vector256.Create(-2.12194440e-4f), r);
        var y = Vector256.Create(1.9875691500E-4f);
        y = Fma.MultiplyAdd(y, r, Vector256.Create(1.3981999507E-3f));
        y = Fma.MultiplyAdd(y, r, Vector256.Create(8.3334519073E-3f));
        y = Fma.MultiplyAdd(y, r, Vector256.Create(4.1665795894E-2f));
        y = Fma.MultiplyAdd(y, r, Vector256.Create(1.6666665459E-1f));
        y = Fma.MultiplyAdd(y, r, Vector256.Create(5.0000001201E-1f));
        y = Fma.MultiplyAdd(y, Avx.Multiply(r, r), Avx.Add(r, Vector256.Create(1f)));
        var e = Avx2.ShiftLeftLogical(Avx2.Add(Avx.ConvertToVector256Int32(fx), Vector256.Create(127)), 23);
        return Avx.Multiply(y, e.AsSingle());
    }

    public static double LastMatMul, LastAttention;

    public void Dispose() => g.Dispose();
}
