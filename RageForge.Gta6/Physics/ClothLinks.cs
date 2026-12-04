/* RAGEFORGE - Garment Cloth Links */

using System.Buffers.Binary;
using System.Collections.Concurrent;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Physics;

public sealed record AssetDependencies(ulong[] Cloth, ulong[] Others);

public sealed class GarmentCloth
{
    public required string Garment { get; init; }
    public IndexEntry? Drawable { get; set; }
    public List<IndexEntry> Cloth { get; } = [];
    public List<IndexEntry> Volumes { get; } = [];
    public IndexEntry? BipedBounds { get; set; }
}

public sealed class ClothLinks
{
    public const string BipedPrefix = "char_bipedbounds_";
    private const string Archive = "packs.rpf";
    private const int CacheVersion = 1;

    public Dictionary<string, GarmentCloth> ByGarment { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int BipedBounds { get; private set; }
    public int BipedBoundsMatched { get; private set; }
    public int SoftCloth { get; private set; }
    public int EnvironmentCloth { get; private set; }
    public int EnvironmentAssets { get; private set; }
    public int VolumeSets { get; private set; }
    public int DependencyRecords { get; private set; }

    public GarmentCloth? Of(string garment) => ByGarment.GetValueOrDefault(garment);

    public static (string Sex, string Garment)? ParseBipedName(string name)
    {
        if (!name.StartsWith(BipedPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        var rest = name[BipedPrefix.Length..];
        if (rest.StartsWith("female_", StringComparison.OrdinalIgnoreCase)) return ("female", rest[7..]);
        if (rest.StartsWith("male_", StringComparison.OrdinalIgnoreCase)) return ("male", rest[5..]);
        return null;
    }

    public static Dictionary<ulong, AssetDependencies> ParseDependencyTable(ReadOnlySpan<byte> b)
    {
        var result = new Dictionary<ulong, AssetDependencies>();
        if (b.Length < 0x60) return result;
        int groups = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[0x10..]);
        if (groups is 0 or > 4096 || BinaryPrimitives.ReadUInt64LittleEndian(b[0x18..]) != 0x5000_0060) return result;
        for (int g = 0; g < groups; g++)
            for (int s = 0; s < 16; s++)
            {
                int o = 0x60 + g * 528 + 16 + s * 32;
                if (o + 32 > b.Length) return result;
                ulong guid = BinaryPrimitives.ReadUInt64LittleEndian(b[o..]);
                ulong pointer = BinaryPrimitives.ReadUInt64LittleEndian(b[(o + 24)..]);
                if (guid == 0 || pointer >> 28 != 5) continue;
                int q = (int)(pointer & 0x0fff_ffff);
                if (q + 4 > b.Length) continue;
                uint head = BinaryPrimitives.ReadUInt32LittleEndian(b[q..]);
                int cloth = (int)(head & 7), others = (int)(head >> 3), total = cloth + others;
                if (total is 0 or > 256 || q + 4 + 8L * total > b.Length) continue;
                var ids = new ulong[total];
                for (int i = 0; i < total; i++) ids[i] = BinaryPrimitives.ReadUInt64LittleEndian(b[(q + 4 + 8 * i)..]);
                if (ids.Any(x => x == 0)) continue;
                result[guid] = new AssetDependencies(ids[..cloth], ids[cloth..]);
            }
        return result;
    }

    public static ClothLinks Build(string root, IReadOnlyList<IndexEntry> index, string? cacheDir = null, Action<string>? progress = null)
    {
        var links = new ClothLinks();
        var named = index.Where(e => !e.Name.StartsWith(BipedPrefix, StringComparison.OrdinalIgnoreCase)).GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Size).First(), StringComparer.OrdinalIgnoreCase);
        foreach (var e in index.Where(e => e.Tag == "ft"))
        {
            if (ParseBipedName(e.Name) is not { } bb) continue;
            links.BipedBounds++;
            var g = links.Garment(bb.Garment);
            g.BipedBounds = e;
            if (named.TryGetValue(bb.Garment, out var d) && d.Tag == "dr")
            {
                g.Drawable ??= d;
                links.BipedBoundsMatched++;
            }
        }

        var packs = index.Where(e => e.Archive == Archive).ToList();
        var byOffset = packs.GroupBy(e => e.Offset).ToDictionary(g => g.Key, g => g.First());
        var files = new Dictionary<ulong, IndexEntry>();
        if (cacheDir is not null && TocIndex.Load(TocIndex.CachePath(cacheDir, Archive), new FileInfo(Path.Combine(root, Archive))) is { } toc)
            foreach (var f in toc.Files)
                if (f.Entry.FileId is { } id && (byOffset.GetValueOrDefault((ulong)f.DataStart) ?? byOffset.GetValueOrDefault((ulong)f.Start)) is { } e)
                    files.TryAdd(id, e);

        var deps = DependencyTables(root, packs, cacheDir, progress);
        links.DependencyRecords = deps.Count;
        if (files.Count == 0) return links;

        var wanted = deps.Values.Where(d => d.Cloth.Length > 0).SelectMany(d => d.Cloth.Concat(d.Others)).Distinct()
            .Select(files.GetValueOrDefault).OfType<IndexEntry>().Distinct().ToList();
        var kinds = new ConcurrentDictionary<IndexEntry, int>();
        Parallel.ForEach(wanted, new ParallelOptions { MaxDegreeOfParallelism = 4 }, e =>
        {
            try
            {
                var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                if (VerletCloth.IsCloth(r)) kinds[e] = r.U32(0x1C) == VerletCloth.SoftTag ? 1 : 2;
                else if (VerletCloth.IsVolumes(r)) kinds[e] = 3;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });

        var drawables = new Dictionary<ulong, IndexEntry>();
        foreach (var e in index.Where(e => e.Tag == "dr"))
        {
            ulong id = Murmur3.NameId(e.Name);
            if (!drawables.TryGetValue(id, out var prev) || e.Size > prev.Size) drawables[id] = e;
        }

        var soft = new HashSet<IndexEntry>();
        var env = new HashSet<IndexEntry>();
        var vols = new HashSet<IndexEntry>();
        foreach (var (guid, d) in deps)
        {
            if (d.Cloth.Length == 0) continue;
            var pieces = d.Cloth.Concat(d.Others).Select(files.GetValueOrDefault).OfType<IndexEntry>().Distinct()
                .Select(e => (Entry: e, Kind: kinds.GetValueOrDefault(e))).Where(x => x.Kind != 0).ToList();
            if (pieces.Any(p => p.Kind == 2)) links.EnvironmentAssets++;
            foreach (var p in pieces) (p.Kind switch { 1 => soft, 2 => env, _ => vols }).Add(p.Entry);
            if (!pieces.Any(p => p.Kind == 1) || !drawables.TryGetValue(guid, out var dr)) continue;
            var g = links.Garment(dr.Name);
            g.Drawable ??= dr;
            foreach (var p in pieces)
            {
                var list = p.Kind == 1 ? g.Cloth : p.Kind == 3 ? g.Volumes : null;
                if (list is not null && !list.Contains(p.Entry)) list.Add(p.Entry);
            }
        }
        links.SoftCloth = soft.Count;
        links.EnvironmentCloth = env.Count;
        links.VolumeSets = vols.Count;
        return links;
    }

    private GarmentCloth Garment(string name)
    {
        if (!ByGarment.TryGetValue(name, out var g)) ByGarment[name] = g = new GarmentCloth { Garment = name };
        return g;
    }

    private static Dictionary<ulong, AssetDependencies> DependencyTables(string root, List<IndexEntry> packs, string? cacheDir, Action<string>? progress)
    {
        string? cache = cacheDir is null ? null : Path.Combine(cacheDir, "cloth_dependencies.txt");
        var result = new Dictionary<ulong, AssetDependencies>();
        if (cache is not null && File.Exists(cache) && File.ReadLines(cache).FirstOrDefault() == $"v{CacheVersion}")
        {
            foreach (var line in File.ReadLines(cache).Skip(1))
                if (line.Split('\t') is [var guid, var cloth, var others])
                    result[Convert.ToUInt64(guid, 16)] = new AssetDependencies(Ids(cloth), Ids(others));
            return result;
        }
        var found = new ConcurrentDictionary<ulong, AssetDependencies>();
        var candidates = packs.Where(e => e.Kind == ResourceKind.RageObj && e.Size >= 0x8000 && e.Name.StartsWith("rsc_", StringComparison.Ordinal)).ToList();
        int done = 0;
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = 4 }, e =>
        {
            if (Interlocked.Increment(ref done) % 2048 == 0) progress?.Invoke($"dependency tables {done}/{candidates.Count}");
            try
            {
                var head = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                if (head.Sys.Length < 0x70 || head.U64(0x18) != 0x5000_0060) return;
                uint groups = head.U32(0x10);
                if (groups == 0 || groups > 4096 || (groups & (groups - 1)) != 0) return;
                var full = e.Load(Path.Combine(root, e.Archive), withGfx: true);
                foreach (var (k, v) in ParseDependencyTable([.. full.Sys, .. full.Gfx])) found[k] = v;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        foreach (var (k, v) in found) result[k] = v;
        if (cache is not null)
        {
            Directory.CreateDirectory(cacheDir!);
            File.WriteAllLines(cache, [$"v{CacheVersion}", .. result.Select(p => $"{p.Key:x16}\t{Join(p.Value.Cloth)}\t{Join(p.Value.Others)}")]);
        }
        return result;
    }

    private static string Join(ulong[] ids) => string.Join(',', ids.Select(x => x.ToString("x16")));

    private static ulong[] Ids(string s) => s.Length == 0 ? [] : [.. s.Split(',').Select(x => Convert.ToUInt64(x, 16))];
}
