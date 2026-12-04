/* RAGEFORGE - Road Network */

using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public readonly record struct RoadNode(Vector3 Position, uint Address, uint Street, float SpeedLimit, int FirstLink);

public readonly record struct RoadLink(uint Target, int Length, byte LanesTo, byte LanesFrom, uint Flags);

public sealed class RoadNetwork
{
    public const uint NodeStruct = 0x0c69a100;
    public const uint LinkStruct = 0x0f2da4c2;
    private const int NodeSize = 60;
    private const int LinkSize = 20;
    private const ulong MinimumFileBytes = 256 * 1024;

    public required IReadOnlyList<RoadNode> Nodes { get; init; }
    public required IReadOnlyList<RoadLink> Links { get; init; }

    public static List<RoadNode> ReadNodes(RageResource r)
    {
        var result = new List<RoadNode>();
        foreach (int o in Objects(r, NodeStruct, NodeSize))
            result.Add(new RoadNode(new Vector3(r.F32(o), r.F32(o + 4), r.F32(o + 8)), r.U32(o + 0x14), r.U32(o + 0x20),
                (float)BitConverter.UInt16BitsToHalf(r.U16(o + 0x24)), (int)r.U32(o + 0x38)));
        return result;
    }

    public static List<RoadLink> ReadLinks(RageResource r)
    {
        var result = new List<RoadLink>();
        foreach (int o in Objects(r, LinkStruct, LinkSize))
            result.Add(new RoadLink(r.U32(o), r.U16(o + 4), r.Sys[o + 6], r.Sys[o + 7], r.U32(o + 0x0c)));
        return result;
    }

    private static IEnumerable<int> Objects(RageResource r, uint hash, int size)
    {
        foreach (var b in MapPlacement.Blocks(r))
        {
            if (b.Hash != hash || r.SysOff(b.Ptr) is not { } at || b.Size % size != 0 || at + (long)b.Size > r.Sys.Length) continue;
            for (int o = at; o + size <= at + b.Size; o += size)
                yield return o;
        }
    }

    public static RoadNetwork? Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        List<RoadNode>? nodes = null;
        List<RoadLink>? links = null;
        var gate = new Lock();
        var candidates = index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Size >= MinimumFileBytes).OrderByDescending(e => e.Size).ToList();
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, (e, state) =>
        {
            lock (gate) if (nodes is not null && links is not null) { state.Stop(); return; }
            try
            {
                var r = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false);
                var blocks = MapPlacement.Blocks(r);
                if (blocks.Exists(b => b.Hash == NodeStruct) && ReadNodes(r) is { Count: > 0 } n)
                    lock (gate) if (nodes is null || n.Count > nodes.Count) nodes = n;
                if (blocks.Exists(b => b.Hash == LinkStruct) && ReadLinks(r) is { Count: > 0 } l)
                    lock (gate) if (links is null || l.Count > links.Count) links = l;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return nodes is null || links is null ? null : new RoadNetwork { Nodes = nodes, Links = links };
    }

    public IEnumerable<(RoadNode From, RoadNode To, RoadLink Link)> Segments()
    {
        var byAddress = new Dictionary<uint, int>(Nodes.Count);
        for (int i = 0; i < Nodes.Count; i++)
            byAddress.TryAdd(Nodes[i].Address, i);
        for (int i = 0; i < Nodes.Count; i++)
        {
            int first = Nodes[i].FirstLink;
            int end = i + 1 < Nodes.Count ? Nodes[i + 1].FirstLink : Links.Count;
            if (first < 0 || end > Links.Count || first > end) continue;
            for (int k = first; k < end; k++)
                if (byAddress.TryGetValue(Links[k].Target, out int j) && j > i)
                    yield return (Nodes[i], Nodes[j], Links[k]);
        }
    }
}
