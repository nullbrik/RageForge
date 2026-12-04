/* RAGEFORGE - Texture Dupes */

using System.Buffers.Binary;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Model;

public static class TextureDupes
{
    private const int MaxFileSize = 1 << 20;
    private const string CacheName = "texture_dupes.bin";
    private static ReadOnlySpan<byte> Magic => "EDUP"u8;

    public static Dictionary<ulong, ulong>? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || !data[..4].SequenceEqual(Magic)) return null;
        long count = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        if (count == 0 || 8 + count * 16 > data.Length) return null;
        var pairs = new Dictionary<ulong, ulong>((int)count);
        ulong previous = 0;
        for (int i = 0; i < count; i++)
        {
            ulong dropped = BinaryPrimitives.ReadUInt64LittleEndian(data[(8 + 16 * i)..]);
            ulong kept = BinaryPrimitives.ReadUInt64LittleEndian(data[(16 + 16 * i)..]);
            if (i > 0 && dropped <= previous) return null;
            previous = dropped;
            if (dropped != 0 && kept != 0 && dropped != kept) pairs[dropped] = kept;
        }
        return pairs;
    }

    public static Dictionary<ulong, ulong> Find(ReadOnlySpan<byte> data)
    {
        var all = new Dictionary<ulong, ulong>();
        int at = 0;
        while (at < data.Length)
        {
            int found = data[at..].IndexOf(Magic);
            if (found < 0) break;
            if (Parse(data[(at + found)..]) is { } table)
                foreach (var (dropped, kept) in table) all[dropped] = kept;
            at += found + 4;
        }
        return all;
    }

    public static bool HoldsTables(IndexEntry e) =>
        (e.Archive.Equals("textures.rpf", StringComparison.OrdinalIgnoreCase) || e.Archive.StartsWith("pack/", StringComparison.OrdinalIgnoreCase))
        && e.Kind is ResourceKind.Bin or ResourceKind.Xml or ResourceKind.Text && e.Size < MaxFileSize;

    public static Dictionary<ulong, ulong> Load(string gameRoot, IReadOnlyList<IndexEntry>? index = null, string? indexDir = null)
    {
        indexDir ??= GameIndexer.DefaultIndexDir;
        string cache = Path.Combine(indexDir, CacheName);
        if (ReadCache(cache) is { } cached) return cached;
        index ??= GameIndexer.LoadCached(gameRoot, indexDir);
        var all = new Dictionary<ulong, ulong>();
        foreach (var e in index.Where(HoldsTables))
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(gameRoot, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            foreach (var (dropped, kept) in Find(data)) all[dropped] = kept;
        }
        if (all.Count > 0) WriteCache(cache, all);
        return all;
    }

    private static Dictionary<ulong, ulong>? ReadCache(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var data = File.ReadAllBytes(path);
            return Parse(data);
        }
        catch (IOException) { return null; }
    }

    private static void WriteCache(string path, Dictionary<ulong, ulong> pairs)
    {
        try
        {
            var sorted = pairs.OrderBy(p => p.Key).ToList();
            var data = new byte[8 + 16 * sorted.Count];
            Magic.CopyTo(data);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(8 + 16 * i), sorted[i].Key);
                BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(16 + 16 * i), sorted[i].Value);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }
        catch (IOException) { }
    }
}
