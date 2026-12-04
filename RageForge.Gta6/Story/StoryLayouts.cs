/* RAGEFORGE - Story Layouts */

using System.Collections.Concurrent;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Story;

public sealed record LayoutPlacement(string Kind, string Stage, string Entity, string Name, float[] Position)
{
    public float[]? Rotation { get; init; }
    public float[]? Scale { get; init; }
    public string? Model { get; init; }
    public string? ModelName { get; init; }
    public string? Asset { get; init; }
    public string? Outfit { get; init; }
    public string? Extra { get; init; }
    public string? Tag { get; init; }
    public float? Heading { get; init; }
    public float? Radius { get; init; }
}

public sealed record StoryLayout(string Entry, string Name, int Version, IReadOnlyList<string> Stages, IReadOnlyList<string> Groups, IReadOnlyList<LayoutPlacement> Placements)
{
    public IReadOnlyDictionary<string, int> Counts => Placements.GroupBy(p => p.Kind).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count());
}

public static class StoryLayouts
{
    public const uint Root = 0xf4fc446b;
    public const string DefaultArchive = "pack/story000/story000_script.rpf";

    private const uint Name = 0xacec22be;
    private const uint Version = 0x53149a19;
    private const uint StageOrder = 0xaf1d1ee7;
    private const uint GroupOrder = 0xa8c47879;
    private const uint Position = 0x0c928991;
    private const uint Rotation = 0x8d559faf;
    private const uint Scale = 0x3cba3fe6;
    private const uint Model = 0x0aeb2d86;
    private const uint Asset = 0x15b4f860;
    private const uint Outfit = 0x3b325f58;
    private const uint PedExtra = 0x19e4a24b;
    private const uint VolumeTag = 0x094b07ce;
    private const uint Heading = 0xe8abc762;
    private const uint Radius = 0xbb6af9a2;
    private const uint MapKey = 0x6098a50e;
    private const uint MapItem = 0x063fa3f2;

    private static readonly (uint Member, string Kind)[] Maps =
    [
        (0x6fa94088, "ped"), (0x9ebcffd7, "vehicle"), (0xa9217b9e, "object"), (0x3090c057, "secondary"), (0xe9dd4db8, "secondary"),
        (0x2679dc22, "waypoint"), (0x296e1a04, "volume"), (0xdd941a59, "sphere"),
    ];

    private static int? Field(SchemaStruct def, uint member) => def.OffsetOf(member);

    private static float[] Vec(PsoFile p, int at) => [p.F32(at), p.F32(at + 4), p.F32(at + 8)];

    private static List<string> Hashes(PsoFile p, int at)
    {
        int n = (int)Math.Min(p.U32(at), 100_000);
        var list = new List<string>();
        if (n == 0 || p.Locate(p.U64(at + 8)) is not var (_, b)) return list;
        for (int i = 0; i < n && b + 4 * (i + 1) <= p.Data.Length; i++) list.Add(p.U32(b + 4 * i).ToString("x8"));
        return list;
    }

    private static IEnumerable<(uint Stage, uint Entity, SchemaStruct Leaf, int At)> Nested(PsoFile p, int map)
    {
        int outer = p.U16(map + 16);
        if (outer == 0 || p.Locate(p.U64(map + 8)) is not var (oh, ob) || !p.Structs.TryGetValue(oh, out var od) || od.Size <= 0) yield break;
        int ok = Field(od, MapKey) ?? 0, oi = Field(od, MapItem) ?? 8;
        for (int i = 0; i < outer; i++)
        {
            int e = ob + i * od.Size;
            if (e + od.Size > p.Data.Length) yield break;
            uint stage = p.U32(e + ok);
            int inner = p.U16(e + oi + 16);
            if (inner == 0 || p.Locate(p.U64(e + oi + 8)) is not var (ih, ib) || !p.Structs.TryGetValue(ih, out var id) || id.Size <= 0) continue;
            int ik = Field(id, MapKey) ?? 0;
            var item = id.Members.FirstOrDefault(x => x.Name == MapItem);
            if (item.Name != MapItem || !p.Structs.TryGetValue(item.Reference, out var leaf)) continue;
            for (int k = 0; k < inner; k++)
            {
                int at = ib + k * id.Size;
                if (at + id.Size > p.Data.Length) break;
                yield return (stage, p.U32(at + ik), leaf, at + item.Offset);
            }
        }
    }

