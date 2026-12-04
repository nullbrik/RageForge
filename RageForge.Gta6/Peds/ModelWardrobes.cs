/* RAGEFORGE - Model Wardrobes */

using System.Collections.Concurrent;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public sealed record PieceLook(uint Layer, IReadOnlyList<(uint Layer, byte[] Mask)> Hides, uint LayerSet = 0, IReadOnlyList<(uint Preset, float Opacity)>? Overlays = null, uint SkinTone = 0)
{
    public uint State { get; init; }
    public IReadOnlyList<(uint State, ulong Guid)> StateAssets { get; init; } = [];
    public uint HairColourSet { get; init; }
    public uint MaterialMapPreset { get; init; }
    public IReadOnlyList<(uint Category, uint ColourSet)> StrandColours { get; init; } = [];
}

public readonly record struct WardrobePart(IndexEntry Entry, uint Preset, uint Tone, ulong Albedo = 0, ulong Normal = 0, ulong Material = 0, uint Category = 0,
    IReadOnlyList<uint>? Decorations = null, IReadOnlyList<uint>? LooseDecorations = null, uint SkinTone = 0, PieceLook? Look = null);

public sealed record WardrobeModel(ulong Id, string? Name, IndexEntry Wardrobe)
{
    public string Label => Name ?? $"ped_{Id:x16}";
}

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
    public const uint Tags = 0x12f85293;
    public const uint TagKey = 0x6098a50e;
    public const uint TagValues = 0x063fa3f2;
    public const uint HeadTag = 0x4bfd27dd;
    public const uint HairTag = 0x023e5a2f;
    public const uint GarmentTag = 0x2a8cdb1d;
    public const uint LashTag = 0x2cd31b46;
    public const uint MaterialPreset = 0xe13ebaf8;
    public const uint HairToneTag = 0xf7b14eb8;
    public const uint CategoryMember = 0xb53667be;
    public const uint StateStruct = 0x37e52277;
    public const uint StateName = 0x3eaddcd7;
    public const uint StateLayer = 0x1d52bc91;
    public const uint StateHides = 0x35ff19d7;
    public const uint StateHidesByLod = 0x3b7601de;
    public const int MaskBytes = 32;
    public const uint Numbers = 0x9a289423;
    public const uint HairColourSetTag = 0x3938f375;
    public const uint StrandColourTag = 0xb28c2b3f;

    private sealed class Extras
    {
        public List<(uint Preset, float Opacity)> Overlays { get; } = [];
        public uint Tone { get; set; }
        public List<(uint Category, uint ColourSet)> StrandColours { get; } = [];
    }
    public const int AssetAlbedo = 8;
    public const int AssetNormal = 16;
    public const int AssetMaterial = 24;
    private const string Archive = "packs.rpf";
    private const int CacheVersion = 1;

    private readonly string _root;
    private readonly Dictionary<ulong, IndexEntry> _byFileId;
    private readonly Dictionary<ulong, IndexEntry> _models;
    private readonly Dictionary<uint, IndexEntry> _prefixes;
    private readonly List<uint[]> _outfits;
    private readonly Dictionary<uint, IndexEntry> _variations;
    private readonly ConcurrentDictionary<IndexEntry, MetaReader?> _metas = new(ReferenceEqualityComparer.Instance);

    public IReadOnlyList<WardrobeModel> Models { get; }

    private ModelWardrobes(string root, Dictionary<ulong, IndexEntry> byFileId, Dictionary<ulong, IndexEntry> models, List<uint[]> outfits, Dictionary<uint, IndexEntry> variations,
        IEnumerable<string> candidateNames)
    {
        _root = root;
        _byFileId = byFileId;
        _models = models;
        _outfits = outfits;
        _variations = variations;
        _prefixes = Prefixes(models.Values.Where(e => e.Archive == Archive));
        var wardrobes = variations.Values.Distinct().ToHashSet(ReferenceEqualityComparer.Instance);
        var ids = byFileId.Where(x => wardrobes.Contains(x.Value)).ToDictionary(x => x.Key, x => x.Value);
        var names = new Dictionary<ulong, string>();
        foreach (var candidate in candidateNames)
        {
            ulong id = Murmur3.NameId(candidate);
            if (ids.ContainsKey(id)) names.TryAdd(id, candidate);
        }
        Models = [.. ids.Select(x => new WardrobeModel(x.Key, names.GetValueOrDefault(x.Key), x.Value))
            .OrderBy(m => m.Name is null ? 1 : 0).ThenBy(m => m.Label, StringComparer.Ordinal)];
    }

    public static Dictionary<uint, IndexEntry> Prefixes(IEnumerable<IndexEntry> drawables)
    {
        var best = new Dictionary<uint, IndexEntry>();
        var exact = new Dictionary<uint, IndexEntry>();
        foreach (var e in drawables)
        {
            string name = e.Name.ToLowerInvariant();
            exact.TryAdd(Joaat.Hash(name), e);
            if (name.EndsWith("_full", StringComparison.Ordinal)) exact.TryAdd(Joaat.Hash(name[..^5]), e);
            for (int cut = name.IndexOf('_'); cut > 0; cut = name.IndexOf('_', cut + 1))
            {
                uint key = Joaat.Hash(name[..cut]);
                if (!best.TryGetValue(key, out var current) || Better(e.Name, current.Name)) best[key] = e;
            }
        }
        foreach (var (key, e) in exact) best[key] = e;
        return best;
    }

    private static bool Better(string candidate, string current)
    {
        bool full = candidate.EndsWith("_full", StringComparison.OrdinalIgnoreCase), currentFull = current.EndsWith("_full", StringComparison.OrdinalIgnoreCase);
        if (full != currentFull) return full;
        bool fp = IsFirstPerson(candidate), currentFp = IsFirstPerson(current);
        if (fp != currentFp) return !fp;
        return candidate.Length < current.Length || candidate.Length == current.Length && string.CompareOrdinal(candidate, current) < 0;
    }

    public static bool IsFirstPerson(string name) => name.EndsWith("_fp", StringComparison.OrdinalIgnoreCase) || name.Contains("_fp_", StringComparison.OrdinalIgnoreCase);

    public static bool IsHidden(string name) => name.StartsWith("invisible_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("eyecaps", StringComparison.OrdinalIgnoreCase)
        || name.Contains("hiddenpoly", StringComparison.OrdinalIgnoreCase) || IsFirstPerson(name);

    public static IEnumerable<string> CandidateNames(IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in names)
        {
            string name = raw.ToLowerInvariant();
            for (int cut = name.IndexOf('_'); cut > 0; cut = name.IndexOf('_', cut + 1))
            {
                string prefix = name[..cut];
                if (seen.Add(prefix)) yield return prefix;
                if (!prefix.StartsWith("cs_", StringComparison.Ordinal) && seen.Add("cs_" + prefix)) yield return "cs_" + prefix;
            }
            if (seen.Add(name)) yield return name;
        }
    }

    public static ModelWardrobes Load(string root, IReadOnlyList<IndexEntry> index, string cacheDir, IEnumerable<string>? extraNames = null)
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
            byte[] data;
            try { data = e.ReadAll(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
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
        var candidates = CandidateNames(index.Where(e => e.Tag is "dr" or "ft").Select(e => e.Name).Concat(extraNames ?? []));
        return new ModelWardrobes(root, byFileId, models, outfits, VariationIndex(root, packs.Values, cacheDir), candidates);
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

    public IReadOnlyList<uint> Outfits(ulong modelId)
    {
        if (!_byFileId.TryGetValue(modelId, out var wardrobe) || Meta(wardrobe) is not { } meta || !meta.Has(VariationStruct)) return [];
        var own = meta.Objects(VariationStruct).Select(o => meta.Resource.U32(o)).ToHashSet();
        return _outfits.FirstOrDefault(l => l.Length > 0 && own.Contains(l[0])) is { } list ? list : [];
    }

    public List<IndexEntry>? Parts(ulong modelId, uint variation = 0) => Dressed(modelId, variation)?.Select(p => p.Entry).ToList();

    public List<WardrobePart>? Dressed(ulong modelId, uint variation = 0)
    {
        if (_models.TryGetValue(modelId, out var direct)) return [new(direct, 0, 0)];
        if (!_byFileId.TryGetValue(modelId, out var wardrobe)) return null;
        if (wardrobe.Tag is "dr" or "ft") return [new(wardrobe, 0, 0)];
        if (Meta(wardrobe) is not { } meta || !meta.Has(VariationStruct)) return null;
        var own = meta.Objects(VariationStruct).Select(o => meta.Resource.U32(o)).ToList();
        var ownSet = own.ToHashSet();
        var candidates = new List<uint>();
        if (variation != 0 && _variations.ContainsKey(variation)) candidates.Add(variation);
        if (_outfits.FirstOrDefault(l => l.Length > 0 && ownSet.Contains(l[0])) is { } list) candidates.AddRange(list);
        candidates.AddRange(own);
        List<WardrobePart>? first = null;
        foreach (uint start in candidates.Distinct().Take(64))
        {
            var parts = new List<WardrobePart>();
            var loose = new Loose();
            var extras = new Extras();
            Collect(wardrobe, start, parts, [], 0, loose, extras);
            parts = [.. parts.DistinctBy(p => p.Entry)];
            if (parts.Count > 0 && (extras.Overlays.Count > 0 || extras.Tone != 0 || extras.StrandColours.Count > 0) && parts[0].Look is { } look)
                parts[0] = parts[0] with { Look = look with { Overlays = [.. look.Overlays ?? [], .. extras.Overlays], SkinTone = look.SkinTone != 0 ? look.SkinTone : extras.Tone, StrandColours = [.. extras.StrandColours] } };
            if (parts.Count == 0) continue;
            parts[0] = parts[0] with { LooseDecorations = loose.Names.Count > 0 ? loose.Names : null, SkinTone = loose.Tone };
            first ??= parts;
            if (parts.Any(p => IsGarment(p.Entry.Name))) return parts;
        }
        return first;
    }

    public IReadOnlyList<uint> Variations(ulong modelId) =>
        _byFileId.TryGetValue(modelId, out var wardrobe) && wardrobe.Tag is not ("dr" or "ft") && Meta(wardrobe) is { } meta && meta.Has(VariationStruct)
            ? [.. meta.Objects(VariationStruct).Select(o => meta.Resource.U32(o))]
            : [];

    public List<WardrobePart> Wear(ulong modelId, uint variation)
    {
        if (!_byFileId.TryGetValue(modelId, out var wardrobe) || wardrobe.Tag is "dr" or "ft") return [];
        var parts = new List<WardrobePart>();
        Collect(wardrobe, variation, parts, [], 0, new Loose(), new Extras());
        return [.. parts.DistinctBy(p => p.Entry)];
    }

    public List<uint> VariationTags(ulong modelId, uint key, uint variation = 0)
    {
        var found = new List<uint>();
        if (!_byFileId.TryGetValue(modelId, out var wardrobe) || Meta(wardrobe) is not { } meta || !meta.Has(VariationStruct)) return found;
        var own = meta.Objects(VariationStruct).Select(o => meta.Resource.U32(o)).ToList();
        var start = variation != 0 ? variation : _outfits.FirstOrDefault(l => l.Length > 0 && own.Contains(l[0]))?[0] ?? own.FirstOrDefault();
        CollectTags(wardrobe, start, key, found, [], 0);
        return found;
    }

    private void CollectTags(IndexEntry wardrobe, uint variation, uint key, List<uint> found, HashSet<uint> seen, int depth)
    {
        if (depth > 6 || !seen.Add(variation) || Meta(wardrobe) is not { } meta) return;
        var r = meta.Resource;
        var items = new Dictionary<uint, int>();
        foreach (int o in meta.Objects(ItemStruct)) items.TryAdd(r.U32(o), o);
        int? at = meta.Objects(VariationStruct).Select(o => (int?)o).FirstOrDefault(o => r.U32(o!.Value) == variation);
        if (at is not { } v)
        {
            if (_variations.TryGetValue(variation, out var other) && !ReferenceEquals(other, wardrobe)) CollectTags(other, variation, key, found, seen, depth + 1);
            return;
        }
        void Read(uint structName, int obj)
        {
            foreach (var (entry, def) in meta.Map(structName, obj, Tags))
                if (r.U32(entry + (MetaReader.Member(def, TagKey)?.Offset ?? 0)) == key)
                    foreach (uint value in meta.U32Array(def, entry, TagValues))
                        if (value != 0 && !found.Contains(value)) found.Add(value);
        }
        Read(VariationStruct, v);
        foreach (var (link, _) in meta.Array(VariationStruct, v, Links))
        {
            uint id = r.U32(link);
            if (items.TryGetValue(id, out int item)) Read(ItemStruct, item);
            else if (_variations.TryGetValue(id, out var other)) CollectTags(other, id, key, found, seen, depth + 1);
        }
    }

    public static bool IsHeadTemplate(string name) => name.StartsWith("head_", StringComparison.OrdinalIgnoreCase) && name.Contains("_base_", StringComparison.OrdinalIgnoreCase);

    public static bool IsEyes(string name) => name.Contains("_eyes", StringComparison.OrdinalIgnoreCase);

    public static bool IsHead(string name) => !IsEyes(name) && !IsHeadTemplate(name) && (name.StartsWith("head_", StringComparison.OrdinalIgnoreCase) || name.Contains("_head_", StringComparison.OrdinalIgnoreCase));

    public static bool IsSkin(string name) => name.StartsWith("hand_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("feet_", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("body", StringComparison.OrdinalIgnoreCase);

    private static readonly string[] BodyWords = ["head_", "hand_", "feet_", "eyecaps", "teeth", "lashes", "brows", "bodyhair", "bodygenitals", "bodynipples", "invisible_", "hair", "beard", "leghair", "_eyes"];

    public static bool IsGarment(string name) => !BodyWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    private sealed class Loose
    {
        public List<uint> Names { get; } = [];
        public uint Tone { get; set; }
    }

    private void Collect(IndexEntry wardrobe, uint variation, List<WardrobePart> parts, HashSet<uint> seen, int depth, Loose loose, Extras extras)
    {
        if (depth > 6 || !seen.Add(variation)) return;
        if (Meta(wardrobe) is not { } meta) return;
        var r = meta.Resource;
        var items = new Dictionary<uint, int>();
        foreach (int o in meta.Objects(ItemStruct)) items.TryAdd(r.U32(o), o);
        int? at = meta.Objects(VariationStruct).Select(o => (int?)o).FirstOrDefault(o => r.U32(o!.Value) == variation);
        if (at is not { } v)
        {
            if (_variations.TryGetValue(variation, out var other) && !ReferenceEquals(other, wardrobe)) Collect(other, variation, parts, seen, depth + 1, loose, extras);
            return;
        }
        extras.Overlays.AddRange(Overlays(meta, VariationStruct, [v]));
        if (extras.Tone == 0 && Values(meta, VariationStruct, v, Tags, SkinOverlays.SkinToneTag) is [var variationTone, ..]) extras.Tone = variationTone;
        foreach (var (link, element) in meta.Array(VariationStruct, v, Links))
        {
            uint id = r.U32(link);
            uint want = meta.Struct(element.Reference) is { } linkDef && MetaReader.Member(linkDef, StateName) is { } wanted ? r.U32(link + wanted.Offset) : 0;
            if (items.TryGetValue(id, out int item))
            {
                if (TagsOf(meta, items, item, StrandColourTag) is [var colourCategory, var colourSet, ..] && !extras.StrandColours.Exists(c => c.Category == colourCategory))
                    extras.StrandColours.Add((colourCategory, colourSet));
                var decorations = TagsOf(meta, items, item, PedDecorations.Tag);
                if (loose.Tone == 0 && TagsOf(meta, items, item, PedDecorations.SkinToneTag).FirstOrDefault(v => v != 0) is var tone and not 0) loose.Tone = tone;
                if (Drawable(meta, items, item) is { } part)
                {
                    var (albedo, normal, material) = SkinOf(meta, items, item);
                    parts.Add(new(part, PresetOf(meta, items, item), TagOf(meta, items, item, HairToneTag), albedo, normal, material, CategoryOf(meta, items, item),
                        decorations.Count > 0 ? decorations : null, Look: LookOf(meta, items, item, want)));
                }
                else
                {
                    loose.Names.AddRange(decorations);
                    extras.Overlays.AddRange(Overlays(meta, ItemStruct, Chain(meta, items, item)));
                    if (extras.Tone == 0) extras.Tone = TagOf(meta, items, item, SkinOverlays.SkinToneTag);
                }
            }
            else if (_variations.TryGetValue(id, out var other))
            {
                Collect(other, id, parts, seen, depth + 1, loose, extras);
            }
        }
    }

    private static uint PresetOf(MetaReader meta, Dictionary<uint, int> items, int item)
    {
        for (int guard = 0; guard < 8; guard++)
        {
            if (meta.U32(ItemStruct, item, MaterialPreset) is { } preset and not 0 && !items.ContainsKey(preset)) return preset;
            uint parent = meta.Resource.U32(item + 4);
            if (parent == 0 || !items.TryGetValue(parent, out item)) return 0;
        }
        return 0;
    }

    private static (ulong Albedo, ulong Normal, ulong Material) SkinOf(MetaReader meta, Dictionary<uint, int> items, int item)
    {
        var r = meta.Resource;
        int asset = meta.Struct(0x37e52277) is { } stateDef && MetaReader.Member(stateDef, StateAsset) is { } a ? a.Offset : 8;
        var states = new List<(ulong Albedo, ulong Normal, ulong Material)>();
        for (int guard = 0; guard < 8; guard++)
        {
            foreach (var (state, _) in meta.Array(ItemStruct, item, States))
                if (r.U64(state + asset + AssetAlbedo) is var albedo and not 0)
                    states.Add((albedo, r.U64(state + asset + AssetNormal), r.U64(state + asset + AssetMaterial)));
            uint parent = r.U32(item + 4);
            if (parent == 0 || !items.TryGetValue(parent, out item)) break;
        }
        if (states.Count == 0) return (0, 0, 0);
        var pick = states.FirstOrDefault(s => s.Normal != 0) is { Albedo: not 0 } withNormal ? withNormal : states[0];
        if (pick.Material == 0) pick.Material = states.FirstOrDefault(s => s.Albedo == pick.Albedo && s.Material != 0).Material;
        return pick;
    }

    private static uint CategoryOf(MetaReader meta, Dictionary<uint, int> items, int item)
    {
        for (int guard = 0; guard < 8; guard++)
        {
            if (meta.U32(ItemStruct, item, CategoryMember) is { } category and not 0) return category;
            uint parent = meta.Resource.U32(item + 4);
            if (parent == 0 || !items.TryGetValue(parent, out item)) return 0;
        }
        return 0;
    }

    private static List<uint> TagsOf(MetaReader meta, Dictionary<uint, int> items, int item, uint key)
    {
        var r = meta.Resource;
        for (int guard = 0; guard < 8; guard++)
        {
            foreach (var (entry, def) in meta.Map(ItemStruct, item, Tags))
            {
                if (r.U32(entry + (MetaReader.Member(def, TagKey)?.Offset ?? 0)) != key) continue;
                var values = meta.U32Array(def, entry, TagValues).Where(v => v != 0).ToList();
                if (values.Count > 0) return values;
            }
            uint parent = r.U32(item + 4);
            if (parent == 0 || !items.TryGetValue(parent, out item)) return [];
        }
        return [];
    }

    private static PieceLook LookOf(MetaReader meta, Dictionary<uint, int> items, int item, uint want)
    {
        var r = meta.Resource;
        int first = item;
        var def = meta.Struct(StateStruct);
        int nameAt = def is not null && MetaReader.Member(def, StateName) is { } n ? n.Offset : 0;
        int layerAt = def is not null && MetaReader.Member(def, StateLayer) is { } l ? l.Offset : -1;
        uint layer = 0;
        List<(uint, byte[])>? hides = null;
        for (int guard = 0; guard < 8; guard++)
        {
            int? chosen = null;
            foreach (var (state, _) in meta.Array(ItemStruct, item, States))
            {
                chosen ??= state;
                if (r.U32(state + nameAt) == want)
                {
                    chosen = state;
                    break;
                }
            }
            if (chosen is { } s)
            {
                if (layer == 0 && layerAt >= 0) layer = r.U32(s + layerAt);
                if (hides is null)
                {
                    var masks = Masks(meta, s);
                    if (masks.Count > 0 || meta.Map(StateStruct, s, StateHidesByLod).Any()) hides = masks;
                }
            }
            uint parent = r.U32(item + 4);
            if (parent == 0 || !items.TryGetValue(parent, out item)) break;
        }
        return new PieceLook(layer, hides ?? [], TagOf(meta, items, first, HairTag), Overlays(meta, ItemStruct, Chain(meta, items, first)), TagOf(meta, items, first, SkinOverlays.SkinToneTag))
        {
            State = want,
            StateAssets = StateAssetsOf(meta, Chain(meta, items, first), nameAt),
            HairColourSet = TagOf(meta, items, first, HairColourSetTag),
            MaterialMapPreset = TagOf(meta, items, first, LashTag),
        };
    }

    private static List<(uint State, ulong Guid)> StateAssetsOf(MetaReader meta, List<int> chain, int nameAt)
    {
        var r = meta.Resource;
        int asset = meta.Struct(StateStruct) is { } stateDef && MetaReader.Member(stateDef, StateAsset) is { } a ? a.Offset : 8;
        var list = new List<(uint, ulong)>();
        foreach (int link in chain)
            foreach (var (state, _) in meta.Array(ItemStruct, link, States))
                if (r.U32(state + nameAt) is var name && r.U64(state + asset) is var guid and not 0 && !list.Exists(x => x.Item1 == name))
                    list.Add((name, guid));
        return list;
    }

    private static List<int> Chain(MetaReader meta, Dictionary<uint, int> items, int item)
    {
        var chain = new List<int> { item };
        for (int guard = 0; guard < 8; guard++)
        {
            uint parent = meta.Resource.U32(item + 4);
            if (parent == 0 || !items.TryGetValue(parent, out item) || chain.Contains(item)) break;
            chain.Add(item);
        }
        return chain;
    }

    private static List<uint>? Values(MetaReader meta, uint structName, int obj, uint map, uint key)
    {
        var r = meta.Resource;
        foreach (var (entry, def) in meta.Map(structName, obj, map))
            if (r.U32(entry + (MetaReader.Member(def, TagKey)?.Offset ?? 0)) == key)
                return [.. meta.U32Array(def, entry, TagValues)];
        return null;
    }

    private static List<(uint Preset, float Opacity)> Overlays(MetaReader meta, uint structName, IReadOnlyList<int> chain)
    {
        List<uint>? presets = null, opacities = null;
        foreach (int link in chain)
        {
            presets ??= Values(meta, structName, link, Tags, SkinOverlays.PresetTag);
            opacities ??= Values(meta, structName, link, Numbers, SkinOverlays.OpacityKey);
        }
        var result = new List<(uint, float)>();
        if (presets is null) return result;
        for (int i = 0; i < presets.Count; i++)
        {
            float opacity = opacities is { Count: > 0 } o ? Math.Clamp((int)(i < o.Count ? o[i] : o[0]) / 100f, 0f, 1f) : 1f;
            if (presets[i] != 0 && opacity > 0) result.Add((presets[i], opacity));
        }
        return result;
    }

    private static List<(uint, byte[])> Masks(MetaReader meta, int state)
    {
        var r = meta.Resource;
        var list = new List<(uint, byte[])>();
        foreach (var (entry, def) in meta.Map(StateStruct, state, StateHides))
        {
            int keyAt = MetaReader.Member(def, TagKey)?.Offset ?? 0;
            if (MetaReader.Member(def, TagValues) is not { } value || entry + value.Offset + MaskBytes > r.Sys.Length) continue;
            list.Add((r.U32(entry + keyAt), r.Sys.AsSpan(entry + value.Offset, MaskBytes).ToArray()));
        }
        return list;
    }

    private static uint TagOf(MetaReader meta, Dictionary<uint, int> items, int item, uint key)
    {
        var r = meta.Resource;
        for (int guard = 0; guard < 8; guard++)
        {
            foreach (var (entry, def) in meta.Map(ItemStruct, item, Tags))
            {
                if (r.U32(entry + (MetaReader.Member(def, TagKey)?.Offset ?? 0)) != key) continue;
                foreach (uint value in meta.U32Array(def, entry, TagValues))
                    if (value != 0) return value;
            }
            uint parent = r.U32(item + 4);
            if (parent == 0 || !items.TryGetValue(parent, out item)) return 0;
        }
        return 0;
    }

    private IndexEntry? Drawable(MetaReader meta, Dictionary<uint, int> items, int item)
    {
        var r = meta.Resource;
        var chain = new List<int> { item };
        while (chain.Count < 8)
        {
            int last = chain[^1];
            int next = -1;
            foreach (uint link in new[] { r.U32(last + 4), meta.U32(ItemStruct, last, MaterialPreset) ?? 0 })
                if (link != 0 && items.TryGetValue(link, out int found) && !chain.Contains(found)) { next = found; break; }
            if (next < 0) break;
            chain.Add(next);
        }
        IndexEntry? byGuid = null;
        int asset = meta.Struct(0x37e52277) is { } stateDef && MetaReader.Member(stateDef, StateAsset) is { } a ? a.Offset : 8;
        foreach (int link in chain)
        {
            foreach (var (state, _) in meta.Array(ItemStruct, link, States))
                if (r.U64(state + asset) is var guid and not 0 && _models.TryGetValue(guid, out var model)) { byGuid = model; break; }
            if (byGuid is not null) break;
        }
        if (byGuid is not null && IsFirstPerson(byGuid.Name)) return null;
        if (byGuid is not null && !IsHeadTemplate(byGuid.Name)) return IsHidden(byGuid.Name) ? null : byGuid;
        foreach (uint key in new[] { HeadTag, HairTag, GarmentTag, LashTag })
            foreach (int link in chain)
                foreach (var (entry, def) in meta.Map(ItemStruct, link, Tags))
                {
                    if (r.U32(entry + (MetaReader.Member(def, TagKey)?.Offset ?? 0)) != key) continue;
                    foreach (uint value in meta.U32Array(def, entry, TagValues))
                        if (_prefixes.TryGetValue(value, out var named) && !IsHidden(named.Name)) return named;
                }
        return byGuid is not null && !IsHidden(byGuid.Name) ? byGuid : null;
    }
}
