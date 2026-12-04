/* RAGEFORGE - Vehicle Paint */

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public readonly record struct VehicleCoat(
    uint Name,
    bool UseClearCoat, float ClearCoatIntensity, float ClearCoatRoughness,
    bool UseFlakes, float FlakeCoverage, float FlakeSize, float FlakeOrientation,
    bool OverrideBaseRoughness, float BaseRoughness,
    bool UseAnisotropy, float AnisotropyIntensity,
    float FilmIor, float FilmThickness,
    float SheenIntensity, float SheenFade, float SheenReflectance)
{
    public string Describe()
    {
        var parts = new List<string>();
        if (UseClearCoat) parts.Add(FormattableString.Invariant($"clear coat {ClearCoatIntensity:0.##} rough {ClearCoatRoughness:0.##}"));
        if (UseFlakes) parts.Add(FormattableString.Invariant($"flakes {FlakeCoverage:0.##} size {FlakeSize:0.###} tilt {FlakeOrientation:0.###}"));
        if (FilmThickness > 0) parts.Add(FormattableString.Invariant($"film {FilmThickness:0.##} ior {FilmIor:0.##}"));
        if (SheenIntensity > 0) parts.Add(FormattableString.Invariant($"sheen {SheenIntensity:0.##}"));
        if (UseAnisotropy) parts.Add(FormattableString.Invariant($"anisotropy {AnisotropyIntensity:0.##}"));
        if (OverrideBaseRoughness) parts.Add(FormattableString.Invariant($"base rough {BaseRoughness:0.##}"));
        return parts.Count == 0 ? "plain" : string.Join(", ", parts);
    }
}

public readonly record struct VehicleSurface(uint Name, float MetalLow, float MetalHigh, float RoughLow, float RoughHigh, uint WearColour, uint Ladder);

public readonly record struct VehicleColourRecord(uint Name, uint Colour, int Mode, int Row);

public readonly record struct VehiclePart(uint Colour, uint Surface, uint Coat);

public sealed class VehiclePaint
{
    public const uint PartSet = 0xf14244fd;
    public const uint SetColours = 0x78476477;
    public const uint SetSurfaces = 0x9ac2b332;
    public const uint ColourEntries = 0x2efff0ae;
    public const uint EntryColour = 0x4f9f7603;
    public const uint EntryCoat = 0x96479496;
    public const uint SurfaceEntries = 0x4e3e21e7;
    public const uint EntrySurface = 0x8576d517;
    public const uint ColourRecord = 0xf1379639;
    public const uint ColourMode = 0xadb52ec3;
    public const uint ColourRow = 0xc8313558;
    public const uint SurfaceRecord = 0x9e4de959;
    public const uint SurfaceLayer = 0x2cc72f7c;
    public const uint SurfaceWearColour = 0x5cffe5e0;
    public const uint SurfaceLadder = 0xe9aaa040;
    public const uint LayerRecord = 0x307f162c;
    public const uint RoughLow = 0xe4be3b70;
    public const uint RoughHigh = 0x26e5d460;
    public const uint MetalLow = 0xf763652d;
    public const uint MetalHigh = 0x09dd33c1;
    public const uint CoatRecord = 0x2b84f07e;
    public const uint DefaultCoat = 0xe4df46d5;
    public const uint PrimaryPaint = 0x26400a11;
    public const uint Name = 0xe6e17f14;
    public const uint Colour = 0x5bdc13e3;

    public required IReadOnlyDictionary<uint, uint> Colours { get; init; }
    public required IReadOnlyDictionary<ulong, uint[]> PartSets { get; init; }
    public IReadOnlyDictionary<ulong, VehiclePart[]> Parts { get; init; } = new Dictionary<ulong, VehiclePart[]>();
    public IReadOnlyDictionary<uint, VehicleColourRecord> ColourRecords { get; init; } = new Dictionary<uint, VehicleColourRecord>();
    public IReadOnlyDictionary<uint, VehicleSurface> Surfaces { get; init; } = new Dictionary<uint, VehicleSurface>();
    public IReadOnlyDictionary<uint, VehicleCoat> Coats { get; init; } = new Dictionary<uint, VehicleCoat>();
    public VehicleLookLibrary? Looks { get; init; }

    public PartLook[]? Look(VehiclePart[] set, IEnumerable<uint> configurationParts, Func<uint, uint[]?>? own = null)
    {
        if (Looks is not { } library) return null;
        var look = library.Base(set);
        library.Apply(look, library.Modifiers(own ?? (_ => null), configurationParts), Coats.Keys.ToHashSet());
        return look;
    }

    private static string Key(uint hash) => FieldNames.Of(hash);

    public static VehicleCoat ReadCoat(JsonObject o)
    {
        bool B(uint h) => o[Key(h)] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        float F(uint h) => MetaJson.F(o[Key(h)]) ?? 0f;
        return new VehicleCoat(MetaJson.U(o[Key(Name)]) ?? 0,
            B(0xf6d2a18e), F(0xf0310a8b), F(0xc5cb49ba),
            B(0xe57c6a65), F(0xdf5b7432), F(0xef79abb2), F(0xa17adbe1),
            B(0x4bd9d63e), F(0xc92019cc),
            B(0x495363e4), F(0xd92602db),
            F(0x5f4aa231), F(0x85d188cc),
            F(0x210d19b3), F(0x469c3c58), F(0x850e331c));
    }

