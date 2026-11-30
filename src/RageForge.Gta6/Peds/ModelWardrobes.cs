/* RAGEFORGE - Model Wardrobes */

using System.Collections.Concurrent;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public sealed class ModelWardrobes
{
    public const uint ItemStruct = 0xf795e8ba;
    public const uint VariationStruct = 0xa9d57751;
    public const uint OutfitStruct = 0xa5ea6310;
    public const uint Id = 0x65121749;
    public const uint Parent = 0x080eec39;
    public const uint States = 0xebacf18c;
    public const uint StateAsset = 0xe7cb9e1b;
    public const uint AssetGuid = 0x41acf8eb;
    public const uint Links = 0xfb5bb20d;
    public const uint OutfitVariation = 0xfc7eaa76;
    private const string Archive = "packs.rpf";
    private const int CacheVersion = 1;

    private readonly string _root;
    private readonly Dictionary<ulong, IndexEntry> _byFileId;
    private readonly Dictionary<ulong, IndexEntry> _models;
    private readonly List<uint[]> _outfits;
    private readonly Dictionary<uint, IndexEntry> _variations;
    private readonly ConcurrentDictionary<IndexEntry, MetaReader?> _metas = new(ReferenceEqualityComparer.Instance);

    private ModelWardrobes(string root, Dictionary<ulong, IndexEntry> byFileId, Dictionary<ulong, IndexEntry> models, List<uint[]> outfits, Dictionary<uint, IndexEntry> variations)
    {
        _root = root;
        _byFileId = byFileId;
        _models = models;
        _outfits = outfits;
        _variations = variations;
    }

    public static ModelWardrobes Load(string root, IReadOnlyList<IndexEntry> index, string cacheDir)
    {
        var packs = index.Where(e => e.Archive == Archive).GroupBy(e => e.Offset).ToDictionary(g => g.Key, g => g.First());
        var byFileId = new Dictionary<ulong, IndexEntry>();
        if (TocIndex.Load(TocIndex.CachePath(cacheDir, Archive), new FileInfo(Path.Combine(root, Archive))) is { } toc)
            foreach (var f in toc.Files)
                if (f.Entry.FileId is { } id && (packs.GetValueOrDefault((ulong)f.DataStart) ?? packs.GetValueOrDefault((ulong)f.Start)) is { } e)
                    byFileId.TryAdd(id, e);
        var models = new Dictionary<ulong, IndexEntry>();
        foreach (var e in index.Where(e => e.Tag is "dr" or "ft").OrderByDescending(e => e.Size))
            models.TryAdd(Murmur3.NameId(e.Name.ToLowerInvariant()), e);
        var outfits = new List<uint[]>();
        foreach (var e in packs.Values.Where(e => e.Kind == ResourceKind.Pso))
        {
            var data = e.ReadAll(Path.Combine(root, e.Archive));
            if (data.AsSpan().IndexOf(BitConverter.GetBytes(OutfitStruct)) < 0 || PsoFile.Parse(data) is not { } pso) continue;
            if (!pso.Structs.TryGetValue(OutfitStruct, out var outfit) || MetaReader.Member(outfit, OutfitVariation) is not { } variation) continue;
            foreach (var entry in pso.Structs.Values.Where(s => s.Members.Any(m => m.Name == 0x063fa3f2 && (m.Type & 0xff) == 0x5c)))
            {
                var list = entry.Members.First(m => m.Name == 0x063fa3f2);
                foreach (int o in pso.Objects(entry.Name))
                {
                    int count = (int)pso.U32(o + list.Offset);
                    if (count is <= 0 or > 256 || pso.Resolve(pso.U64(o + list.Offset + 8)) is not { } at) continue;
                    outfits.Add([.. Enumerable.Range(0, count).Select(k => pso.U32(at + k * outfit.Size + variation.Offset))]);
                }
            }
        }
        return new ModelWardrobes(root, byFileId, models, outfits, VariationIndex(root, packs.Values, cacheDir));
    }

    private static Dictionary<uint, IndexEntry> VariationIndex(string root, IEnumerable<IndexEntry> packs, string cacheDir)
    {
        string cache = Path.Combine(cacheDir, "variations.txt");
        var candidates = packs.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a").ToDictionary(e => e.Offset);
        var result = new Dictionary<uint, IndexEntry>();
        if (File.Exists(cache) && File.ReadLines(cache).FirstOrDefault() == $"v{CacheVersion}")
        {
            foreach (var line in File.ReadLines(cache).Skip(1))
                if (line.Split('\t') is [var v, var o] && candidates.TryGetValue(ulong.Parse(o), out var e))
                    result.TryAdd(Convert.ToUInt32(v, 16), e);
            return result;
        }
        var found = new ConcurrentBag<(uint, IndexEntry)>();
        Parallel.ForEach(candidates.Values, new ParallelOptions { MaxDegreeOfParallelism = 4 }, e =>
        {
            try
            {
                var meta = new MetaReader(e.Load(Path.Combine(root, e.Archive), withGfx: false));
                if (!meta.Has(VariationStruct)) return;
                foreach (int o in meta.Objects(VariationStruct)) found.Add((meta.Resource.U32(o), e));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        foreach (var (v, e) in found.OrderBy(x => x.Item2.Offset)) result.TryAdd(v, e);
        Directory.CreateDirectory(cacheDir);
        File.WriteAllLines(cache, [$"v{CacheVersion}", .. result.Select(x => $"{x.Key:x8}\t{x.Value.Offset}")]);
        return result;
    }

    private MetaReader? Meta(IndexEntry e) => _metas.GetOrAdd(e, entry =>
    {
        try { return new MetaReader(entry.Load(Path.Combine(_root, entry.Archive), withGfx: false)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { return null; }
    });

    public bool Knows(ulong modelId) => _byFileId.ContainsKey(modelId) || _models.ContainsKey(modelId);

    public bool HasVariation(uint variation) => _variations.ContainsKey(variation);

    public List<IndexEntry>? Parts(ulong modelId, uint variation = 0)
    {
        if (_models.TryGetValue(modelId, out var direct)) return [direct];
        if (!_byFileId.TryGetValue(modelId, out var wardrobe)) return null;
        if (wardrobe.Tag is "dr" or "ft") return [wardrobe];
        if (Meta(wardrobe) is not { } meta || !meta.Has(VariationStruct)) return null;
        var own = meta.Objects(VariationStruct).Select(o => meta.Resource.U32(o)).ToList();
        var ownSet = own.ToHashSet();
        var candidates = new List<uint>();
        if (variation != 0 && _variations.ContainsKey(variation)) candidates.Add(variation);
        if (_outfits.FirstOrDefault(l => l.Length > 0 && ownSet.Contains(l[0])) is { } list) candidates.AddRange(list);
        candidates.AddRange(own);
        List<IndexEntry>? first = null;
        foreach (uint start in candidates.Distinct().Take(64))
        {
            var parts = new List<IndexEntry>();
            Collect(wardrobe, start, parts, [], 0);
            parts = [.. parts.Distinct()];
            if (parts.Count == 0) continue;
            first ??= parts;
            if (parts.Any(p => IsGarment(p.Name))) return parts;
        }
        return first;
    }

    private static readonly string[] BodyWords = ["head_", "hand_", "feet_", "eyecaps", "teeth", "lashes", "brows", "bodyhair", "bodygenitals", "bodynipples", "invisible_", "hair", "beard", "leghair", "_eyes"];

    public static bool IsGarment(string name) => !BodyWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    private void Collect(IndexEntry wardrobe, uint variation, List<IndexEntry> parts, HashSet<uint> seen, int depth)
    {
        if (depth > 6 || !seen.Add(variation)) return;
        if (Meta(wardrobe) is not { } meta) return;
        var r = meta.Resource;
        var items = new Dictionary<uint, int>();
        foreach (int o in meta.Objects(ItemStruct)) items.TryAdd(r.U32(o), o);
        int? at = meta.Objects(VariationStruct).Select(o => (int?)o).FirstOrDefault(o => r.U32(o!.Value) == variation);
        if (at is not { } v)
        {
            if (_variations.TryGetValue(variation, out var other) && !ReferenceEquals(other, wardrobe)) Collect(other, variation, parts, seen, depth + 1);
            return;
        }
        foreach (var (link, _) in meta.Array(VariationStruct, v, Links))
        {
            uint id = r.U32(link);
            if (items.TryGetValue(id, out int item))
            {
                if (Drawable(meta, items, item) is { } part) parts.Add(part);
            }
            else if (_variations.TryGetValue(id, out var other))
            {
                Collect(other, id, parts, seen, depth + 1);
            }
        }
    }

    private IndexEntry? Drawable(MetaReader meta, Dictionary<uint, int> items, int item)
    {
        var r = meta.Resource;
        for (int guard = 0; guard < 8; guard++)
        {
            if (meta.Struct(ItemStruct) is not { } def || MetaReader.Member(def, States) is null) return null;
            foreach (var (state, _) in meta.Array(ItemStruct, item, States))
            {
                var stateDef = meta.Struct(0x37e52277);
                int asset = stateDef is not null && MetaReader.Member(stateDef, StateAsset) is { } a ? a.Offset : 8;
                ulong guid = r.U64(state + asset);
                if (guid != 0 && _models.TryGetValue(guid, out var model)) return model;
            }
            uint parent = r.U32(item + 4);
            if (parent == 0 || !items.TryGetValue(parent, out item)) return null;
        }
        return null;
    }
}
