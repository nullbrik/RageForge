/* RAGEFORGE - Clothing Library */

using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Peds;

public readonly record struct SubSurface(float RoughnessMultiplier, float Metallic, ulong MaterialMap, bool MetalFromMap);

public readonly record struct FabricPlace(float ScaleU, float ScaleV, float Rotation, float ShiftU, float ShiftV);

public sealed record FabricLayer(ulong Mask, uint? Tint, uint? Tint2, float Opacity, float Roughness, float RoughnessOpacity, float Metallic, float MetallicOpacity, bool Invert, FabricPlace Place);

public sealed record FabricPattern(ulong Map, float Opacity, FabricPlace Place, uint?[] Tints, uint?[] Tints2);

public sealed record FabricSub(uint Colour, uint? Colour2, ulong MaterialMap, ulong NormalMap, float Scale, float Rotation, FabricPattern? Pattern, IReadOnlyList<FabricLayer> Layers,
    float CurvatureBlend, float CurvatureMultiplier, float AbrasionBlend, float RoughnessMultiplier, float Metallic, bool MetalFromMap, float RoughnessBlend);

public sealed record GarmentFabric(IReadOnlyList<FabricSub?> Subs, float AlbedoVariation, float CurvatureMidtone, float AbrasionMidtone, float RoughnessMidtone,
    float StitchBlend, IReadOnlyList<uint?> StitchTints, uint? SheenColour, float? SheenBlend, float? SheenRoughness);

public sealed class ClothingLibrary
{
    public const uint Root = 0x8419ab01;
    public const uint BaseStruct = 0x6cc4c278;
    public const uint PresetStruct = 0x756aef9c;
    public const uint TileStruct = 0x83021d7a;
    public const uint Occupancy = 0xb8794c89;
    public const uint Entries = 0x93c495af;
    public const uint PresetBases = 0x4a1ebc36;
    public const uint PresetTiles = 0x4bee7340;
    public const uint BaseTile = 0x03e52760;
    public const uint Colours = 0xfc24d9c5;
    public const uint Floats = 0x1652fce8;
    public const uint Textures = 0x0f208402;
    public const uint Ints = 0x9f6b5b03;
    public const uint TileTint = 0xf574261b;
    public const uint TileMaterialMap = 0xc380e141;
    public const uint TileMetallic = 0x6c75b6b2;
    public const uint TileRoughnessMultiplier = 0xba09f178;
    public const uint TileFlags = 0x521acac3;
    public const uint TilePresetFlags = 0x424ec6e2;
    public const uint MetalMapFlag = 0x10000;
    public const int SubMaterials = 8;
    public const uint HairPresetStruct = 0x6f03dd54;
    public const uint HairSetStruct = 0xcb8380c7;
    public const uint HairRoot = 0x143a8221;
    public const uint HairTip = 0x88466a37;
    public const uint HairFlag = 0xe7dff641;
    public const uint UnderStruct = 0x7fc56571;
    public const uint UnderSetStruct = 0x1e875c1c;
    public const uint Name = 0xe6e17f14;
    public const uint Enable = 0x91053a31;
    public const uint Zone = 0x229ac1bf;
    private static readonly uint[] HairSlots = [0x115ff942, 0xb308b4a8, 0xc13c74b5, 0xeda9786c];

    public const uint DefaultsRoot = 0xe5f515b3;
    private const int DefaultFloats = 0, DefaultColours = 1, DefaultInts = 2, DefaultTextures = 3;
    private static readonly uint[] DefaultLists = [Floats, Colours, Ints, Textures];

    private sealed record Param(uint Name, ulong Value, byte Index, byte Sub);

    private sealed record Record(uint[] Bases, uint[] Tiles, uint Tile, Param[] Colours, Param[] Floats, Param[] Ints, Param[] Textures);

    private readonly Dictionary<uint, Record> _bases;
    private readonly Dictionary<uint, Record> _presets;
    private readonly Dictionary<uint, Record> _tiles;
    private readonly Dictionary<uint, (uint Root, uint Tip)> _hairPresets;
    private readonly Dictionary<uint, uint[]> _hairSets;
    private readonly HashSet<uint> _hairFlags = [];
    private readonly Dictionary<uint, HairUnderLayer?[]> _underSets = [];
    private readonly Dictionary<uint, ulong>[] _defaults;

