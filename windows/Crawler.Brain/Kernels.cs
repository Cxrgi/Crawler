using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Crawler.Brain;

/// <summary>
/// Schnelle Ganzzahl-Skalarprodukte direkt auf den gepackten Gewichten (AVX2), nach dem Vorbild
/// von llama.cpp (ggml_vec_dot_q3_K_q8_K / q6_K_q8_K). Die Eingaben werden dafür pro 256er-Block
/// auf 8 Bit gebracht (Q8_K).
/// </summary>
public static unsafe class Kernels
{
    public static readonly bool Fast = Avx2.IsSupported && Fma.IsSupported;

    public static bool Supports(Gguf.T t) => Fast && t is Gguf.T.Q3_K or Gguf.T.Q6_K;

    /// <summary>Eingabe (n Werte, n Vielfaches von 256) → pro Block ein Faktor + 256 int8.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void QuantizeQ8K(float* x, int n, float* d, sbyte* q)
    {
        for (int b = 0; b < n / 256; b++, x += 256, q += 256)
        {
            float amax = 0;
            for (int i = 0; i < 256; i++)
            {
                float a = MathF.Abs(x[i]);
                if (a > amax) amax = a;
            }
            if (amax == 0)
            {
                d[b] = 0;
                for (int i = 0; i < 256; i++) q[i] = 0;
                continue;
            }
            float id = 127f / amax;
            d[b] = amax / 127f;
            for (int i = 0; i < 256; i++) q[i] = (sbyte)MathF.Round(x[i] * id);
        }
    }

    /// <summary>Eingabe (n Werte, Vielfaches von 32) → pro 32er-Block ein Faktor + 32 int8.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void QuantizeQ8(float* x, int n, float* d, sbyte* q)
    {
        for (int b = 0; b < n / 32; b++, x += 32, q += 32)
        {
            float amax = 0;
            for (int i = 0; i < 32; i++) amax = MathF.Max(amax, MathF.Abs(x[i]));
            d[b] = amax / 127f;
            float id = amax > 0 ? 127f / amax : 0;
            for (int i = 0; i < 32; i++) q[i] = (sbyte)MathF.Round(x[i] * id);
        }
    }