    public static void ReadLibrary(RageResource r, IDictionary<uint, uint> colours, IDictionary<uint, VehicleColourRecord> records, IDictionary<uint, VehicleSurface> surfaces, IDictionary<uint, VehicleCoat> coats)
    {
        var meta = new MetaReader(r);
        if (!meta.Has(ColourRecord) && !meta.Has(CoatRecord) && !meta.Has(SurfaceRecord)) return;
        var json = new MetaJson(meta);
        foreach (var o in json.All(ColourRecord))
        {
            if (MetaJson.U(o[Key(Name)]) is not { } name) continue;
            uint colour = MetaJson.U(o[Key(Colour)]) ?? 0;
            colours.TryAdd(name, colour);
            int mode = (int)(MetaJson.Integer(o[Key(ColourMode)]) ?? 0);
            int row = (int)(MetaJson.Integer(o[Key(ColourRow)]) ?? -1);
            records.TryAdd(name, new VehicleColourRecord(name, colour, mode, row));
        }
        var layers = new Dictionary<uint, (float, float, float, float)>();
        foreach (var o in json.All(LayerRecord))
            if (MetaJson.U(o[Key(Name)]) is { } name)
                layers.TryAdd(name, (MetaJson.F(o[Key(MetalLow)]) ?? 0, MetaJson.F(o[Key(MetalHigh)]) ?? 0, MetaJson.F(o[Key(RoughLow)]) ?? 0.5f, MetaJson.F(o[Key(RoughHigh)]) ?? 0.5f));
        foreach (var o in json.All(SurfaceRecord))
        {
            if (MetaJson.U(o[Key(Name)]) is not { } name) continue;
            var (ml, mh, rl, rh) = MetaJson.U(o[Key(SurfaceLayer)]) is { } layer && layers.TryGetValue(layer, out var l) ? l : (0f, 0f, 0.5f, 0.5f);
            surfaces.TryAdd(name, new VehicleSurface(name, ml, mh, rl, rh, MetaJson.U(o[Key(SurfaceWearColour)]) ?? 0, MetaJson.U(o[Key(SurfaceLadder)]) ?? 0));
        }
        foreach (var o in json.All(CoatRecord))
        {
            var coat = ReadCoat(o);
            if (coat.Name != 0) coats.TryAdd(coat.Name, coat);
        }
    }

    public static Dictionary<uint, uint> ReadLibrary(RageResource r)
    {
        var colours = new Dictionary<uint, uint>();
        ReadLibrary(r, colours, new Dictionary<uint, VehicleColourRecord>(), new Dictionary<uint, VehicleSurface>(), new Dictionary<uint, VehicleCoat>());
        return colours;
    }

    public static Dictionary<ulong, VehiclePart[]> ReadParts(RageResource r)
    {
        var result = new Dictionary<ulong, VehiclePart[]>();
        var meta = new MetaReader(r);
        if (!meta.Has(PartSet)) return result;
        var json = new MetaJson(meta);
        foreach (var o in json.All(PartSet))
        {
            if (MetaJson.U64Of(o[Key(Name)]) is not { } name) continue;
            var colourList = (MetaJson.Items(o[Key(SetColours)]).FirstOrDefault() as JsonObject)?[Key(ColourEntries)] as JsonArray;
            var surfaceList = (MetaJson.Items(o[Key(SetSurfaces)]).FirstOrDefault() as JsonObject)?[Key(SurfaceEntries)] as JsonArray;
            if (colourList is not { Count: 256 }) continue;
            var parts = new VehiclePart[256];
            for (int k = 0; k < 256; k++)
            {
                var c = colourList[k] as JsonObject;
                var s = surfaceList is { Count: 256 } ? surfaceList[k] as JsonObject : null;
                parts[k] = new VehiclePart(MetaJson.U(c?[Key(EntryColour)]) ?? 0, MetaJson.U(s?[Key(EntrySurface)]) ?? 0, MetaJson.U(c?[Key(EntryCoat)]) ?? 0);
            }
            result.TryAdd(name, parts);
        }
        return result;
    }

    public static Dictionary<ulong, uint[]> ReadPartSets(RageResource r) =>
        ReadParts(r).ToDictionary(kv => kv.Key, kv => kv.Value.Select(p => p.Colour).ToArray());

    public static VehiclePaint Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var colours = new ConcurrentDictionary<uint, uint>();
        var records = new ConcurrentDictionary<uint, VehicleColourRecord>();
        var surfaces = new ConcurrentDictionary<uint, VehicleSurface>();
        var coats = new ConcurrentDictionary<uint, VehicleCoat>();
        var parts = new ConcurrentDictionary<ulong, VehiclePart[]>();
        var looks = new ConcurrentBag<VehicleLookLibrary>();
        Parallel.ForEach(index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Archive is "packs.rpf" or "data.rpf"), e =>
        {
            try
            {
                var r = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false);
                if (e.Archive == "data.rpf")
                {
                    ReadLibrary(r, colours, records, surfaces, coats);
                    if (VehicleLookLibrary.Read(new MetaReader(r)) is { } look) looks.Add(look);
                }
                else
                    foreach (var (k, v) in ReadParts(r)) parts.TryAdd(k, v);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or FormatException)
            {
            }
        });
        return new VehiclePaint
        {
            Colours = new Dictionary<uint, uint>(colours),
            PartSets = parts.ToDictionary(kv => kv.Key, kv => kv.Value.Select(p => p.Colour).ToArray()),
            Parts = new Dictionary<ulong, VehiclePart[]>(parts),
            ColourRecords = new Dictionary<uint, VehicleColourRecord>(records),
            Surfaces = new Dictionary<uint, VehicleSurface>(surfaces),
            Coats = new Dictionary<uint, VehicleCoat>(coats),
            Looks = looks.OrderByDescending(l => l.Colours.Count).FirstOrDefault(),
        };
    }

    public VehiclePart[]? PartsFor(IEnumerable<ulong> candidates)
    {
        foreach (ulong c in candidates)
            if (Parts.TryGetValue(c, out var set)) return set;
        return null;
    }
}