    private ClothingLibrary(Dictionary<uint, Record> bases, Dictionary<uint, Record> presets, Dictionary<uint, Record> tiles, Dictionary<uint, (uint, uint)> hairPresets, Dictionary<uint, uint[]> hairSets,
        Dictionary<uint, ulong>[] defaults)
    {
        _bases = bases;
        _presets = presets;
        _tiles = tiles;
        _hairPresets = hairPresets;
        _hairSets = hairSets;
        _defaults = defaults;
    }

    public int Defaults => _defaults.Sum(d => d.Count);

    public int Presets => _presets.Count;

    public int HairPresets => _hairPresets.Count;

    public static ClothingLibrary Load(string root, IReadOnlyList<IndexEntry> index)
    {
        var bases = new Dictionary<uint, Record>();
        var presets = new Dictionary<uint, Record>();
        var tiles = new Dictionary<uint, Record>();
        var hairPresets = new Dictionary<uint, (uint, uint)>();
        var hairSets = new Dictionary<uint, uint[]>();
        var flags = new HashSet<uint>();
        var underSets = new Dictionary<uint, HairUnderLayer?[]>();
        var defaults = DefaultLists.Select(_ => new Dictionary<uint, ulong>()).ToArray();
        foreach (var e in index.Where(e => e.Archive == "data.rpf" && e.Kind == ResourceKind.Pso))
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            bool clothing = data.AsSpan().IndexOf(BitConverter.GetBytes(Root)) >= 0, hair = data.AsSpan().IndexOf(BitConverter.GetBytes(HairPresetStruct)) >= 0;
            bool fallback = data.Length < 1 << 16 && data.AsSpan().IndexOf(BitConverter.GetBytes(DefaultsRoot)) >= 0;
            if (!clothing && !hair && !fallback || PsoFile.Parse(data) is not { } pso) continue;
            ReadHair(pso, hairPresets, hairSets);
            ReadUnder(pso, flags, underSets);
            ReadDefaults(pso, defaults);
            if (!pso.Structs.ContainsKey(Root)) continue;
            foreach (var bucket in pso.Structs.Values)
            {
                if (MetaReader.Member(bucket, Occupancy) is not { } occupancy || MetaReader.Member(bucket, Entries) is not { } entries) continue;
                if (!pso.Structs.TryGetValue(bucket.Name - 1, out var entry) || MetaReader.Member(entry, 0x063fa3f2) is not { } item) continue;
                var target = item.Reference switch { PresetStruct => presets, BaseStruct => bases, TileStruct => tiles, _ => null };
                if (target is null || !pso.Structs.TryGetValue(item.Reference, out var def)) continue;
                int slots = Math.Max(1, (bucket.Size - entries.Offset) / entry.Size);
                foreach (int o in pso.Objects(bucket.Name))
                    for (int k = 0; k < slots; k++)
                    {
                        if (pso.Data[o + occupancy.Offset + k] == 0) continue;
                        int at = o + entries.Offset + k * entry.Size;
                        target.TryAdd(pso.U32(at), Read(pso, def, at + item.Offset));
                    }
            }
        }
        var library = new ClothingLibrary(bases, presets, tiles, hairPresets, hairSets, defaults);
        library._hairFlags.UnionWith(flags);
        foreach (var (k, v) in underSets) library._underSets.TryAdd(k, v);
        return library;
    }

    private static void ReadDefaults(PsoFile pso, Dictionary<uint, ulong>[] defaults)
    {
        if (!pso.Structs.TryGetValue(DefaultsRoot, out var root)) return;
        foreach (int o in pso.Objects(DefaultsRoot))
            for (int l = 0; l < DefaultLists.Length; l++)
            {
                if (MetaReader.Member(root, DefaultLists[l]) is not { } map) continue;
                int at = o + map.Offset;
                int buckets = (int)pso.U32(at);
                ulong reference = pso.U64(at + 8);
                int block = (int)(reference & 0xfff) - 1;
                if (buckets is <= 0 or > 4096 || block < 0 || block >= pso.Blocks.Count || pso.Resolve(reference) is not { } first) continue;
                if (!pso.Structs.TryGetValue(pso.Blocks[block].Hash, out var bucket) || MetaReader.Member(bucket, Occupancy) is not { } occupancy || MetaReader.Member(bucket, Entries) is not { } entries) continue;
                if (!pso.Structs.TryGetValue(bucket.Name - 1, out var entry) || MetaReader.Member(entry, 0x063fa3f2) is not { } item) continue;
                bool wide = (item.Type & 0xff) == 0x4f;
                int slots = Math.Max(1, (bucket.Size - entries.Offset) / entry.Size);
                for (int b = 0; b < buckets; b++)
                    for (int k = 0; k < slots; k++)
                    {
                        int head = first + b * bucket.Size;
                        if (pso.Data[head + occupancy.Offset + k] == 0) continue;
                        int e = head + entries.Offset + k * entry.Size;
                        defaults[l].TryAdd(pso.U32(e), wide ? pso.U64(e + item.Offset) : pso.U32(e + item.Offset));
                    }
            }
    }

    private static int Offset(SchemaStruct def, uint member) => MetaReader.Member(def, member)?.Offset ?? -1;

    public static ulong TextureRef(PsoFile pso, SchemaStruct owner, int at, uint member)
    {
        if (MetaReader.Member(owner, member) is not { } m || !pso.Structs.TryGetValue(m.Reference, out var reference)) return 0;
        int hash = Offset(reference, Name), enable = Offset(reference, Enable);
        if (hash < 0 || enable < 0 || pso.Data[at + m.Offset + enable] == 0) return 0;
        return pso.U64(at + m.Offset + hash);
    }

    private static void ReadUnder(PsoFile pso, HashSet<uint> flags, Dictionary<uint, HairUnderLayer?[]> sets)
    {
        if (pso.Structs.TryGetValue(HairPresetStruct, out var preset) && Offset(preset, HairFlag) is >= 0 and var flag)
            foreach (int o in pso.Objects(HairPresetStruct))
                if (pso.Data[o + flag] != 0) flags.Add(pso.U32(o));
        if (!pso.Structs.TryGetValue(UnderStruct, out var under) || !pso.Structs.TryGetValue(UnderSetStruct, out var set)) return;
        float F(int o, uint member, float fallback) => Offset(under, member) is >= 0 and var at ? pso.F32(o + at) : fallback;
        bool B(int o, uint member) => Offset(under, member) is >= 0 and var at && pso.Data[o + at] != 0;
        var layers = new Dictionary<uint, (int Object, ulong Mask, ulong Direction, ulong Detail)>();
        foreach (int o in pso.Objects(UnderStruct))
            layers.TryAdd(pso.U32(o), (o, TextureRef(pso, under, o, 0xfaf8f32f), TextureRef(pso, under, o, 0x3395c260), TextureRef(pso, under, o, 0x38049c16)));
        int setZone = Offset(set, Zone);
        foreach (int o in pso.Objects(UnderSetStruct))
        {
            var slots = new HairUnderLayer?[HairSlots.Length];
            for (int i = 0; i < HairSlots.Length; i++)
            {
                if (MetaReader.Member(set, HairSlots[i]) is not { } slot || !pso.Structs.TryGetValue(slot.Reference, out var slotDef) || Offset(slotDef, Name) is not (>= 0 and var nameAt)) continue;
                if (!layers.TryGetValue(pso.U32(o + slot.Offset + nameAt), out var l) || l.Mask == 0 || l.Direction == 0 || l.Detail == 0) continue;
                int lo = l.Object;
                byte zone = Offset(under, Zone) is >= 0 and var z ? pso.Data[lo + z] : setZone >= 0 ? pso.Data[o + setZone] : (byte)0;
                slots[i] = new HairUnderLayer(i, zone, l.Mask, l.Direction, l.Detail, F(lo, 0x03a9e780, 0.1f), F(lo, 0x0a43bed0, 0.9f), F(lo, 0xef2774fe, 1f), F(lo, 0xa025b3e6, 20f),
                    F(lo, 0x83916844, 10f), F(lo, 0xdc786517, 1f), B(lo, 0xe7b37fd7), B(lo, 0xd7096b7a), B(lo, 0xbc503608));
            }
            if (slots.Any(s => s is not null)) sets.TryAdd(pso.U32(o), slots);
        }
    }

    public IReadOnlyList<HairPaint> UnderPaints(uint layerSet, uint presetSet, byte zone)
    {
        var result = new List<HairPaint>();
        if (!_underSets.TryGetValue(layerSet, out var slots)) return result;
        var set = _hairSets.GetValueOrDefault(presetSet);
        foreach (var layer in slots)
        {
            if (layer is null || layer.Zone != zone) continue;
            uint name = set is not null && _hairPresets.ContainsKey(set[layer.Slot]) ? set[layer.Slot] : presetSet;
            if (!_hairPresets.TryGetValue(name, out var colours) || _hairFlags.Contains(name)) continue;
            result.Add(new HairPaint(layer, Channels(colours.Root), Channels(colours.Tip)));
        }
        return result;
    }

    private static System.Numerics.Vector3 Channels(uint rgb) => new((rgb & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, ((rgb >> 16) & 0xff) / 255f);

    private static Record Read(PsoFile pso, SchemaStruct def, int at)
    {
        uint[] Array8(uint member)
        {
            var values = new uint[SubMaterials];
            if (MetaReader.Member(def, member) is { } b)
                for (int k = 0; k < SubMaterials; k++) values[k] = pso.U32(at + b.Offset + 4 * k);
            return values;
        }
        (int Count, int List)? List(uint member)
        {
            if (MetaReader.Member(def, member) is not { } c) return null;
            int count = (int)pso.U32(at + c.Offset);
            return count is > 0 and < 4096 && pso.Resolve(pso.U64(at + c.Offset + 8)) is { } list ? (count, list) : null;
        }
        Param[] Small(uint member)
        {
            if (List(member) is not var (count, list)) return [];
            var values = new Param[count];
            for (int k = 0; k < count; k++)
            {
                int p = list + 12 * k;
                values[k] = new Param(pso.U32(p), pso.U32(p + 4), pso.Data[p + 8], pso.Data[p + 9]);
            }
            return values;
        }
        Param[] Wide(uint member)
        {
            if (List(member) is not var (count, list)) return [];
            var values = new Param[count];
            for (int k = 0; k < count; k++)
            {
                int p = list + 24 * k;
                values[k] = new Param(pso.U32(p), pso.U64(p + 8), pso.Data[p + 16], pso.Data[p + 17]);
            }
            return values;
        }
        uint tile = MetaReader.Member(def, BaseTile) is { } t ? pso.U32(at + t.Offset) : 0;
        return new Record(Array8(PresetBases), Array8(PresetTiles), tile, Small(Colours), Small(Floats), Small(Ints), Wide(Textures));
    }

    private static void ReadHair(PsoFile pso, Dictionary<uint, (uint, uint)> presets, Dictionary<uint, uint[]> sets)
    {
        if (pso.Structs.TryGetValue(HairPresetStruct, out var preset) && MetaReader.Member(preset, HairRoot) is { } root && MetaReader.Member(preset, HairTip) is { } tip)
            foreach (int o in pso.Objects(HairPresetStruct))
                presets.TryAdd(pso.U32(o), (Rgb(pso.U32(o + root.Offset)), Rgb(pso.U32(o + tip.Offset))));
        if (!pso.Structs.TryGetValue(HairSetStruct, out var set)) return;
        var slots = HairSlots.Select(h => MetaReader.Member(set, h)?.Offset).ToArray();
        if (slots.Any(s => s is null)) return;
        foreach (int o in pso.Objects(HairSetStruct))
            sets.TryAdd(pso.U32(o), [.. slots.Select(s => pso.U32(o + s!.Value))]);
    }

    public (uint Root, uint Tip)[]? HairTone(uint name)
    {
        if (!_hairPresets.TryGetValue(name, out var own)) return null;
        var set = _hairSets.GetValueOrDefault(name);
        return [.. Enumerable.Range(0, HairSlots.Length).Select(i => set is not null && _hairPresets.TryGetValue(set[i], out var p) ? p : own)];
    }

    public bool Has(uint preset) => _presets.ContainsKey(preset);

    public uint? Colour(uint preset, int sub)
    {
        if (!_presets.TryGetValue(preset, out var p)) return null;
        foreach (var c in p.Colours)
            if (c.Name == TileTint && c.Index == 0 && c.Sub == sub) return Rgb((uint)c.Value);
        if (sub < p.Bases.Length && _bases.TryGetValue(p.Bases[sub], out var b))
        {
            foreach (var c in b.Colours)
                if (c.Name == TileTint && c.Index == 0) return Rgb((uint)c.Value);
        }
        return null;
    }

    public uint?[] ColoursOf(uint preset) => [.. Enumerable.Range(0, SubMaterials).Select(s => Colour(preset, s))];

    private IEnumerable<Record> Chain(Record preset, int sub)
    {
        yield return preset;
        Record? baseRecord = sub < preset.Bases.Length && _bases.TryGetValue(preset.Bases[sub], out var b) ? b : null;
        if (baseRecord is not null) yield return baseRecord;
        uint tile = sub < preset.Tiles.Length && preset.Tiles[sub] != 0 ? preset.Tiles[sub] : baseRecord?.Tile ?? 0;
        if (tile != 0 && _tiles.TryGetValue(tile, out var t)) yield return t;
    }

    private static bool Matches(byte owner, int sub, bool own) => !own || owner == sub || owner == 255;

    private ulong? Value(Record preset, int sub, uint name, Func<Record, Param[]> list)
    {
        bool own = true;
        foreach (var r in Chain(preset, sub))
        {
            foreach (var p in list(r))
                if (p.Name == name && (p.Index is 0 or 255) && Matches(p.Sub, sub, own)) return p.Value;
            own = false;
        }
        return null;
    }

    private ulong Texture(Record preset, int sub, uint name)
    {
        bool own = true;
        foreach (var r in Chain(preset, sub))
        {
            foreach (var t in r.Textures)
                if (t.Name == name && t.Value != 0 && Matches(t.Sub, sub, own)) return t.Value;
            own = false;
        }
        return 0;
    }

    public SubSurface[]? SurfacesOf(uint preset)
    {
        if (!_presets.TryGetValue(preset, out var p)) return null;
        var surfaces = new SubSurface[SubMaterials];
        for (int s = 0; s < SubMaterials; s++)
        {
            float metal = Value(p, s, TileMetallic, r => r.Floats) is { } m ? BitConverter.UInt32BitsToSingle((uint)m) : 0f;
            float roughMult = Value(p, s, TileRoughnessMultiplier, r => r.Floats) is { } rm ? BitConverter.UInt32BitsToSingle((uint)rm) : 1f;
            uint flags = (uint)((Value(p, s, TileFlags, r => r.Ints) ?? 0) | (Value(p, s, TilePresetFlags, r => r.Ints) ?? 0));
            surfaces[s] = new SubSurface(Math.Clamp(roughMult, 0f, 4f), Math.Clamp(metal, 0f, 1f), Texture(p, s, TileMaterialMap), (flags & MetalMapFlag) != 0);
        }
        return surfaces;
    }

    private static readonly uint TileScale = Joaat.Hash("tilescale"), TileRotation = Joaat.Hash("tilerotation"), TileNormalMap = Joaat.Hash("tilenormalmap");
    private static readonly uint MaskMap = Joaat.Hash("tintmaskmap"), MaskTint = Joaat.Hash("tintmasktint"), MaskOpacity = Joaat.Hash("tintmaskopacity"), MaskFlags = Joaat.Hash("tintmaskflags");
    private static readonly uint MaskScale = Joaat.Hash("tintmaskscale"), MaskRotation = Joaat.Hash("tintmaskrotation"), MaskTranslation = Joaat.Hash("tintmasktranslation");
    private static readonly uint MaskRoughness = Joaat.Hash("tintmaskroughness"), MaskRoughnessOpacity = Joaat.Hash("tintmaskroughnessopacity");
    private static readonly uint MaskMetallic = Joaat.Hash("tintmaskmetallic"), MaskMetallicOpacity = Joaat.Hash("tintmaskmetallicopacity");
    private static readonly uint PatternMap = Joaat.Hash("tintablepatternmap"), PatternTint = Joaat.Hash("tintablepatterntint"), PatternOpacity = Joaat.Hash("tintablepatternopacity");
    private static readonly uint PatternScale = Joaat.Hash("tintablepatternscale"), PatternRotation = Joaat.Hash("tintablepatternrotation"), PatternTranslation = Joaat.Hash("tintablepatterntranslation");
    private static readonly uint AlbedoVariation = Joaat.Hash("albedovariationblendamount"), CurvatureBlend = Joaat.Hash("curvatureblendamount"), CurvatureMultiplier = Joaat.Hash("curvaturemultiplier");
    private static readonly uint CurvatureMidtone = Joaat.Hash("curvatureblendmidtone"), AbrasionBlend = Joaat.Hash("abrasionmapblendamount"), AbrasionMidtone = Joaat.Hash("abrasionmapblendmidtone");
    private static readonly uint RoughnessBlend = Joaat.Hash("roughnessmapblendamount"), RoughnessMidtone = Joaat.Hash("roughnessmapblendmidtone");
    private static readonly uint StitchesBlend = Joaat.Hash("stitchesblendamount"), StitchTint = Joaat.Hash("stitchtint");
    private static readonly uint SheenColour = Joaat.Hash("sheencolor"), SheenBlend = Joaat.Hash("sheenblend"), SheenRoughness = Joaat.Hash("sheenfallbackroughness");

    private Record? BaseOf(Record preset, int sub) => sub >= 0 && sub < preset.Bases.Length && _bases.TryGetValue(preset.Bases[sub], out var b) ? b : null;

    private Record? TileOf(Record preset, int sub)
    {
        uint tile = sub >= 0 && sub < preset.Tiles.Length && preset.Tiles[sub] != 0 ? preset.Tiles[sub] : BaseOf(preset, sub)?.Tile ?? 0;
        return tile != 0 && _tiles.TryGetValue(tile, out var t) ? t : null;
    }

    private ulong? Find(Record preset, int sub, Func<Record, Param[]> list, uint name, int index, int fallback, bool tile = false, bool shared = true)
    {
        bool Hit(Param x) => x.Name == name && (x.Index == index || index is 0 or 255 && x.Index is 0 or 255);
        if (sub >= 0)
            foreach (var x in list(preset))
                if (Hit(x) && x.Sub == sub) return x.Value;
        if (shared || sub < 0)
            foreach (var x in list(preset))
                if (Hit(x) && x.Sub == 255) return x.Value;
        if (sub >= 0)
        {
            if (BaseOf(preset, sub) is { } b)
                foreach (var x in list(b))
                    if (Hit(x)) return x.Value;
            if (tile && TileOf(preset, sub) is { } t)
                foreach (var x in list(t))
                    if (Hit(x)) return x.Value;
        }
        return fallback >= 0 && _defaults[fallback].TryGetValue(name, out var d) ? d : null;
    }

    private float? FloatOf(Record preset, int sub, uint name, int index, bool tile = false, bool defaults = true) =>
        Find(preset, sub, r => r.Floats, name, index, defaults ? DefaultFloats : -1, tile) is { } v ? BitConverter.UInt32BitsToSingle((uint)v) : null;

    private uint? ColourOf(Record preset, int sub, uint name, int index, bool shared = true) =>
        Find(preset, sub, r => r.Colours, name, index, -1, shared: shared) is { } v ? (uint)v : null;

    private float DefaultFloat(uint name, float otherwise) =>
        _defaults[DefaultFloats].TryGetValue(name, out var v) ? BitConverter.UInt32BitsToSingle((uint)v) : otherwise;

    public GarmentFabric? Fabric(uint preset)
    {
        if (!_presets.TryGetValue(preset, out var p)) return null;
        var subs = new FabricSub?[SubMaterials];
        for (int s = 0; s < SubMaterials; s++)
        {
            if (ColourOf(p, s, TileTint, 0, shared: false) is not { } colour) continue;
            uint? colour2 = ColourOf(p, s, TileTint, 2, shared: false) is { } c2 and not 0 ? c2 : null;
            var tile = TileOf(p, s);
            ulong TileTexture(uint name) => tile?.Textures.FirstOrDefault(x => x.Name == name && x.Value != 0)?.Value ?? 0;
            float scale = FloatOf(p, s, TileScale, 0, tile: true) ?? 1f;
            float rotation = FloatOf(p, s, TileRotation, 0, tile: true) ?? 0f;
            FabricPlace Place(uint scaleName, uint rotationName, uint shiftName, int pair, int single)
            {
                float? u = FloatOf(p, s, scaleName, pair), v = FloatOf(p, s, scaleName, pair + 1);
                return new FabricPlace(u ?? scale, v ?? u ?? scale, FloatOf(p, s, rotationName, single) ?? 0f, FloatOf(p, s, shiftName, pair) ?? 0f, FloatOf(p, s, shiftName, pair + 1) ?? 0f);
            }
            var layers = new List<FabricLayer>();
            for (int l = 0; l < 4; l++)
            {
                if (Find(p, s, r => r.Textures, MaskMap, l, DefaultTextures) is not { } mask || mask == 0) continue;
                float opacity = Math.Max(0f, FloatOf(p, s, MaskOpacity, l) ?? 0f);
                float roughOpacity = Math.Clamp(FloatOf(p, s, MaskRoughnessOpacity, l) ?? 0f, 0f, 1f);
                float metalOpacity = Math.Clamp(FloatOf(p, s, MaskMetallicOpacity, l) ?? 0f, 0f, 1f);
                if (opacity <= 0 && roughOpacity <= 0 && metalOpacity <= 0) continue;
                uint flags = (uint)(Find(p, s, r => r.Ints, MaskFlags, l, DefaultInts) ?? 0);
                layers.Add(new FabricLayer(mask, ColourOf(p, s, MaskTint, l), ColourOf(p, s, MaskTint, 4 + l), opacity,
                    Math.Clamp(FloatOf(p, s, MaskRoughness, l) ?? 0f, 0f, 1f), roughOpacity, Math.Clamp(FloatOf(p, s, MaskMetallic, l) ?? 0f, 0f, 1f), metalOpacity,
                    (flags & 4) != 0, Place(MaskScale, MaskRotation, MaskTranslation, 2 * l, l)));
            }
            FabricPattern? pattern = null;
            float patternOpacity = FloatOf(p, s, PatternOpacity, 255) ?? 1f;
            if (Find(p, s, r => r.Textures, PatternMap, 255, DefaultTextures) is { } map and not 0 && patternOpacity > 0)
                pattern = new FabricPattern(map, patternOpacity, Place(PatternScale, PatternRotation, PatternTranslation, 0, 255),
                    [.. Enumerable.Range(0, 3).Select(i => ColourOf(p, s, PatternTint, i))], [.. Enumerable.Range(3, 3).Select(i => ColourOf(p, s, PatternTint, i))]);
            uint tileFlags = (uint)((Find(p, s, r => r.Ints, TileFlags, 0, DefaultInts, tile: true) ?? 0) | (Find(p, s, r => r.Ints, TilePresetFlags, 0, DefaultInts, tile: true) ?? 0));
            subs[s] = new FabricSub(colour, colour2, TileTexture(TileMaterialMap), TileTexture(TileNormalMap), scale, rotation, pattern, layers,
                FloatOf(p, s, CurvatureBlend, 0) ?? 0f, FloatOf(p, s, CurvatureMultiplier, 0) ?? 1f, FloatOf(p, s, AbrasionBlend, 0) ?? 0f,
                FloatOf(p, s, TileRoughnessMultiplier, 0, tile: true) ?? 1f, Math.Clamp(FloatOf(p, s, TileMetallic, 0, tile: true) ?? 0f, 0f, 1f), (tileFlags & MetalMapFlag) != 0,
                Math.Clamp(FloatOf(p, s, RoughnessBlend, 0, tile: true) ?? 1f, 0f, 1f));
        }
        if (subs.All(x => x is null)) return null;
        uint?[] stitchTints = [.. Enumerable.Range(0, 3).Select(i => ColourOf(p, -1, StitchTint, i) is { } c && c >> 24 != 0 ? c : (uint?)null)];
        float stitchBlend = FloatOf(p, -1, StitchesBlend, 0, defaults: false) ?? (stitchTints.Any(t => t is not null) ? DefaultFloat(StitchesBlend, 1f) : 0f);
        uint? sheenColour = ColourOf(p, -1, SheenColour, 0) ?? (_defaults[DefaultColours].TryGetValue(SheenColour, out var sc) ? (uint)sc : null);
        return new GarmentFabric(subs, FloatOf(p, -1, AlbedoVariation, 0) ?? 0f, FloatOf(p, -1, CurvatureMidtone, 0) ?? 0.5f, FloatOf(p, -1, AbrasionMidtone, 0) ?? 0.5f,
            FloatOf(p, -1, RoughnessMidtone, 0) ?? 0.5f, Math.Clamp(stitchBlend, 0f, 1f), stitchTints, sheenColour, FloatOf(p, -1, SheenBlend, 0), FloatOf(p, -1, SheenRoughness, 0));
    }

    private static uint Rgb(uint abgr) => abgr & 0x00ff_ffff;
}
