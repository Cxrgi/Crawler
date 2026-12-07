using System.Text;
using System.Text.RegularExpressions;

namespace Crawler.Brain;

/// <summary>
/// Tokenizer aus der GGUF-Datei: Byte-Level-BPE (GPT-2/Qwen/Llama 3) oder SentencePiece (Gemma).
/// </summary>
public sealed class Tokenizer
{
    readonly string[] tokens;
    readonly Dictionary<string, int> ids = new();
    readonly Dictionary<(string, string), int> ranks = new();
    readonly Dictionary<string, int> special = new();
    readonly Regex pre;
    static readonly Dictionary<char, byte> CharToByte = new();
    static readonly char[] ByteToChar = BuildByteMap(CharToByte);
    readonly Dictionary<string, int[]> cache = new();
    public int Eos, Bos = -1;
    readonly bool spm;
    readonly float[] scores;
    public readonly HashSet<int> StopTokens = new();

    public Tokenizer(Gguf g)
    {
        tokens = (string[])g.Meta["tokenizer.ggml.tokens"];
        spm = g.MetaStr("tokenizer.ggml.model") == "llama";
        if (spm) scores = (float[])g.Meta["tokenizer.ggml.scores"];
        for (int i = 0; i < tokens.Length; i++) ids.TryAdd(tokens[i], i);
        if (g.Meta.TryGetValue("tokenizer.ggml.merges", out var m))
        {
            var merges = (string[])m;
            for (int i = 0; i < merges.Length; i++)
            {
                int sp = merges[i].IndexOf(' ', 1);
                ranks[(merges[i][..sp], merges[i][(sp + 1)..])] = i;
            }
        }
        var types = g.Meta.TryGetValue("tokenizer.ggml.token_type", out var tt) ? (int[])tt : null;
        for (int i = 0; i < tokens.Length; i++)
            if (((types != null && (types[i] == 3 || types[i] == 4)) || (tokens[i].StartsWith("<|") && tokens[i].EndsWith("|>")))
                && tokens[i].StartsWith('<') && tokens[i].EndsWith('>') && tokens[i].Length > 2)
                special[tokens[i]] = i;
        Eos = g.MetaI("tokenizer.ggml.eos_token_id", -1);
        Bos = g.Meta.ContainsKey("tokenizer.ggml.bos_token_id") && g.Meta.TryGetValue("tokenizer.ggml.add_bos_token", out var ab) && ab is bool b && b
            ? g.MetaI("tokenizer.ggml.bos_token_id", -1) : -1;
        if (Eos >= 0) StopTokens.Add(Eos);
        foreach (var s in new[] { "<end_of_turn>", "<|im_end|>", "<|eot_id|>", "<|end_of_text|>", "<|endoftext|>", "<end_of_turn>", "<|end|>", "<|return|>" })
            if (special.TryGetValue(s, out int id)) StopTokens.Add(id);
        string preName = g.MetaStr("tokenizer.ggml.pre") ?? "";
        // Vor-Zerlegung in Wortstücke (Qwen2/Llama-3-Muster)
        string pat = @"(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?\p{L}+|\p{N}{1,3}| ?[^\s\p{L}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+";
        if (preName.StartsWith("qwen")) pat = @"(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?\p{L}+|\p{N}| ?[^\s\p{L}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+";
        pre = new Regex(pat, RegexOptions.Compiled);
    }

    public int Vocab => tokens.Length;

    static char[] BuildByteMap(Dictionary<char, byte> rev)
    {
        var bs = new List<int>();
        for (int b = '!'; b <= '~'; b++) bs.Add(b);
        for (int b = 0xA1; b <= 0xAC; b++) bs.Add(b);
        for (int b = 0xAE; b <= 0xFF; b++) bs.Add(b);
        var cs = new List<int>(bs);
        int n = 0;
        for (int b = 0; b < 256; b++)
            if (!bs.Contains(b))
            {
                bs.Add(b);
                cs.Add(256 + n++);
            }
        var map = new char[256];
        for (int i = 0; i < bs.Count; i++)
        {
            map[bs[i]] = (char)cs[i];
            rev[(char)cs[i]] = (byte)bs[i];
        }
        return map;
    }

