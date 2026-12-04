/* RAGEFORGE - Audio Metadata Files */

using System.Buffers.Binary;

namespace RageForge.Gta6.Audio;

public static class AudioSchema
{
    public const uint Magic = 0x045a_88ea;
    public const uint Speech = 18;
    public const uint ModularSynth = 20;
    public const uint Curves = 25;
    public const uint Config = 26;
    public const uint Categories = 41;
    public const uint Mixer = 61;
    public const uint Music = 86;
    public const uint Sounds = 166;
    public const uint GameObjects = 581;

    public static string Name(uint schema) => schema switch
    {
        Speech => "speech",
        ModularSynth => "modular_synth",
        Curves => "curves",
        Config => "config",
        Categories => "categories",
        Mixer => "dynamic_mixer",
        Music => "music",
        Sounds => "sounds",
        GameObjects => "game_objects",
        _ => $"schema_{schema}",
    };
}

public sealed class AudioWave(uint container, uint stream)
{
    public uint Container { get; } = container;
    public uint Stream { get; } = stream;
    public ulong? Bank { get; set; }
}

public sealed class AudioObject
{
    public required uint Hash { get; init; }
    public required int Offset { get; init; }
    public required int Size { get; init; }
    public required byte Class { get; init; }
    public AudioWave? Wave { get; set; }
    public List<uint> Children { get; } = [];
    public List<uint> Refs { get; } = [];
    public List<(ulong Bank, uint Stream)> Streams { get; set; } = [];
    public SortedDictionary<string, object>? Header { get; set; }
    public int BodyAt { get; set; } = -1;
    public Dictionary<string, object?>? Fields { get; set; }
}

public sealed class AudioMetaFile
{
    public required byte[] Bytes { get; init; }
    public required uint Schema { get; init; }
    public required int DataLength { get; init; }
    public required uint[] TableCounts { get; init; }
    public required List<AudioObject> Objects { get; init; }
    public required int IndexEnd { get; init; }

    private Dictionary<uint, int>? _byHash;

    public Dictionary<uint, int> ByHash
    {
        get
        {
            if (_byHash is null)
            {
                _byHash = new Dictionary<uint, int>(Objects.Count);
                for (int i = 0; i < Objects.Count; i++) _byHash.TryAdd(Objects[i].Hash, i);
            }
            return _byHash;
        }
    }

    public ReadOnlySpan<byte> Data => Bytes.AsSpan(8, DataLength);

    public ReadOnlySpan<byte> Body(AudioObject o) => Bytes.AsSpan(8 + o.Offset, o.Size);

    public SortedDictionary<byte, int> Classes()
    {
        var c = new SortedDictionary<byte, int>();
        foreach (var o in Objects) c[o.Class] = c.GetValueOrDefault(o.Class) + 1;
        return c;
    }

    private static readonly byte[] NoHeader = [17, 49, 56, 57];

    public static uint SchemaOf(ReadOnlySpan<byte> b) => b.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(b) : 0;

    public static bool Is(ReadOnlySpan<byte> b) =>
        b.Length >= 16 && BinaryPrimitives.ReadUInt32LittleEndian(b[8..]) == AudioSchema.Magic &&
        (long)BinaryPrimitives.ReadUInt32LittleEndian(b[4..]) + 8 <= b.Length;

