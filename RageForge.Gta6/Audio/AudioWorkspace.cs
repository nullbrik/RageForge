/* RAGEFORGE - Audio Workspace Files */

using System.Globalization;
using System.Text.Json;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Audio;

public static class AudioWorkspace
{
    public static string File(string indexDir, string archive, string kind) =>
        Path.Combine(AudioBankIndex.Folder(indexDir), $"{AudioBankIndex.Stem(archive)}.{kind}");

    public static string Hex(uint v) => v.ToString("x8", CultureInfo.InvariantCulture);

    public static uint ParseHex(string s) => uint.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    public static ulong ParseHex64(string s) => ulong.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(value));
    }

    private static T? Read<T>(string path) where T : class
    {
        if (!System.IO.File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<T>(System.IO.File.ReadAllBytes(path)); }
        catch (JsonException) { return null; }
    }

    public static void SaveContainers(string indexDir, string archive, SortedDictionary<ulong, Dictionary<uint, int>> c) =>
        Write(File(indexDir, archive, "containers.json"), c.ToDictionary(x => x.Key.ToString("x"), x => x.Value.ToDictionary(y => Hex(y.Key), y => y.Value)));

    public static SortedDictionary<ulong, Dictionary<uint, int>> LoadContainers(string indexDir, string archive)
    {
        var result = new SortedDictionary<ulong, Dictionary<uint, int>>();
        if (Read<Dictionary<string, Dictionary<string, int>>>(File(indexDir, archive, "containers.json")) is { } v)
            foreach (var (b, m) in v) result[ParseHex64(b)] = m.ToDictionary(x => ParseHex(x.Key), x => x.Value);
        return result;
    }

    public static void SaveGroups(string indexDir, string archive, IReadOnlyDictionary<uint, uint> g) =>
        Write(File(indexDir, archive, "groups.json"), g.ToDictionary(x => Hex(x.Key), x => Hex(x.Value)));

    public static Dictionary<uint, uint> LoadGroups(string indexDir, string archive) =>
        Read<Dictionary<string, string>>(File(indexDir, archive, "groups.json"))?.ToDictionary(x => ParseHex(x.Key), x => ParseHex(x.Value)) ?? [];

    public static void SaveVoices(string indexDir, string archive, IReadOnlyDictionary<uint, SortedDictionary<uint, (uint Container, ushort Takes)>> v) =>
        Write(File(indexDir, archive, "voices.json"), v.ToDictionary(x => Hex(x.Key), x => x.Value.ToDictionary(y => Hex(y.Key), y => new[] { Hex(y.Value.Container), y.Value.Takes.ToString(CultureInfo.InvariantCulture) })));

    public static Dictionary<uint, Dictionary<uint, (uint Container, ushort Takes)>> LoadVoices(string indexDir, string archive) =>
        Read<Dictionary<string, Dictionary<string, string[]>>>(File(indexDir, archive, "voices.json"))?
            .ToDictionary(x => ParseHex(x.Key), x => x.Value.ToDictionary(y => ParseHex(y.Key), y => (ParseHex(y.Value[0]), ushort.Parse(y.Value[1], CultureInfo.InvariantCulture)))) ?? [];

    public static void SaveObjects(string indexDir, string archive, IEnumerable<uint> hashes)
    {
        var p = File(indexDir, archive, "objects.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        var sorted = hashes.Distinct().Order().ToArray();
        var bytes = new byte[sorted.Length * 4];
        for (int i = 0; i < sorted.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(4 * i), sorted[i]);
        System.IO.File.WriteAllBytes(p, bytes);
    }

    public static HashSet<uint>? LoadObjects(string indexDir, string archive)
    {
        var p = File(indexDir, archive, "objects.bin");
        if (!System.IO.File.Exists(p)) return null;
        var b = System.IO.File.ReadAllBytes(p);
        var set = new HashSet<uint>(b.Length / 4);
        for (int i = 0; i + 4 <= b.Length; i += 4) set.Add(BitConverter.ToUInt32(b, i));
        return set;
    }

    public static void SaveStreamNames(string indexDir, string archive, SortedDictionary<ulong, SortedDictionary<uint, string>> n) =>
        Write(File(indexDir, archive, "stream_names.json"), n.ToDictionary(x => x.Key.ToString("x"), x => x.Value.ToDictionary(y => Hex(y.Key), y => y.Value)));

    public static SortedDictionary<ulong, SortedDictionary<uint, string>> LoadStreamNames(string indexDir, string archive)
    {
        var result = new SortedDictionary<ulong, SortedDictionary<uint, string>>();
        if (Read<Dictionary<string, Dictionary<string, string>>>(File(indexDir, archive, "stream_names.json")) is { } v)
            foreach (var (b, m) in v) result[ParseHex64(b)] = new SortedDictionary<uint, string>(m.ToDictionary(x => ParseHex(x.Key), x => x.Value));
        return result;
    }

    public static void SaveBankNames(string indexDir, string archive, IEnumerable<(ulong Offset, uint Container, string Name)> names) =>
        Write(File(indexDir, archive, "bank_names.json"), names.ToDictionary(x => x.Offset.ToString("x"), x => new[] { Hex(x.Container), x.Name }));

    public static Dictionary<ulong, (uint Container, string Name)> LoadBankNames(string indexDir, string archive) =>
        Read<Dictionary<string, string[]>>(File(indexDir, archive, "bank_names.json"))?.ToDictionary(x => ParseHex64(x.Key), x => (ParseHex(x.Value[0]), x.Value[1])) ?? [];

    public static void SaveGroupNames(string indexDir, IReadOnlyDictionary<uint, string> names) =>
        Write(Path.Combine(AudioBankIndex.Folder(indexDir), "group_names.json"), names.ToDictionary(x => Hex(x.Key), x => x.Value));

    public static Dictionary<uint, string> LoadGroupNames(string indexDir) =>
        Read<Dictionary<string, string>>(Path.Combine(AudioBankIndex.Folder(indexDir), "group_names.json"))?.ToDictionary(x => ParseHex(x.Key), x => x.Value) ?? [];

    public static Dictionary<uint, string> AllStreamNames(string indexDir, string archive, AudioBankIndex? banks)
    {
        var result = new Dictionary<uint, string>();
        foreach (var (_, m) in LoadStreamNames(indexDir, archive))
            foreach (var (id, n) in m) result.TryAdd(id, n);
        if (banks is not null)
            foreach (var b in banks.Banks)
                foreach (var (id, n) in b.Names) result[id] = n;
        return result;
    }

    public static bool IsMetaCandidate(IndexEntry e) =>
        e.Kind == ResourceKind.Bin && e.Sub.Length == 8 && uint.TryParse(e.Sub, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint s) && s is > 0 and < 4096;

    public static IEnumerable<string> AudioArchives(IEnumerable<IndexEntry> index) =>
        index.Where(e => e.Kind == ResourceKind.Audio).Select(e => e.Archive).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal);

    public static byte[]? ReadMeta(string gameRoot, IndexEntry e, IReadOnlyList<IndexEntry> sameArchiveByOffset, out IndexEntry? stitchedWith)
    {
        stitchedWith = null;
        byte[] b;
        try { b = e.ReadAll(Path.Combine(gameRoot, e.Archive)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
        if (!AudioMetaFile.Is(b)) return null;
        if (AudioMetaFile.Parse(b) is not null || e.Toc is not null) return b;
        ulong end = e.IsRaw ? e.Offset + e.Size : (e.Streams[^1].Offset + e.Streams[^1].Csize + 15) & ~15UL;
        IndexEntry? next = null;
        int lo = 0, hi = sameArchiveByOffset.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (sameArchiveByOffset[mid].Offset < end) lo = mid + 1; else hi = mid;
        }
        if (lo < sameArchiveByOffset.Count) next = sameArchiveByOffset[lo];
        if (next is null) return b;
        ulong gap = next.Offset - end;
        if (gap % 0x10000 != 0 || gap > 64 * 0x10000UL) return b;
        long dataEnd = 8 + BitConverter.ToUInt32(b, 4);
        if (b.Length < dataEnd) return b;
        byte[] tail;
        try { tail = next.ReadAll(Path.Combine(gameRoot, next.Archive)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return b; }
        var full = new byte[b.Length + (int)gap + tail.Length];
        b.CopyTo(full, 0);
        tail.CopyTo(full, b.Length + (int)gap);
        stitchedWith = next;
        return full;
    }
}
