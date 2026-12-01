using System.Numerics;
using System.Runtime.CompilerServices;

namespace Crawler.Brain;

/// <summary>Entpackt komprimierte Gewichtszeilen (GGUF-Formate) in float.</summary>
public static unsafe class Quant
{
    public static int BlockSize(Gguf.T t) => t switch
    {
        Gguf.T.F32 or Gguf.T.F16 or Gguf.T.BF16 => 1,
        Gguf.T.Q8_0 or Gguf.T.Q4_0 or Gguf.T.Q4_1 or Gguf.T.Q5_0 or Gguf.T.Q5_1 => 32,
        _ => 256,
    };

    public static int BlockBytes(Gguf.T t) => t switch
    {
        Gguf.T.F32 => 4,
        Gguf.T.F16 or Gguf.T.BF16 => 2,
        Gguf.T.Q8_0 => 34,
        Gguf.T.Q4_0 => 18,
        Gguf.T.Q4_1 => 20,
        Gguf.T.Q5_0 => 22,
        Gguf.T.Q5_1 => 24,
        Gguf.T.Q3_K => 110,
        Gguf.T.Q4_K => 144,
        Gguf.T.Q5_K => 176,
        Gguf.T.Q6_K => 210,
        _ => throw new NotSupportedException("Gewichtsformat " + t),
    };

    public static long RowBytes(Gguf.T t, long n) => n / BlockSize(t) * BlockBytes(t);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    static float H(byte* p) => (float)*(Half*)p;