    public static AudioMetaFile? Parse(byte[] b, ISet<uint>? streams = null)
    {
        if (!Is(b)) return null;
        uint U(int o) => o >= 0 && o + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o)) : throw new InvalidDataException($"truncated at 0x{o:x}");
        try
        {
            uint schema = U(0);
            int dataLen = (int)U(4);
            long p = 8L + dataLen;
            var counts = new uint[2];
            for (int t = 0; t < 2; t++)
            {
                uint len = U((int)p);
                if (len < 4 || p + 4 + len > b.Length) return null;
                counts[t] = U((int)p + 4);
                p += 4 + len;
            }
            int n = (int)U((int)p);
            if (n < 0 || n > 1 << 20 || p + 4 + 8L * n > b.Length) return null;
            var idx = new (uint Hash, int Offset)[n];
            for (int i = 0; i < n; i++)
            {
                idx[i] = (U((int)p + 4 + 8 * i), (int)U((int)p + 8 + 8 * i));
                if ((uint)idx[i].Offset >= (uint)dataLen) return null;
            }
            int indexEnd = (int)(p + 4 + 8L * n);
            var offsets = idx.Select(x => x.Offset).Distinct().Order().ToArray();
            Array.Sort(idx, (x, y) => x.Offset.CompareTo(y.Offset));
            var objects = new List<AudioObject>(n);
            foreach (var (h, o) in idx)
            {
                int k = Array.BinarySearch(offsets, o);
                int next = k + 1 < offsets.Length ? offsets[k + 1] : dataLen;
                objects.Add(new AudioObject { Hash = h, Offset = o, Size = next - o, Class = b[8 + o] });
            }
            var file = new AudioMetaFile { Bytes = b, Schema = schema, DataLength = dataLen, TableCounts = counts, Objects = objects, IndexEnd = indexEnd };
            if (schema == AudioSchema.Sounds) file.DecodeSounds(streams);
            return file;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static int? FieldSize(int i, int j) => (i, j) switch
    {
        (1, 0) => 8,
        (1, 1) or (2, 4) or (2, 5) or (3, 2) or (4, 0) or (4, 5) or (5, >= 1 and <= 4) or (5, 6) or (5, 7) or (6, >= 0 and <= 3) or (6, 5) or (7, 1) or (7, >= 4 and <= 6) => 4,
        (0, 1) or (0, 3) => 3,
        (3, 7) or (4, 2) or (4, 6) or (4, 7) or (5, 0) => 1,
        (1, >= 2 and <= 6) or (2, >= 0 and <= 3) or (2, 6) or (2, 7) or (3, 0) or (3, 1) or (3, >= 3 and <= 6) or (4, 1) => 2,
        _ => null,
    };

    public static (SortedDictionary<string, object> Fields, int End)? SoundHeader(ReadOnlySpan<byte> d)
    {
        if (d.Length < 2) return null;
        byte f = d[1];
        var masks = new List<int>();
        for (int i = 0; i < 8; i++) if ((f >> i & 1) != 0) masks.Add(i);
        int p = 2 + masks.Count;
        if (p > d.Length) return null;
        var output = new SortedDictionary<string, object>(StringComparer.Ordinal);
        var nested = new List<(int Bit, byte Mask)>();
        for (int k = 0; k < masks.Count; k++)
        {
            int i = masks[k];
            byte m = d[2 + k];
            for (int j = 0; j < 8; j++)
            {
                if ((m >> j & 1) == 0) continue;
                if (i == 0 && (j == 0 || j == 2))
                {
                    if (p >= d.Length) return null;
                    nested.Add((j, d[p++]));
                    continue;
                }
                if (FieldSize(i, j) is not { } n || p + n > d.Length) return null;
                var v = d.Slice(p, n);
                output[$"{i}.{j}"] = n switch
                {
                    1 => v[0],
                    2 => BinaryPrimitives.ReadInt16LittleEndian(v),
                    _ => Convert.ToHexStringLower([.. v.ToArray().Reverse()]),
                };
                p += n;
            }
        }
        foreach (var (j, m) in nested)
            for (int k = 0; k < 8; k++)
            {
                if ((m >> k & 1) == 0) continue;
                if (p + 2 > d.Length) return null;
                output[$"0.{j}.{k}"] = BinaryPrimitives.ReadInt16LittleEndian(d[p..]);
                p += 2;
            }
        return (output, p);
    }

    private static List<(int At, uint[] Refs)> TailLists(ReadOnlySpan<byte> d, int minP, uint max)
    {
        var result = new List<(int, uint[])>();
        for (int n = 0; n < 64; n++)
        {
            int p = d.Length - 4 * n - 1;
            if (p < 0 || p < minP) break;
            if (d[p] != n) continue;
            var r = new uint[n];
            bool ok = true;
            for (int i = 0; i < n; i++)
            {
                r[i] = BinaryPrimitives.ReadUInt32LittleEndian(d[(p + 1 + 4 * i)..]);
                if (r[i] >= max) { ok = false; break; }
            }
            if (ok) result.Add((p, r));
        }
        return result;
    }

    private static int[] FixedRefs(byte cls) => cls switch
    {
        1 => [6],
        2 => [56],
        3 => [29, 33],
        5 => [0, 4, 8],
        9 => [20],
        10 or 28 => [0, 4],
        19 => [33],
        20 or 27 or 29 or 30 or 31 or 36 or 40 or 48 => [0],
        35 => [0, 4],
        38 => [8],
        41 => [0, 6, 12],
        46 => [9],
        53 => [12, 20],
        56 => [6, 10],
        61 or 62 or 64 => [0],
        68 => [14],
        _ => [],
    };

    private void DecodeSounds(ISet<uint>? streams)
    {
        uint max = (uint)Objects.Count;
        foreach (var o in Objects)
        {
            var d = Body(o);
            static uint At(ReadOnlySpan<byte> s, int p) => BinaryPrimitives.ReadUInt32LittleEndian(s[p..]);
            if (o.Class >= 50 && d.Length >= 5)
            {
                o.Header = new SortedDictionary<string, object>(StringComparer.Ordinal) { ["flags"] = At(d, 1).ToString("x8") };
                o.BodyAt = 5;
            }
            else if (Array.IndexOf(NoHeader, o.Class) < 0 && SoundHeader(d) is var (h, end))
            {
                o.Header = h;
                o.BodyAt = end;
            }
            if (o.BodyAt >= 0)
            {
                var body = d[o.BodyAt..];
                uint? Get(ReadOnlySpan<byte> s, int p) => p >= 0 && p + 4 <= s.Length ? At(s, p) : null;
                var kids = new List<uint>();
                if (o.Class == 54 && body.Length == 23)
                {
                    o.Fields = new Dictionary<string, object?>
                    {
                        ["name"] = At(body, 0).ToString("x8"),
                        ["group"] = At(body, 4).ToString("x8"),
                        ["count"] = body[8],
                        ["weight"] = BinaryPrimitives.ReadSingleLittleEndian(body[9..]),
                        ["hash_a"] = At(body, 13) != 0 ? At(body, 13).ToString("x8") : null,
                        ["hash_b"] = At(body, 17) != 0 ? At(body, 17).ToString("x8") : null,
                        ["tail"] = BinaryPrimitives.ReadUInt16LittleEndian(body[21..]),
                    };
                }
                if (o.Class == 56 && body.Length == 14)
                    o.Fields = new Dictionary<string, object?> { ["count"] = body[0], ["hash"] = At(body, 2).ToString("x8") };
                if (o.Class == 16 && body.Length >= 23)
                {
                    for (int c = 0; c <= 40; c++)
                    {
                        if (body.Length < c + 2 || body[^(c + 1)] != c || body[^(c + 2)] != 2) continue;
                        var slots = new List<object?>();
                        foreach (byte x in body[^c..]) slots.Add(x == 0xff ? null : x);
                        o.Fields = new Dictionary<string, object?>
                        {
                            ["k"] = body[1],
                            ["hashes"] = new[] { At(body, 2).ToString("x8"), At(body, 6).ToString("x8"), At(body, 10).ToString("x8") },
                            ["bits"] = body[14],
                            ["mask"] = At(body, 15).ToString("x8"),
                            ["value"] = At(body, 19),
                            ["slots"] = slots,
                        };
                        break;
                    }
                }
                int? U16(ReadOnlySpan<byte> s, int p) => p + 2 <= s.Length ? BinaryPrimitives.ReadUInt16LittleEndian(s[p..]) : null;
                if (o.Class == 51)
                {
                    if (U16(body, 0) is { } n && 2 + 4 * n == body.Length)
                        for (int i = 0; i < n; i++) kids.Add(At(body, 2 + 4 * i));
                }
                else if (o.Class == 52)
                {
                    if (U16(body, 2) is { } n && 4 + 8 * n == body.Length)
                        for (int i = 0; i < 2 * n; i++) kids.Add(At(body, 4 + 4 * i));
                }
                else if (o.Class == 24)
                {
                    for (int n = 1; n <= 64; n++)
                    {
                        if (body.Length <= 4 * n || body[body.Length - 4 * n - 1] != n) continue;
                        int s = body.Length - 4 * n;
                        for (int i = 0; i < n; i++) kids.Add(At(body, s + 4 * i));
                        break;
                    }
                }
                else if (o.Class == 15)
                {
                    int p = 7 + (body.Length > 6 ? body[6] : 0);
                    int n = p < body.Length ? body[p] : 0;
                    p++;
                    if (p + 9 * n == body.Length)
                        for (int i = 0; i < n; i++) kids.Add(At(body, p + 9 * i));
                }
                else
                {
                    var fixedRefs = FixedRefs(o.Class);
                    var v = new List<uint>();
                    bool ok = true;
                    foreach (int p in fixedRefs)
                    {
                        if (Get(body, p) is not { } x || (x >= max && x != uint.MaxValue)) { ok = false; break; }
                        v.Add(x);
                    }
                    if (ok) kids.AddRange(v);
                }
                if (kids.TrueForAll(x => x < max || x == uint.MaxValue))
                    foreach (uint x in kids) if (x < max) o.Children.Add(Objects[(int)x].Hash);
            }
            switch (o.Class)
            {
                case 12:
                    {
                        var ts = TailLists(d, 12, max);
                        int pick = -1;
                        for (int i = ts.Count - 1; i >= 0 && streams is not null; i--)
                            if (streams.Contains(At(d, ts[i].At - 6) & 0x1FFF_FFFF)) { pick = i; break; }
                        if (pick < 0) pick = ts.Count - 1;
                        if (pick >= 0)
                        {
                            var (p, r) = ts[pick];
                            o.Wave = new AudioWave(At(d, p - 10), At(d, p - 6) & 0x1FFF_FFFF);
                            o.Refs.Clear();
                            foreach (uint x in r) o.Refs.Add(Objects[(int)x].Hash);
                        }
                        break;
                    }
                case 14 or 7 or 8:
                    {
                        var ts = TailLists(d, 2, max);
                        if (ts.Count > 0)
                        {
                            o.Children.Clear();
                            foreach (uint x in ts[^1].Refs) o.Children.Add(Objects[(int)x].Hash);
                        }
                        break;
                    }
                case 6 when d.Length >= 14:
                    {
                        uint c = At(d, d.Length - 12);
                        if (c < max)
                        {
                            o.Children.Clear();
                            o.Children.Add(Objects[(int)c].Hash);
                        }
                        break;
                    }
                case 49 when d.Length >= 7:
                    {
                        int n = BinaryPrimitives.ReadUInt16LittleEndian(d[5..]);
                        if (7 + 12 * n != d.Length) break;
                        var kids = new List<uint>();
                        for (int i = 0; i < n; i++) kids.Add(At(d, 7 + 12 * i + 4));
                        if (!kids.TrueForAll(x => x < max || x == uint.MaxValue)) break;
                        o.Children.Clear();
                        foreach (uint x in kids) if (x < max) o.Children.Add(Objects[(int)x].Hash);
                        break;
                    }
            }
        }
    }

    public Dictionary<uint, uint> StreamingDurations()
    {
        var result = new Dictionary<uint, uint>();
        if (Schema != AudioSchema.Sounds) return result;
        foreach (var o in Objects)
        {
            if (o.Class != 8) continue;
            var d = Body(o);
            if (SoundHeader(d) is not var (_, end)) continue;
            var body = d[end..];
            if (body.Length < 10) continue;
            uint ms = BinaryPrimitives.ReadUInt32LittleEndian(body);
            if (ms > 0) result[o.Hash] = ms;
        }
        return result;
    }

    public (int InBank, int Waves) Link(IReadOnlyList<(ulong Offset, HashSet<uint> Ids)> banks)
    {
        var byContainer = new Dictionary<uint, HashSet<uint>>();
        foreach (var o in Objects)
            if (o.Wave is { } w)
            {
                if (!byContainer.TryGetValue(w.Container, out var set)) byContainer[w.Container] = set = [];
                set.Add(w.Stream);
            }
        var bankOf = new Dictionary<uint, int>();
        foreach (var (c, waves) in byContainer)
        {
            int best = -1, bestCount = 0;
            for (int i = 0; i < banks.Count; i++)
            {
                int k = 0;
                foreach (uint w in waves) if (banks[i].Ids.Contains(w)) k++;
                if (k > bestCount || (k == bestCount && k > 0 && banks[i].Offset < banks[best].Offset)) { best = i; bestCount = k; }
            }
            if (bestCount > 0) bankOf[c] = best;
        }
        int ok = 0, all = 0;
        foreach (var o in Objects)
        {
            if (o.Wave is not { } w) continue;
            all++;
            if (bankOf.TryGetValue(w.Container, out int i) && banks[i].Ids.Contains(w.Stream))
            {
                w.Bank = banks[i].Offset;
                ok++;
            }
        }
        var memo = new List<(ulong, uint)>?[Objects.Count];
        var stack = new HashSet<int>();
        List<(ulong, uint)> Walk(int i)
        {
            if (memo[i] is { } m) return m;
            if (stack.Contains(i) || stack.Count > 64) return [];
            stack.Add(i);
            var o = Objects[i];
            var s = new SortedSet<(ulong, uint)>();
            if (o.Wave is { Bank: { } b } w) s.Add((b, w.Stream));
            foreach (uint c in o.Children)
                if (ByHash.TryGetValue(c, out int j)) s.UnionWith(Walk(j));
            stack.Remove(i);
            var r = s.ToList();
            memo[i] = r;
            return r;
        }
        for (int i = 0; i < Objects.Count; i++) Objects[i].Streams = Walk(i);
        return (ok, all);
    }

    public Dictionary<uint, List<(uint Container, uint Stream)>> TreeWaves(IEnumerable<uint> roots)
    {
        var result = new Dictionary<uint, List<(uint, uint)>>();
        foreach (uint root in roots)
        {
            if (!ByHash.ContainsKey(root)) continue;
            var waves = new List<(uint, uint)>();
            var seen = new HashSet<uint>();
            var stack = new Stack<(uint Hash, int Depth)>();
            stack.Push((root, 0));
            while (stack.TryPop(out var top))
            {
                if (top.Depth > 10 || !seen.Add(top.Hash) || !ByHash.TryGetValue(top.Hash, out int i)) continue;
                var o = Objects[i];
                if (o.Wave is { } w && !waves.Contains((w.Container, w.Stream))) waves.Add((w.Container, w.Stream));
                for (int k = o.Children.Count - 1; k >= 0; k--) stack.Push((o.Children[k], top.Depth + 1));
            }
            if (waves.Count > 0) result[root] = waves;
        }
        return result;
    }
}
