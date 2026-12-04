/* RAGEFORGE - Pavement Network */

using System.Numerics;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public readonly record struct PavementAddress(ushort Region, ushort Index);

public sealed record PavementNode(PavementAddress Address, Vector3 Position, ushort Heading, int HeadingLength, uint Flags, PavementAddress[] Links);

public sealed record PavementLink(PavementAddress Source, PavementAddress Target, byte WidthLeft, byte WidthRight, uint Flags, uint DirectionFlags, byte PedDensity)
{
    public bool CrossRegion => Source.Region != Target.Region;
}

public sealed record PavementRegion(string Entry, ushort Id, List<PavementNode> Nodes, List<PavementLink> Links)
{
    public (Vector2 Min, Vector2 Max) Tile => Pavement.TileOf(Id);
}

public sealed class Pavement
{
    public const uint RegionStruct = 0x79986c4a;
    public const uint NodeStruct = 0x45210129;
    public const uint LinkStruct = 0x06191e31;
    public const uint NodeFlagsEnum = 0x32c03c5a;
    public const uint LinkFlagsEnum = 0xe4b48e12;
    public const uint DirectionFlagsEnum = 0x72c755fe;
    public const float TileSize = 512f;
    private const int Columns = 60;
    private const int OriginX = 30;
    private const int OriginY = 40;

    public required List<PavementRegion> Regions { get; init; }
    public required IReadOnlyDictionary<uint, PsoEnumValue[]> Enums { get; init; }
    public required int Scanned { get; init; }

    public static (Vector2 Min, Vector2 Max) TileOf(ushort region)
    {
        var min = new Vector2((region % Columns - OriginX) * TileSize, (region / Columns - OriginY) * TileSize);
        return (min, min + new Vector2(TileSize));
    }

    public Dictionary<PavementAddress, Vector3> Positions()
    {
        var result = new Dictionary<PavementAddress, Vector3>();
        foreach (var r in Regions)
            foreach (var n in r.Nodes) result.TryAdd(n.Address, n.Position);
        return result;
    }

    public static PavementRegion? Parse(string entry, byte[] data)
    {
        if (PsoFile.Parse(data) is not { } pso || !pso.Structs.ContainsKey(RegionStruct)) return null;
        int address = PsoAccess.At(pso, NodeStruct, 0x65f1b6a3, 0x00), links = PsoAccess.At(pso, NodeStruct, 0xd6353998, 0x08), position = PsoAccess.At(pso, NodeStruct, 0x0c928991, 0x20),
            heading = PsoAccess.At(pso, NodeStruct, 0xe8abc762, 0x30), headingLength = PsoAccess.At(pso, NodeStruct, 0xd7c0440f, 0x34), nodeFlags = PsoAccess.At(pso, NodeStruct, 0x4b621302, 0x38);
        int source = PsoAccess.At(pso, LinkStruct, 0xa0227ad4, 0x00), target = PsoAccess.At(pso, LinkStruct, 0xe8756d2a, 0x04), left = PsoAccess.At(pso, LinkStruct, 0xe1133363, 0x08),
            right = PsoAccess.At(pso, LinkStruct, 0xbc796b34, 0x09), linkFlags = PsoAccess.At(pso, LinkStruct, 0x4b621302, 0x0c), direction = PsoAccess.At(pso, LinkStruct, 0x36e139d4, 0x10),
            density = PsoAccess.At(pso, LinkStruct, 0xe69e7db0, 0x14);
        PavementAddress Address(int o) => new(pso.U16(o), pso.U16(o + 2));
        var nodes = new List<PavementNode>();
        var regions = new Dictionary<ushort, int>();
        foreach (int o in pso.Objects(NodeStruct))
        {
            var a = Address(o + address);
            regions[a.Region] = regions.GetValueOrDefault(a.Region) + 1;
            var linked = new List<PavementAddress>();
            int count = pso.U16(o + links + 8);
            if (count is > 0 and <= 256 && pso.Resolve(pso.U64(o + links)) is { } at)
                for (int i = 0; i < count && at + 4 * i + 4 <= pso.Data.Length; i++) linked.Add(Address(at + 4 * i));
            nodes.Add(new PavementNode(a, PsoAccess.V3(pso, o + position), pso.U16(o + heading), (int)pso.U32(o + headingLength), pso.U32(o + nodeFlags), [.. linked]));
        }
        var edges = new List<PavementLink>();
        foreach (int o in pso.Objects(LinkStruct))
            edges.Add(new PavementLink(Address(o + source), Address(o + target), PsoAccess.U8(pso, o + left), PsoAccess.U8(pso, o + right), pso.U32(o + linkFlags), pso.U32(o + direction), PsoAccess.U8(pso, o + density)));
        if (nodes.Count == 0 && edges.Count == 0) return null;
        ushort id = regions.Count > 0 ? regions.MaxBy(kv => kv.Value).Key : edges[0].Source.Region;
        return new PavementRegion(entry, id, nodes, edges);
    }

    public static Pavement Load(IReadOnlyList<IndexEntry> index, string root)
    {
        var candidates = index.Where(e => e.Kind == Carve.ResourceKind.Pso && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)).ToList();
        var found = new System.Collections.Concurrent.ConcurrentBag<(PavementRegion Region, IReadOnlyDictionary<uint, PsoEnumValue[]> Enums)>();
        var needle = BitConverter.GetBytes(RegionStruct);
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, e =>
        {
            try
            {
                var data = e.ReadAll(Path.Combine(root, e.Archive));
                if (data.AsSpan().IndexOf(needle) < 0 || Parse(e.Display, data) is not { } region) return;
                found.Add((region, PsoAccess.Enums(data)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        var enums = new Dictionary<uint, PsoEnumValue[]>();
        foreach (var f in found)
            foreach (var (k, v) in f.Enums) enums.TryAdd(k, v);
        return new Pavement { Regions = [.. found.Select(f => f.Region).OrderBy(r => r.Id).ThenBy(r => r.Entry, StringComparer.Ordinal)], Enums = enums, Scanned = candidates.Count };
    }
}