    /// <summary>Eine Zeile mit n Werten entpacken.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Row(Gguf.T t, byte* src, float* dst, int n)
    {
        switch (t)
        {
            case Gguf.T.F32:
                Buffer.MemoryCopy(src, dst, n * 4, n * 4);
                return;
            case Gguf.T.F16:
                for (int i = 0; i < n; i++) dst[i] = (float)((Half*)src)[i];
                return;
            case Gguf.T.BF16:
                for (int i = 0; i < n; i++) ((uint*)dst)[i] = (uint)((ushort*)src)[i] << 16;
                return;
            case Gguf.T.Q8_0:
                for (int b = 0; b < n / 32; b++, src += 34)
                {
                    float d = H(src);
                    sbyte* q = (sbyte*)(src + 2);
                    float* y = dst + b * 32;
                    for (int i = 0; i < 32; i++) y[i] = d * q[i];
                }
                return;
            case Gguf.T.Q4_0:
                for (int b = 0; b < n / 32; b++, src += 18)
                {
                    float d = H(src);
                    byte* q = src + 2;
                    float* y = dst + b * 32;
                    for (int i = 0; i < 16; i++)
                    {
                        y[i] = d * ((q[i] & 0xF) - 8);
                        y[i + 16] = d * ((q[i] >> 4) - 8);
                    }
                }
                return;
            case Gguf.T.Q3_K:
                for (int b = 0; b < n / 256; b++, src += 110) Q3K(src, dst + b * 256);
                return;
            case Gguf.T.Q4_K:
                for (int b = 0; b < n / 256; b++, src += 144) Q4K(src, dst + b * 256);
                return;
            case Gguf.T.Q5_K:
                for (int b = 0; b < n / 256; b++, src += 176) Q5K(src, dst + b * 256);
                return;
            case Gguf.T.Q6_K:
                for (int b = 0; b < n / 256; b++, src += 210) Q6K(src, dst + b * 256);
                return;
            default:
                throw new NotSupportedException("Gewichtsformat " + t);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    static void ScaleMin(int j, byte* q, out int d, out int m)
    {
        if (j < 4)
        {
            d = q[j] & 63;
            m = q[j + 4] & 63;
        }
        else
        {
            d = (q[j + 4] & 0xF) | ((q[j - 4] >> 6) << 4);
            m = (q[j + 4] >> 4) | ((q[j] >> 6) << 4);
        }
    }

    /// <summary>Q3_K: 256 Werte, 3 Bit (2 Bit + 1 Hochbit) mit 16 6-Bit-Skalen.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Q3K(byte* b, float* y)
    {
        byte* hm = b;
        byte* q = b + 32;
        byte* sc = b + 96;
        float dAll = H(b + 108);
        // 16 Skalen à 6 Bit entpacken
        uint* aux = stackalloc uint[4];
        uint a0 = *(uint*)sc, a1 = *(uint*)(sc + 4), tmp = *(uint*)(sc + 8);
        const uint k1 = 0x03030303, k2 = 0x0f0f0f0f;
        aux[0] = (a0 & k2) | (((tmp >> 0) & k1) << 4);
        aux[1] = (a1 & k2) | (((tmp >> 2) & k1) << 4);
        aux[2] = ((a0 >> 4) & k2) | (((tmp >> 4) & k1) << 4);
        aux[3] = ((a1 >> 4) & k2) | (((tmp >> 6) & k1) << 4);
        sbyte* scales = (sbyte*)aux;
        int s = 0;
        byte m = 1;
        for (int n = 0; n < 256; n += 128)
        {
            int shift = 0;
            for (int j = 0; j < 4; j++)
            {
                float dl = dAll * (scales[s++] - 32);
                for (int l = 0; l < 16; l++) *y++ = dl * (((q[l] >> shift) & 3) - ((hm[l] & m) != 0 ? 0 : 4));
                dl = dAll * (scales[s++] - 32);
                for (int l = 0; l < 16; l++) *y++ = dl * (((q[l + 16] >> shift) & 3) - ((hm[l + 16] & m) != 0 ? 0 : 4));
                shift += 2;
                m <<= 1;
            }
            q += 32;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Q4K(byte* b, float* y)
    {
        float d = H(b), dmin = H(b + 2);
        byte* scales = b + 4;
        byte* q = b + 16;
        int s = 0;
        for (int j = 0; j < 256; j += 64)
        {
            ScaleMin(s, scales, out int sc1, out int m1);
            ScaleMin(s + 1, scales, out int sc2, out int m2);
            float d1 = d * sc1, mm1 = dmin * m1, d2 = d * sc2, mm2 = dmin * m2;
            for (int l = 0; l < 32; l++) y[l] = d1 * (q[l] & 0xF) - mm1;
            for (int l = 0; l < 32; l++) y[l + 32] = d2 * (q[l] >> 4) - mm2;
            y += 64;
            q += 32;
            s += 2;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Q5K(byte* b, float* y)
    {
        float d = H(b), dmin = H(b + 2);
        byte* scales = b + 4;
        byte* qh = b + 16;
        byte* ql = b + 48;
        int s = 0;
        int u1 = 1, u2 = 2;
        for (int j = 0; j < 256; j += 64)
        {
            ScaleMin(s, scales, out int sc1, out int m1);
            ScaleMin(s + 1, scales, out int sc2, out int m2);
            float d1 = d * sc1, mm1 = dmin * m1, d2 = d * sc2, mm2 = dmin * m2;
            for (int l = 0; l < 32; l++) y[l] = d1 * ((ql[l] & 0xF) + ((qh[l] & u1) != 0 ? 16 : 0)) - mm1;
            for (int l = 0; l < 32; l++) y[l + 32] = d2 * ((ql[l] >> 4) + ((qh[l] & u2) != 0 ? 16 : 0)) - mm2;
            y += 64;
            ql += 32;
            s += 2;
            u1 <<= 2;
            u2 <<= 2;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Q6K(byte* b, float* y)
    {
        byte* ql = b;
        byte* qh = b + 128;
        sbyte* sc = (sbyte*)(b + 192);
        float d = H(b + 208);
        for (int n = 0; n < 256; n += 128)
        {
            for (int l = 0; l < 32; l++)
            {
                int i = l / 16;
                int q1 = (ql[l] & 0xF) | (((qh[l] >> 0) & 3) << 4);
                int q2 = (ql[l + 32] & 0xF) | (((qh[l] >> 2) & 3) << 4);
                int q3 = (ql[l] >> 4) | (((qh[l] >> 4) & 3) << 4);
                int q4 = (ql[l + 32] >> 4) | (((qh[l] >> 6) & 3) << 4);
                y[l] = d * sc[i] * (q1 - 32);
                y[l + 32] = d * sc[i + 2] * (q2 - 32);
                y[l + 64] = d * sc[i + 4] * (q3 - 32);
                y[l + 96] = d * sc[i + 6] * (q4 - 32);
            }
            y += 128;
            ql += 64;
            qh += 32;
            sc += 8;
        }
    }

    /// <summary>Skalarprodukt zweier float-Vektoren (SIMD).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    public static float Dot(float* a, float* b, int n)
    {
        int w = Vector<float>.Count, i = 0;
        var acc0 = Vector<float>.Zero;
        var acc1 = Vector<float>.Zero;
        for (; i <= n - 2 * w; i += 2 * w)
        {
            acc0 += Unsafe.Read<Vector<float>>(a + i) * Unsafe.Read<Vector<float>>(b + i);
            acc1 += Unsafe.Read<Vector<float>>(a + i + w) * Unsafe.Read<Vector<float>>(b + i + w);
        }
        float s = Vector.Dot(acc0 + acc1, Vector<float>.One);
        for (; i < n; i++) s += a[i] * b[i];
        return s;
    }
}