    /// <summary>int8-Zeile (32er-Blöcke) · int8-Eingabe.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float DotQ8(sbyte* w, float* dw, sbyte* x, float* dx, int blocks)
    {
        var ones = Vector256.Create((short)1);
        var acc = Vector256<float>.Zero;
        for (int i = 0; i < blocks; i++, w += 32, x += 32)
        {
            var wv = Avx.LoadVector256(w);
            var p = Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(Avx2.Abs(wv), Avx2.Sign(Avx.LoadVector256(x), wv)), ones);
            acc = Fma.MultiplyAdd(Vector256.Create(dw[i] * dx[i]), Avx.ConvertToVector256Single(p), acc);
        }
        return Hsum(acc);
    }

    /// <summary>Wie DotQ8 für 4 Eingaben gleichzeitig (Abstand stride bzw. dstride).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void DotQ8x4(sbyte* w, float* dw, sbyte* x, float* dx, int stride, int dstride, int blocks, float* outp)
    {
        var ones = Vector256.Create((short)1);
        Vector256<float> a0 = default, a1 = default, a2 = default, a3 = default;
        sbyte* x1 = x + stride, x2 = x + 2 * stride, x3 = x + 3 * stride;
        float* d1 = dx + dstride, d2 = dx + 2 * dstride, d3 = dx + 3 * dstride;
        for (int i = 0; i < blocks; i++, w += 32)
        {
            var wv = Avx.LoadVector256(w);
            var aw = Avx2.Abs(wv);
            int o = i * 32;
            float wd = dw[i];
            a0 = Fma.MultiplyAdd(Vector256.Create(wd * dx[i]), Avx.ConvertToVector256Single(Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(aw, Avx2.Sign(Avx.LoadVector256(x + o), wv)), ones)), a0);
            a1 = Fma.MultiplyAdd(Vector256.Create(wd * d1[i]), Avx.ConvertToVector256Single(Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(aw, Avx2.Sign(Avx.LoadVector256(x1 + o), wv)), ones)), a1);
            a2 = Fma.MultiplyAdd(Vector256.Create(wd * d2[i]), Avx.ConvertToVector256Single(Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(aw, Avx2.Sign(Avx.LoadVector256(x2 + o), wv)), ones)), a2);
            a3 = Fma.MultiplyAdd(Vector256.Create(wd * d3[i]), Avx.ConvertToVector256Single(Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(aw, Avx2.Sign(Avx.LoadVector256(x3 + o), wv)), ones)), a3);
        }
        outp[0] = Hsum(a0);
        outp[1] = Hsum(a1);
        outp[2] = Hsum(a2);
        outp[3] = Hsum(a3);
    }

    static readonly Vector256<sbyte>[] Q3Shuffle = BuildQ3Shuffle();
    static readonly Vector128<sbyte>[] Q6Shuffle = BuildQ6Shuffle();

    static Vector256<sbyte>[] BuildQ3Shuffle()
    {
        var res = new Vector256<sbyte>[4];
        for (int k = 0; k < 4; k++)
        {
            var b = new sbyte[32];
            for (int i = 0; i < 16; i += 2)
            {
                b[i] = (sbyte)(4 * k);
                b[i + 1] = (sbyte)(4 * k + 1);
                b[16 + i] = (sbyte)(4 * k + 2);
                b[16 + i + 1] = (sbyte)(4 * k + 3);
            }
            res[k] = Vector256.Create(b);
        }
        return res;
    }

    static Vector128<sbyte>[] BuildQ6Shuffle()
    {
        var res = new Vector128<sbyte>[8];
        for (int k = 0; k < 8; k++)
        {
            var b = new sbyte[16];
            for (int i = 0; i < 8; i++)
            {
                b[i] = (sbyte)(2 * k);
                b[8 + i] = (sbyte)(2 * k + 1);
            }
            res[k] = Vector128.Create(b);
        }
        return res;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    static float Hsum(Vector256<float> v)
    {
        var s = Sse.Add(v.GetLower(), v.GetUpper());
        s = Sse.Add(s, Sse.MoveHighToLow(s, s));
        s = Sse.AddScalar(s, Sse.Shuffle(s, s, 0x55));
        return s.ToScalar();
    }

    /// <summary>Q3_K-Gewichtszeile · Q8_K-Eingabe.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float DotQ3K(byte* w, float* xd, sbyte* xq, int blocks)
    {
        var m3 = Vector256.Create((byte)3);
        var mone = Vector256.Create((byte)1).AsInt16();
        var m32 = Vector128.Create((sbyte)32);
        var acc = Vector256<float>.Zero;
        for (int i = 0; i < blocks; i++, w += 110, xq += 256)
        {
            float d = xd[i] * (float)*(Half*)(w + 108);
            byte* hm = w;
            byte* q3 = w + 32;
            byte* sc = w + 96;
            uint a0 = *(uint*)sc, a1 = *(uint*)(sc + 4), a2 = *(uint*)(sc + 8);
            const uint k1 = 0x03030303, k2 = 0x0f0f0f0f;
            var scales128 = Vector128.Create(
                (a0 & k2) | (((a2 >> 0) & k1) << 4),
                (a1 & k2) | (((a2 >> 2) & k1) << 4),
                ((a0 >> 4) & k2) | (((a2 >> 4) & k1) << 4),
                ((a1 >> 4) & k2) | (((a2 >> 6) & k1) << 4)).AsSByte();
            scales128 = Sse2.Subtract(scales128, m32);
            var all = Avx2.ConvertToVector256Int16(scales128);
            var lo = all.GetLower();
            var hi = all.GetUpper();
            var scales0 = Vector256.Create(lo, lo).AsSByte();
            var scales1 = Vector256.Create(hi, hi).AsSByte();
            var hbits = Avx.LoadVector256(hm);
            var sumi = Vector256<int>.Zero;
            int bit = 0;
            sbyte* q8 = xq;
            for (int j = 0; j < 2; j++)
            {
                var scv = j == 0 ? scales0 : scales1;
                var q3bits = Avx.LoadVector256(q3).AsInt16();
                q3 += 32;
                for (int k = 0; k < 4; k++, bit++)
                {
                    var q3l = Avx2.And(Avx2.ShiftRightLogical(q3bits, (byte)(2 * k)).AsByte(), m3);
                    var mask = Avx2.ShiftLeftLogical(mone, (byte)bit).AsByte();
                    var q3h = Avx2.ShiftLeftLogical(Avx2.ShiftRightLogical(Avx2.AndNot(hbits, mask).AsInt16(), (byte)bit), 2).AsByte();
                    var q8v = Avx.LoadVector256(q8);
                    q8 += 32;
                    var p16 = Avx2.MultiplyAddAdjacent(q3l, q8v);
                    var q8s = Avx2.MultiplyAddAdjacent(q3h, q8v);
                    p16 = Avx2.Subtract(p16, q8s);
                    var s16 = Avx2.Shuffle(scv, Q3Shuffle[k]).AsInt16();
                    sumi = Avx2.Add(sumi, Avx2.MultiplyAddAdjacent(s16, p16));
                }
            }
            acc = Fma.MultiplyAdd(Vector256.Create(d), Avx.ConvertToVector256Single(sumi), acc);
        }
        return Hsum(acc);
    }

    /// <summary>Q6_K-Gewichtszeile · Q8_K-Eingabe.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float DotQ6K(byte* w, float* xd, sbyte* xq, int blocks)
    {
        var m4 = Vector256.Create((byte)0xF);
        var m2 = Vector256.Create((byte)3);
        var m32s = Vector256.Create((byte)32);
        var acc = Vector256<float>.Zero;
        for (int i = 0; i < blocks; i++, w += 210, xq += 256)
        {
            float d = xd[i] * (float)*(Half*)(w + 208);
            byte* q4 = w;
            byte* qh = w + 128;
            var scales = Sse2.LoadVector128((sbyte*)(w + 192));
            var sumi = Vector256<int>.Zero;
            sbyte* q8 = xq;
            int s = 0;
            for (int j = 0; j < 2; j++)
            {
                var b1 = Avx.LoadVector256(q4).AsInt16();
                var b2 = Avx.LoadVector256(q4 + 32).AsInt16();
                var bh = Avx.LoadVector256(qh).AsInt16();
                q4 += 64;
                qh += 32;
                var h0 = Avx2.ShiftLeftLogical(Avx2.And(bh.AsByte(), m2).AsInt16(), 4).AsByte();
                var h1 = Avx2.ShiftLeftLogical(Avx2.And(Avx2.ShiftRightLogical(bh, 2).AsByte(), m2).AsInt16(), 4).AsByte();
                var h2 = Avx2.ShiftLeftLogical(Avx2.And(Avx2.ShiftRightLogical(bh, 4).AsByte(), m2).AsInt16(), 4).AsByte();
                var h3 = Avx2.ShiftLeftLogical(Avx2.And(Avx2.ShiftRightLogical(bh, 6).AsByte(), m2).AsInt16(), 4).AsByte();
                var v0 = Avx2.Or(Avx2.And(b1.AsByte(), m4), h0);
                var v1 = Avx2.Or(Avx2.And(b2.AsByte(), m4), h1);
                var v2 = Avx2.Or(Avx2.And(Avx2.ShiftRightLogical(b1, 4).AsByte(), m4), h2);
                var v3 = Avx2.Or(Avx2.And(Avx2.ShiftRightLogical(b2, 4).AsByte(), m4), h3);
                sumi = Avx2.Add(sumi, Part(v0, q8, scales, s++, m32s));
                sumi = Avx2.Add(sumi, Part(v1, q8 + 32, scales, s++, m32s));
                sumi = Avx2.Add(sumi, Part(v2, q8 + 64, scales, s++, m32s));
                sumi = Avx2.Add(sumi, Part(v3, q8 + 96, scales, s++, m32s));
                q8 += 128;
            }
            acc = Fma.MultiplyAdd(Vector256.Create(d), Avx.ConvertToVector256Single(sumi), acc);
        }
        return Hsum(acc);
    }

    /// <summary>
    /// Q3_K-Zeile einmal entpacken (für viele Eingaben hintereinander): Werte −4..3 als int8,
    /// Skalen pro 32er-Stück als 16 int16 (8× Skala A, 8× Skala B), Blockfaktor als float.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void UnpackQ3K(byte* w, int blocks, sbyte* q, short* sc16, float* dw)
    {
        sbyte* scales = stackalloc sbyte[16];
        var m3 = Vector256.Create((byte)3);
        var mone = Vector256.Create((byte)1).AsInt16();
        for (int i = 0; i < blocks; i++, w += 110)
        {
            byte* q3 = w + 32;
            byte* sc = w + 96;
            dw[i] = (float)*(Half*)(w + 108);
            uint a0 = *(uint*)sc, a1 = *(uint*)(sc + 4), tmp = *(uint*)(sc + 8);
            const uint k1 = 0x03030303, k2 = 0x0f0f0f0f;
            uint* aux = (uint*)scales;
            aux[0] = (a0 & k2) | (((tmp >> 0) & k1) << 4);
            aux[1] = (a1 & k2) | (((tmp >> 2) & k1) << 4);
            aux[2] = ((a0 >> 4) & k2) | (((tmp >> 4) & k1) << 4);
            aux[3] = ((a1 >> 4) & k2) | (((tmp >> 6) & k1) << 4);
            for (int c = 0; c < 8; c++, sc16 += 16)
            {
                var pair = Vector256.Create(Vector128.Create((short)(scales[2 * c] - 32)), Vector128.Create((short)(scales[2 * c + 1] - 32)));
                Avx.Store(sc16, pair);
            }
            var hbits = Avx.LoadVector256(w);
            int bit = 0;
            for (int j = 0; j < 2; j++, q3 += 32)
            {
                var q3bits = Avx.LoadVector256(q3).AsInt16();
                for (int k = 0; k < 4; k++, bit++, q += 32)
                {
                    var q3l = Avx2.And(Avx2.ShiftRightLogical(q3bits, (byte)(2 * k)).AsByte(), m3);
                    var mask = Avx2.ShiftLeftLogical(mone, (byte)bit).AsByte();
                    var q3h = Avx2.ShiftLeftLogical(Avx2.ShiftRightLogical(Avx2.AndNot(hbits, mask).AsInt16(), (byte)bit), 2).AsByte();
                    Avx.Store(q, Avx2.Subtract(q3l, q3h).AsSByte());
                }
            }
        }
    }

    /// <summary>Skalarprodukt einer entpackten Q3_K-Zeile mit einer Q8_K-Eingabe.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float DotUnpacked(sbyte* q, short* sc16, float* dw, float* xd, sbyte* xq, int blocks)
    {
        var acc = Vector256<float>.Zero;
        for (int i = 0; i < blocks; i++)
        {
            var sumi = Vector256<int>.Zero;
            for (int c = 0; c < 8; c++, q += 32, xq += 32, sc16 += 16)
            {
                var wv = Avx.LoadVector256(q);
                var xv = Avx.LoadVector256(xq);
                var p16 = Avx2.MultiplyAddAdjacent(Avx2.Abs(wv), Avx2.Sign(xv, wv));
                sumi = Avx2.Add(sumi, Avx2.MultiplyAddAdjacent(p16, Avx.LoadVector256(sc16)));
            }
            acc = Fma.MultiplyAdd(Vector256.Create(dw[i] * xd[i]), Avx.ConvertToVector256Single(sumi), acc);
        }
        return Hsum(acc);
    }

    /// <summary>Wie DotUnpacked, aber für 4 Eingaben gleichzeitig (Gewichte nur einmal laden).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void DotUnpacked4(sbyte* q, short* sc16, float* dw, float* xd, sbyte* xq, int stride, int nbStride, int blocks, float* outp)
    {
        var acc0 = Vector256<float>.Zero;
        var acc1 = Vector256<float>.Zero;
        var acc2 = Vector256<float>.Zero;
        var acc3 = Vector256<float>.Zero;
        sbyte* x0 = xq, x1 = xq + stride, x2 = xq + 2 * stride, x3 = xq + 3 * stride;
        for (int i = 0; i < blocks; i++)
        {
            var s0 = Vector256<int>.Zero;
            var s1 = Vector256<int>.Zero;
            var s2 = Vector256<int>.Zero;
            var s3 = Vector256<int>.Zero;
            for (int c = 0; c < 8; c++, q += 32, sc16 += 16, x0 += 32, x1 += 32, x2 += 32, x3 += 32)
            {
                var wv = Avx.LoadVector256(q);
                var aw = Avx2.Abs(wv);
                var sc = Avx.LoadVector256(sc16);
                s0 = Avx2.Add(s0, Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(aw, Avx2.Sign(Avx.LoadVector256(x0), wv)), sc));
                s1 = Avx2.Add(s1, Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(aw, Avx2.Sign(Avx.LoadVector256(x1), wv)), sc));
                s2 = Avx2.Add(s2, Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(aw, Avx2.Sign(Avx.LoadVector256(x2), wv)), sc));
                s3 = Avx2.Add(s3, Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(aw, Avx2.Sign(Avx.LoadVector256(x3), wv)), sc));
            }
            float d = dw[i];
            acc0 = Fma.MultiplyAdd(Vector256.Create(d * xd[i]), Avx.ConvertToVector256Single(s0), acc0);
            acc1 = Fma.MultiplyAdd(Vector256.Create(d * xd[i + nbStride]), Avx.ConvertToVector256Single(s1), acc1);
            acc2 = Fma.MultiplyAdd(Vector256.Create(d * xd[i + 2 * nbStride]), Avx.ConvertToVector256Single(s2), acc2);
            acc3 = Fma.MultiplyAdd(Vector256.Create(d * xd[i + 3 * nbStride]), Avx.ConvertToVector256Single(s3), acc3);
        }
        outp[0] = Hsum(acc0);
        outp[1] = Hsum(acc1);
        outp[2] = Hsum(acc2);
        outp[3] = Hsum(acc3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    static Vector256<int> Part(Vector256<byte> v, sbyte* q8, Vector128<sbyte> scales, int s, Vector256<byte> m32s)
    {
        var q8v = Avx.LoadVector256(q8);
        var p16 = Avx2.Subtract(Avx2.MultiplyAddAdjacent(v, q8v), Avx2.MultiplyAddAdjacent(m32s, q8v));
        var sc = Avx2.ConvertToVector256Int16(Ssse3.Shuffle(scales, Q6Shuffle[s]));
        return Avx2.MultiplyAddAdjacent(sc, p16);
    }
}
