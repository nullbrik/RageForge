/* RAGEFORGE - Speech Metadata */

using System.Buffers.Binary;
using System.Text;

namespace RageForge.Gta6.Audio;

public readonly record struct VoiceContext(uint Context, ushort BankRef, uint Container, ushort Takes);

public sealed record VoiceTable(uint Voice, List<VoiceContext> Contexts, List<(uint Context, uint Count)> Extra)
{
    public long TotalTakes => Contexts.Sum(c => (long)c.Takes);
}

public readonly record struct SpeechTarget(uint Voice, uint Context, uint Variation);

public sealed record ContextVoiceList(uint Key, ushort[] Voices);

public sealed record VariationSet(uint Key, List<SpeechTarget> Entries);

public sealed record ExchangeRule(uint Key, uint SourceVoice, uint SourceContext, List<SpeechTarget> Targets);

public sealed record SpeechRefList(uint Key, uint Voice, uint Context, uint[] Refs);

public sealed record OffsetTable(uint Key, int Entries, int Bytes);

public sealed class SpeechFile
{
    public SortedDictionary<ushort, uint> BankRefs { get; } = [];
    public List<VoiceTable> Voices { get; } = [];
    public List<ContextVoiceList> ContextLists { get; } = [];
    public List<VariationSet> Variations { get; } = [];
    public List<ExchangeRule> Exchanges { get; } = [];
    public List<SpeechRefList> RefLists { get; } = [];
    public List<OffsetTable> OffsetTables { get; } = [];
    public int Other { get; set; }
    public int Total { get; set; }
}

public static class SpeechMeta
{
    public static uint ContextHash(string name)
    {
        uint h = 0;
        foreach (char ch in name)
        {
            h += char.ToLowerInvariant(ch);
            h += h << 10;
            h ^= h >> 6;
        }
        return h;
    }

    private static uint U32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
    private static ushort U16(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt16LittleEndian(b[o..]);

    public static SpeechFile? Decode(AudioMetaFile m)
    {
        if (m.Schema != AudioSchema.Speech) return null;
        var f = new SpeechFile { Total = m.Objects.Count };
        foreach (var o in m.Objects)
        {
            var d = m.Body(o);
            if (o.Hash < 65536 && d.Length == 5 && d[0] == 2) f.BankRefs[(ushort)o.Hash] = U32(d, 1);
        }
        foreach (var o in m.Objects)
        {
            var d = m.Body(o);
            if (o.Offset == 0 && d.Length == 4 && U32(d, 0) == AudioSchema.Magic) continue;
            if (o.Hash < 65536 && d.Length == 5 && d[0] == 2) continue;
            if (Voice(o.Hash, d, f.BankRefs) is { } v) { f.Voices.Add(v); continue; }
            if (d.Length >= 21 && d[8] > 0 && d.Length == 9 + 12 * d[8] && Targets(d, 9, d[8]) is { } ex)
            {
                f.Exchanges.Add(new ExchangeRule(o.Hash, U32(d, 0), U32(d, 4), ex));
                continue;
            }
            if (d.Length >= 13 && d[0] > 0 && d.Length == 1 + 12 * d[0] && Targets(d, 1, d[0]) is { } vs)
            {
                f.Variations.Add(new VariationSet(o.Hash, vs));
                continue;
            }
            if (d.Length >= 3 && d[0] > 0 && d.Length == 1 + 2 * d[0])
            {
                var list = new ushort[d[0]];
                for (int k = 0; k < list.Length; k++) list[k] = U16(d, 1 + 2 * k);
                f.ContextLists.Add(new ContextVoiceList(o.Hash, list));
                continue;
            }
            if (d.Length >= 13 && d[8] > 0 && d.Length == 9 + 4 * d[8])
            {
                var refs = new uint[d[8]];
                for (int k = 0; k < refs.Length; k++) refs[k] = U32(d, 9 + 4 * k);
                f.RefLists.Add(new SpeechRefList(o.Hash, U32(d, 0), U32(d, 4), refs));
                continue;
            }
            if (d.Length >= 1024 && d.Length % 4 == 0)
            {
                int words = d.Length / 4, inRange = 0;
                for (int k = 0; k < words; k++) if (U32(d, 4 * k) < (uint)m.DataLength) inRange++;
                if (inRange * 100L >= words * 99L)
                {
                    f.OffsetTables.Add(new OffsetTable(o.Hash, words, d.Length));
                    continue;
                }
            }
            f.Other++;
        }
        return f;
    }

    private static List<SpeechTarget>? Targets(ReadOnlySpan<byte> d, int at, int n)
    {
        var list = new List<SpeechTarget>(n);
        for (int k = 0; k < n; k++)
        {
            int e = at + 12 * k;
            uint variation = U32(d, e + 8);
            if (variation > 10_000) return null;
            list.Add(new SpeechTarget(U32(d, e), U32(d, e + 4), variation));
        }
        return list;
    }

    private static VoiceTable? Voice(uint hash, ReadOnlySpan<byte> d, IReadOnlyDictionary<ushort, uint> banks)
    {
        if (d.Length < 16 || banks.Count == 0) return null;
        long n = U32(d, 0);
        long extAt = 4 + 8 * n;
        if (n is <= 0 or > 50_000 || extAt + 4 > d.Length) return null;
        long nExt = U32(d, (int)extAt);
        if (extAt + 4 + 8 * nExt != d.Length) return null;
        var contexts = new List<VoiceContext>((int)n);
        uint? last = null;
        for (int k = 0; k < n; k++)
        {
            int e = 4 + 8 * k;
            uint ctx = U32(d, e);
            ushort bankRef = U16(d, e + 4);
            if (!banks.TryGetValue(bankRef, out uint container) || (last is { } l && ctx <= l)) return null;
            last = ctx;
            contexts.Add(new VoiceContext(ctx, bankRef, container, U16(d, e + 6)));
        }
        var extra = new List<(uint, uint)>((int)nExt);
        for (int k = 0; k < nExt; k++)
        {
            int e = (int)extAt + 4 + 8 * k;
            extra.Add((U32(d, e), U32(d, e + 4)));
        }
        return new VoiceTable(hash, contexts, extra);
    }

    public static Dictionary<uint, SortedDictionary<uint, (uint Container, ushort Takes)>> Voices(SpeechFile f)
    {
        var result = new Dictionary<uint, SortedDictionary<uint, (uint, ushort)>>();
        foreach (var v in f.Voices)
            result[v.Voice] = new SortedDictionary<uint, (uint, ushort)>(v.Contexts.ToDictionary(c => c.Context, c => (c.Container, c.Takes)));
        return result;
    }

    public static bool IsWaveSlots(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 32 || raw.Length > 256 * 1024) return false;
        foreach (byte b in raw) if (b != 0 && (b < 0x20 || b >= 0x7f)) return false;
        return raw.IndexOf("WaveSlotsList"u8) >= 0;
    }

    public static List<string> WaveSlots(ReadOnlySpan<byte> raw)
    {
        var slots = new List<string>();
        foreach (var part in Encoding.ASCII.GetString(raw).Split('\0'))
            if (part.Length > 0) slots.Add(part);
        return slots;
    }
}