    public static StoryLayout? Decode(string entry, PsoFile p, IReadOnlyDictionary<uint, string>? models = null)
    {
        if (!p.Structs.TryGetValue(Root, out var rd)) return null;
        var root = p.Blocks.FirstOrDefault(b => b.Hash == Root && b.Offset >= 0);
        if (root.Hash != Root) return null;
        int ro = root.Offset;
        var placements = new List<LayoutPlacement>();
        foreach (var (member, kind) in Maps)
        {
            if (Field(rd, member) is not { } mo) continue;
            foreach (var (stage, entity, leaf, at) in Nested(p, ro + mo))
            {
                uint U(uint f) => Field(leaf, f) is { } o ? p.U32(at + o) : 0;
                float[]? V(uint f) => Field(leaf, f) is { } o ? Vec(p, at + o) : null;
                uint name = Field(leaf, Name) is { } no ? p.U32(at + no) : entity;
                uint model = U(Model);
                ulong asset = Field(leaf, Asset) is { } ao ? p.U64(at + ao) : 0;
                var placement = new LayoutPlacement(kind, stage.ToString("x8"), entity.ToString("x8"), name.ToString("x8"), V(Position) ?? [0, 0, 0]);
                placement = kind switch
                {
                    "ped" or "vehicle" or "object" or "secondary" => placement with
                    {
                        Rotation = V(Rotation), Model = model.ToString("x8"), ModelName = models is not null && models.TryGetValue(model, out var mn) ? mn : null,
                        Asset = asset != 0 ? asset.ToString("x16") : null,
                        Outfit = kind == "ped" && U(Outfit) is var of and not 0 ? of.ToString("x8") : null,
                        Extra = kind == "ped" && U(PedExtra) is var ex and not 0 ? ex.ToString("x8") : null,
                    },
                    "waypoint" => placement with { Rotation = V(Rotation) },
                    "volume" => placement with { Rotation = V(Rotation), Scale = V(Scale), Tag = U(VolumeTag) is var t and not 0 ? t.ToString("x8") : null },
                    "sphere" => placement with { Heading = Field(leaf, Heading) is { } ho ? p.F32(at + ho) : 0, Radius = Field(leaf, Radius) is { } rr ? p.F32(at + rr) : 0 },
                    _ => placement,
                };
                placements.Add(placement);
            }
        }
        return new StoryLayout(entry, (Field(rd, Name) is { } n ? p.U32(ro + n) : 0).ToString("x8"), Field(rd, Version) is { } v ? (int)p.U32(ro + v) : 0,
            Field(rd, StageOrder) is { } so ? Hashes(p, ro + so) : [], Field(rd, GroupOrder) is { } go ? Hashes(p, ro + go) : [], placements);
    }

    public static (List<StoryLayout> Layouts, int Scanned) Scan(string root, IReadOnlyList<IndexEntry> index, string archive, IReadOnlyDictionary<uint, string>? models = null)
    {
        var bag = new ConcurrentBag<StoryLayout>();
        var candidates = index.Where(e => e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && e.Kind == ResourceKind.Pso).ToList();
        Parallel.ForEach(candidates, e =>
        {
            try
            {
                var data = e.ReadAll(Path.Combine(root, e.Archive));
                if (PsoFile.IsPso(data) && PsoFile.Parse(data) is { } p && Decode($"{e.Archive}@{e.Offset:x}", p, models) is { } l) bag.Add(l);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return ([.. bag.OrderBy(l => l.Entry, StringComparer.Ordinal)], candidates.Count);
    }
}