    /// <summary>Text → Token. Spezialtokens wie &lt;|im_start|&gt; werden als solche erkannt.</summary>
    public List<int> Encode(string text, bool addBos = true)
    {
        var res = new List<int>();
        if (Bos >= 0 && addBos) res.Add(Bos);
        int i = 0;
        while (i < text.Length)
        {
            int next = text.IndexOf('<', i);
            int sid = -1, slen = 0;
            while (next >= 0)
            {
                foreach (var (s, id) in special)
                    if (string.CompareOrdinal(text, next, s, 0, s.Length) == 0 && s.Length > slen)
                    {
                        sid = id;
                        slen = s.Length;
                    }
                if (sid >= 0) break;
                next = text.IndexOf('<', next + 1);
            }
            int end = sid >= 0 ? next : text.Length;
            if (end > i) EncodeOrdinary(text[i..end], res);
            if (sid < 0) break;
            res.Add(sid);
            i = next + slen;
        }
        return res;
    }

    void EncodeOrdinary(string text, List<int> res)
    {
        if (spm)
        {
            EncodeSpm(text, res);
            return;
        }
        foreach (Match m in pre.Matches(text))
        {
            var piece = m.Value;
            if (!cache.TryGetValue(piece, out var toks))
            {
                toks = Bpe(piece);
                if (cache.Count < 20000) cache[piece] = toks;
            }
            res.AddRange(toks);
        }
    }

    /// <summary>SentencePiece-BPE: Paare mit dem höchsten Wert zusammenfügen, Rest als Bytes.</summary>
    void EncodeSpm(string text, List<int> res)
    {
        text = text.Replace(' ', '\u2581');
        var sym = new List<string>();
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length)
            {
                sym.Add(text.Substring(i, 2));
                i++;
            }
            else sym.Add(text[i].ToString());
        }
        while (sym.Count > 1)
        {
            int best = -1;
            float bestScore = float.MinValue;
            for (int k = 0; k < sym.Count - 1; k++)
                if (ids.TryGetValue(sym[k] + sym[k + 1], out int id) && scores[id] > bestScore)
                {
                    bestScore = scores[id];
                    best = k;
                }
            if (best < 0) break;
            sym[best] += sym[best + 1];
            sym.RemoveAt(best + 1);
        }
        foreach (var s in sym)
        {
            if (ids.TryGetValue(s, out int id)) res.Add(id);
            else
                foreach (byte b in Encoding.UTF8.GetBytes(s))
                    res.Add(ids.TryGetValue($"<0x{b:X2}>", out int bid) ? bid : 0);
        }
    }

    int[] Bpe(string piece)
    {
        var bytes = Encoding.UTF8.GetBytes(piece);
        var parts = bytes.Select(b => ByteToChar[b].ToString()).ToList();
        while (parts.Count > 1)
        {
            int best = -1, bestRank = int.MaxValue;
            for (int k = 0; k < parts.Count - 1; k++)
                if (ranks.TryGetValue((parts[k], parts[k + 1]), out int r) && r < bestRank)
                {
                    bestRank = r;
                    best = k;
                }
            if (best < 0) break;
            parts[best] += parts[best + 1];
            parts.RemoveAt(best + 1);
        }
        var outp = new int[parts.Count];
        for (int k = 0; k < parts.Count; k++) outp[k] = ids.TryGetValue(parts[k], out int id) ? id : 0;
        return outp;
    }

    /// <summary>Token → Bytes (UTF-8, ggf. unvollständige Zeichen).</summary>
    public byte[] Bytes(int id)
    {
        var s = tokens[id];
        if (special.ContainsKey(s)) return Array.Empty<byte>();
        if (spm)
        {
            if (s.Length == 6 && s.StartsWith("<0x") && s.EndsWith('>')) return new[] { Convert.ToByte(s.Substring(3, 2), 16) };
            return Encoding.UTF8.GetBytes(s.Replace('\u2581', ' '));
        }
        var b = new byte[s.Length];
        int n = 0;
        foreach (char c in s)
            if (CharToByte.TryGetValue(c, out byte v)) b[n++] = v;
        return b.AsSpan(0, n).ToArray();
    }

    public bool IsSpecial(int id) => special.ContainsKey(tokens[id]);
    public string Raw(int id) => tokens[id];
}
