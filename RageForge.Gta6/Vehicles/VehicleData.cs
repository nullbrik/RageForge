/* RAGEFORGE - Vehicle Data */

using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed record VehicleConfiguration(uint Model, uint BodyColour, uint[] Parts);

public readonly record struct VehicleModelInfo(uint Model, float WheelScale, float WheelScaleRear);

public sealed record VehicleSlotOption(uint Part, float Probability);

public sealed record VehicleSlot(uint Slot, IReadOnlyList<VehicleSlotOption> Options);

public sealed record VehicleVariation(uint Name, uint Model, IReadOnlyList<uint> Palette, IReadOnlyList<VehicleSlot> Slots, IReadOnlyList<uint> Parents);

public sealed class VehicleData
{
    public const uint ConfigurationStruct = 0x51019114;
    public const uint ModelMember = 0xfb1f80ff;
    public const uint PartsMember = 0xe89b8540;
    public const uint ColourMember = 0x5bdc13e3;
    public const string Archive = "packs.rpf";
    public const uint ModelInfoStruct = 0xe59aa857;
    public const uint GameNameMember = 0x120e5836;
    public const uint WheelScaleMember = 0x933301be;
    public const uint WheelScaleRearMember = 0x76706238;

    public IReadOnlyDictionary<uint, VehicleModelInfo> Models { get; init; } = new Dictionary<uint, VehicleModelInfo>();

    public const uint VariationSetStruct = 0xfc1c7000;

    public IReadOnlyDictionary<uint, ulong[]> Links { get; init; } = new Dictionary<uint, ulong[]>();

    public const uint HandlingIdMember = 0xec41bd9c;
    public const uint PaletteMember = 0x8c866829;
    public const uint SlotsMember = 0x59a59c3e;
    public const uint SlotMember = 0x37a6f9ef;
    public const uint OptionsMember = 0xa12ff3a2;
    public const uint OptionPartMember = 0x8e6612bf;
    public const uint OptionWeightMember = 0xdc732774;
    public const uint ParentsMember = 0x03ae1cb0;
    public const uint NameMember = 0xe6e17f14;

    public IReadOnlyDictionary<uint, System.Text.Json.Nodes.JsonObject> ModelRecords { get; init; } = new Dictionary<uint, System.Text.Json.Nodes.JsonObject>();

    public IReadOnlyDictionary<uint, VehicleVariation> Variations { get; init; } = new Dictionary<uint, VehicleVariation>();

    public uint HandlingOf(uint model) => ModelRecords.TryGetValue(model, out var o) ? MetaJson.U(o[FieldNames.Of(HandlingIdMember)]) ?? 0 : 0;

    public IEnumerable<VehicleVariation> VariationsOf(uint model) => Variations.Values.Where(v => v.Model == model);

    public IEnumerable<VehicleConfiguration> ConfigurationsOf(uint model) => Configurations.Where(c => c.Model == model);

    public static VehicleVariation ReadVariation(System.Text.Json.Nodes.JsonObject o)
    {
        string K(uint h) => FieldNames.Of(h);
        var slots = MetaJson.Items(o[K(SlotsMember)]).OfType<System.Text.Json.Nodes.JsonObject>()
            .Select(s => new VehicleSlot(MetaJson.U(s[K(SlotMember)]) ?? 0, [.. MetaJson.Items(s[K(OptionsMember)]).OfType<System.Text.Json.Nodes.JsonObject>()
                .Select(x => new VehicleSlotOption(MetaJson.U(x[K(OptionPartMember)]) ?? 0, MetaJson.F(x[K(OptionWeightMember)]) ?? 100f))]))
            .ToList();
        return new VehicleVariation(MetaJson.U(o[K(NameMember)]) ?? 0, MetaJson.U(o[K(ModelMember)]) ?? 0,
            [.. MetaJson.Items(o[K(PaletteMember)]).Select(MetaJson.U).OfType<uint>()], slots,
            [.. MetaJson.Items(o[K(ParentsMember)]).Select(MetaJson.U).OfType<uint>()]);
    }

    public required IReadOnlyList<VehicleConfiguration> Configurations { get; init; }

    public VehicleConfiguration? For(uint model) => Configurations.FirstOrDefault(c => c.Model == model && c.Parts.Length > 0)
        ?? Configurations.FirstOrDefault(c => c.Model == model);

