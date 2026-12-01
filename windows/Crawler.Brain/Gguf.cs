using System.IO.MemoryMappedFiles;
using System.Text;

namespace Crawler.Brain;

/// <summary>
/// Liest ein GGUF-Modell (Format von llama.cpp) direkt aus einer Datei – auch aus einem
/// Bereich mitten in einer Datei (z.B. an die EXE angehängt). Es wird nichts entpackt: die
/// Gewichte werden nur in den Speicher eingeblendet (memory-mapped).
/// </summary>
public sealed unsafe class Gguf : IDisposable
{
    public enum T : uint { F32 = 0, F16 = 1, Q4_0 = 2, Q4_1 = 3, Q5_0 = 6, Q5_1 = 7, Q8_0 = 8, Q8_1 = 9, Q2_K = 10, Q3_K = 11, Q4_K = 12, Q5_K = 13, Q6_K = 14, Q8_K = 15, BF16 = 30 }

    public sealed class Tensor
    {
        public string Name;
        public long[] Dims;
        public T Type;
        public byte* Data;
        public long Elements => Dims.Aggregate(1L, (a, b) => a * b);
        public override string ToString() => $"{Name} {Type} [{string.Join(",", Dims)}]";
    }

    readonly MemoryMappedFile mmf;
    readonly MemoryMappedViewAccessor view;
    readonly byte* basePtr;
    public readonly Dictionary<string, object> Meta = new();
    public readonly Dictionary<string, Tensor> Tensors = new();

    public Gguf(string path, long offset = 0, long length = 0)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (length <= 0) length = fs.Length - offset;
        mmf = MemoryMappedFile.CreateFromFile(fs, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, false);
        view = mmf.CreateViewAccessor(offset, length, MemoryMappedFileAccess.Read);
        byte* p = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
        basePtr = p + view.PointerOffset;
        Parse(length);
    }

    long pos;

    void Parse(long length)
    {
        pos = 0;
        if (U32() != 0x46554747) throw new InvalidDataException("Keine GGUF-Datei");
        uint version = U32();
        if (version < 2) throw new InvalidDataException("GGUF-Version zu alt");
        long nTensors = (long)U64(), nKv = (long)U64();
        for (long i = 0; i < nKv; i++)
        {
            string key = Str();
            Meta[key] = Value((uint)U32());
        }
        var infos = new List<(string name, long[] dims, T type, ulong off)>();
        for (long i = 0; i < nTensors; i++)
        {
            string name = Str();
            uint nd = U32();
            var dims = new long[nd];
            for (int d = 0; d < nd; d++) dims[d] = (long)U64();
            var type = (T)U32();
            ulong off = U64();
            infos.Add((name, dims, type, off));
        }
        long align = Meta.TryGetValue("general.alignment", out var a) ? Convert.ToInt64(a) : 32;
        long dataStart = (pos + align - 1) / align * align;
        foreach (var (name, dims, type, off) in infos)
            Tensors[name] = new Tensor { Name = name, Dims = dims, Type = type, Data = basePtr + dataStart + (long)off };
    }

    object Value(uint type) => type switch
    {
        0 => basePtr[pos++],
        1 => (sbyte)basePtr[pos++],
        2 => (ushort)Read<ushort>(),
        3 => Read<short>(),
        4 => U32(),
        5 => Read<int>(),
        6 => Read<float>(),
        7 => basePtr[pos++] != 0,
        8 => Str(),
        9 => Array(),
        10 => U64(),
        11 => Read<long>(),
        12 => Read<double>(),
        _ => throw new InvalidDataException("Unbekannter GGUF-Typ " + type),
    };

    object Array()
    {
        uint t = U32();
        long n = (long)U64();
        if (t == 8)
        {
            var arr = new string[n];
            for (long i = 0; i < n; i++) arr[i] = Str();
            return arr;
        }
        if (t == 5 || t == 4)
        {
            var arr = new int[n];
            for (long i = 0; i < n; i++) arr[i] = Read<int>();
            return arr;
        }
        if (t == 6)
        {
            var arr = new float[n];
            for (long i = 0; i < n; i++) arr[i] = Read<float>();
            return arr;
        }
        var list = new object[n];
        for (long i = 0; i < n; i++) list[i] = Value(t);
        return list;
    }

    TV Read<TV>() where TV : unmanaged
    {
        TV v = *(TV*)(basePtr + pos);
        pos += sizeof(TV);
        return v;
    }

    uint U32() => Read<uint>();
    ulong U64() => Read<ulong>();

    string Str()
    {
        long n = (long)U64();
        var s = Encoding.UTF8.GetString(basePtr + pos, (int)n);
        pos += n;
        return s;
    }

    public string MetaStr(string key) => Meta.TryGetValue(key, out var v) ? v as string : null;

    public float MetaF(string key, float def) => Meta.TryGetValue(key, out var v) ? Convert.ToSingle(v) : def;

    public int MetaI(string key, int def) => Meta.TryGetValue(key, out var v) ? Convert.ToInt32(v) : def;

    /// <summary>Sucht einen Wert mit Architektur-Präfix, z.B. "{arch}.block_count".</summary>
    public int Arch(string key, int def) => MetaI(MetaStr("general.architecture") + "." + key, def);
    public float ArchF(string key, float def) => MetaF(MetaStr("general.architecture") + "." + key, def);

    public void Dispose()
    {
        view.SafeMemoryMappedViewHandle.ReleasePointer();
        view.Dispose();
        mmf.Dispose();
    }
}