    public static VehicleData? Parse(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        if (!blocks.Exists(b => b.Hash == ConfigurationStruct) || PlacementSchema.Struct(r, ConfigurationStruct) is not { } schema) return null;
        if (schema.OffsetOf(ModelMember) is not { } modelAt || schema.OffsetOf(PartsMember) is not { } partsAt || schema.OffsetOf(ColourMember) is not { } colourAt) return null;
        var configurations = new List<VehicleConfiguration>();
        foreach (var b in blocks)
        {
            if (b.Hash != ConfigurationStruct || r.SysOff(b.Ptr) is not { } at || schema.Size <= 0 || b.Size % schema.Size != 0 || at + (long)b.Size > r.Sys.Length) continue;
            for (int o = at; o + schema.Size <= at + b.Size; o += schema.Size)
                configurations.Add(new VehicleConfiguration(r.U32(o + modelAt), r.U32(o + colourAt), Hashes(r, blocks, o + partsAt)));
        }
        var models = new Dictionary<uint, VehicleModelInfo>();
        if (PlacementSchema.Struct(r, ModelInfoStruct) is { } info && info.OffsetOf(GameNameMember) is { } nameAt)
        {
            int scaleAt = info.OffsetOf(WheelScaleMember) ?? -1, rearAt = info.OffsetOf(WheelScaleRearMember) ?? -1;
            foreach (var b in blocks)
            {
                if (b.Hash != ModelInfoStruct || r.SysOff(b.Ptr) is not { } at || info.Size <= 0 || b.Size % info.Size != 0 || at + (long)b.Size > r.Sys.Length) continue;
                for (int o = at; o + info.Size <= at + b.Size; o += info.Size)
                {
                    float front = scaleAt >= 0 ? r.F32(o + scaleAt) : 0f;
                    float rear = rearAt >= 0 ? r.F32(o + rearAt) : 0f;
                    models.TryAdd(r.U32(o + nameAt), new VehicleModelInfo(r.U32(o + nameAt), front, rear > 0 ? rear : front));
                }
            }
        }
        var links = new Dictionary<uint, HashSet<ulong>>();
        foreach (uint hash in new[] { ConfigurationStruct, VariationSetStruct })
        {
            if (PlacementSchema.Struct(r, hash) is not { } def || def.Members.FirstOrDefault(m => m.Name == ModelMember) is not { Name: ModelMember } model) continue;
            var wide = def.Members.Where(m => (m.Type & 0xff) == 0x4f).ToList();
            foreach (var b in blocks)
            {
                if (b.Hash != hash || r.SysOff(b.Ptr) is not { } at || def.Size <= 0 || b.Size % def.Size != 0 || at + (long)b.Size > r.Sys.Length) continue;
                for (int o = at; o + def.Size <= at + b.Size; o += def.Size)
                {
                    uint id = r.U32(o + model.Offset);
                    if (!links.TryGetValue(id, out var set)) links[id] = set = [];
                    foreach (var m in wide)
                        if (r.U64(o + m.Offset) is var v and not 0) set.Add(v);
                }
            }
        }
        var json = new MetaJson(new MetaReader(r));
        var records = new Dictionary<uint, System.Text.Json.Nodes.JsonObject>();
        foreach (var o in json.All(ModelInfoStruct))
            if (MetaJson.U(o[FieldNames.Of(GameNameMember)]) is { } game) records.TryAdd(game, o);
        var variations = new Dictionary<uint, VehicleVariation>();
        foreach (var o in json.All(VariationSetStruct))
        {
            var v = ReadVariation(o);
            variations.TryAdd(v.Name != 0 ? v.Name : (uint)variations.Count, v);
        }
        return configurations.Count > 0
            ? new VehicleData { Configurations = configurations, Models = models, Links = links.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()), ModelRecords = records, Variations = variations }
            : null;
    }

    private static uint[] Hashes(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, int field)
    {
        int count = (int)r.U32(field);
        if (count is <= 0 or > 4096) return [];
        ulong v = r.U64(field + 8);
        int? at = r.SysOff(v);
        if (at is null)
        {
            int index = (int)(v & 0xfff) - 1;
            long offset = (long)(v >> 20);
            if (index >= 0 && index < blocks.Count && offset < blocks[index].Size && r.SysOff(blocks[index].Ptr) is { } start) at = start + (int)offset;
        }
        if (at is not { } p || p + 4L * count > r.Sys.Length) return [];
        var result = new uint[count];
        for (int k = 0; k < count; k++) result[k] = r.U32(p + 4 * k);
        return result;
    }

    public static VehicleData? Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        foreach (var e in index.Where(e => e.Archive.Equals(Archive, StringComparison.OrdinalIgnoreCase) && e.Kind == ResourceKind.Resource && e.Sub == "7a").OrderByDescending(e => e.Size).Take(64))
        {
            try
            {
                if (Parse(e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false)) is { } data) return data;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
            }
        }
        return null;
    }
}
