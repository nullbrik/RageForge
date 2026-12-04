/* RAGEFORGE - Road Network */

using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public readonly record struct RoadNode(Vector3 Position, uint Address, uint Street, float SpeedLimit, int FirstLink,
    ulong Flags = 0, uint Key = 0, byte Grip = 0, byte RoadClass = 0, byte LinkCount = 0, byte Density = 0)
{
    public bool Has(RoadNodeFlag flag) => (Flags & 1UL << (int)flag) != 0;
}

public readonly record struct RoadLink(uint Target, int Length, byte LanesTo, byte LanesFrom, uint Flags)
{
    public bool Has(RoadLinkFlag flag) => (Flags & 1u << (int)flag) != 0;
}

public enum RoadNodeFlag
{
    NoGps = 0, SlipJunction = 1, SplitJunction = 2, WaterNode = 3, Junction = 4, InTunnel = 5, GpsOnly = 6, SlipLane = 7,
    Promoted = 8, LowBridge = 9, River = 10, NoThroughGps = 12, RiverCrossing = 13, Bridge = 14,
    HighwaySlipRoad = 17, IsInInterior = 18, TrainStation = 19, BarrierAhead = 21, HighwayExitRoad = 22, HasBikeLane = 23,
    IsRaceTrack = 24, AvoidGps = 25, NoBigVehicles = 26, SmallWorkVehicles = 27, GiveWay = 28, Stop = 29, Yield = 30, FakeJunction = 31,
    Crossing = 32, RailwayCrossing = 34, Roundabout = 35, DrawBridge = 37, AirportTaxi = 38, AirportRunway = 39,
    StayInLane = 40, Elevated = 41, RoadCrossing = 42, ManualBarrier = 43, HideGps = 46, UndergroundCarPark = 50,
}

public enum RoadLinkFlag
{
    GpsCanGoBothWays = 0, ShortCut = 2, LeadsToDeadEnd = 3, LeadsFromDeadEnd = 4, SingleTrack = 5,
}

public enum RoadClass : byte
{
    Highway, Expressway, A, B, C, Offroad, Alleyway, Private, Restricted, Service, CarPark, TrainTrack, BikeLane,
}

public enum RoadGrip : byte
{
    Default, OnRoadHighGrip, OnRoadLowGrip, OffroadHighGrip, OffroadMediumGrip, OffroadLowGrip, OffroadVeryLowGrip, StuntHighGrip,
}

public readonly record struct JunctionTurn(uint Target, float Length, Vector3 Start, Vector3 End, byte Lane);

public readonly record struct JunctionEntrance(uint Node, byte Lane, bool Stop, bool Yield, JunctionTurn[] Turns);

public readonly record struct JunctionLight(ulong Entity, byte Box);

public readonly record struct JunctionPhase(float Duration, JunctionLight[] Lights);

public sealed record RoadJunction(uint Node, JunctionEntrance[] Entrances, JunctionPhase[] Phases)
{
    public bool Signalised => Phases.Length > 0;
}

public sealed partial class RoadNetwork
{
    public const uint NodeStruct = 0x0c69a100;
    public const uint LinkStruct = 0x0f2da4c2;
    public const uint JunctionStruct = 0xeba8aebb;
    private const int JunctionSize = 88;
    private const int EntranceSize = 80;
    private const int TurnSize = 176;
    private const int PhaseSize = 24;
    private const int PhaseLightSize = 16;
    private const int NodeSize = 60;
    private const int LinkSize = 20;
    private const ulong MinimumFileBytes = 256 * 1024;

    public required IReadOnlyList<RoadNode> Nodes { get; init; }
    public required IReadOnlyList<RoadLink> Links { get; init; }
    public IReadOnlyList<RoadJunction> Junctions { get; init; } = [];

    public static IEnumerable<string> FlagNames(ulong flags, Type names)
    {
        for (int bit = 0; bit < 64; bit++)
            if ((flags & 1UL << bit) != 0)
                yield return Enum.IsDefined(names, bit) ? Enum.GetName(names, bit)! : $"bit{bit}";
    }

    public static List<RoadNode> ReadNodes(RageResource r)
    {
        var result = new List<RoadNode>();
        foreach (int o in Objects(r, NodeStruct, NodeSize))
            result.Add(new RoadNode(new Vector3(r.F32(o), r.F32(o + 4), r.F32(o + 8)), r.U32(o + 0x14), r.U32(o + 0x20),
                (float)BitConverter.UInt16BitsToHalf(r.U16(o + 0x24)), (int)r.U32(o + 0x38),
                r.U64(o + 0x0c) & ((1UL << 51) - 1), r.U32(o + 0x18), r.Sys[o + 0x2a], r.Sys[o + 0x2b], r.Sys[o + 0x2c], r.Sys[o + 0x2d]));
        return result;
    }

    public static List<RoadLink> ReadLinks(RageResource r)
    {
        var result = new List<RoadLink>();
        foreach (int o in Objects(r, LinkStruct, LinkSize))
            result.Add(new RoadLink(r.U32(o), r.U16(o + 4), r.Sys[o + 6], r.Sys[o + 7], r.U32(o + 0x0c)));
        return result;
    }

    public static List<RoadJunction> ReadJunctions(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        var result = new List<RoadJunction>();
        (byte[] Page, int At)? Resolve(ulong v)
        {
            int index = (int)(v & 0xffff) - 1;
            long offset = (long)(v >> 20);
            if (index >= 0 && index < blocks.Count && offset < blocks[index].Size)
            {
                if (r.SysOff(blocks[index].Ptr) is { } s) return (r.Sys, s + (int)offset);
                if (r.GfxOff(blocks[index].Ptr) is { } g) return (r.Gfx, g + (int)offset);
            }
            if (r.SysOff(v) is { } direct) return (r.Sys, direct);
            if (r.GfxOff(v) is { } gfx) return (r.Gfx, gfx);
            return null;
        }
        IEnumerable<(byte[] Page, int At)> Array(byte[] page, int field, int stride)
        {
            if (field < 0 || field + 16 > page.Length) yield break;
            uint count = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(field));
            if (count is 0 or > 4096 || Resolve(System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(page.AsSpan(field + 8))) is not { } at) yield break;
            if (at.At + (long)count * stride > at.Page.Length) yield break;
            for (int k = 0; k < count; k++) yield return (at.Page, at.At + k * stride);
        }
        static uint U32(byte[] p, int o) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(o));
        static float F32(byte[] p, int o) => System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(p.AsSpan(o));
        static Vector3 V3(byte[] p, int o) => new(F32(p, o), F32(p, o + 4), F32(p, o + 8));
        foreach (int j in Objects(r, JunctionStruct, JunctionSize))
        {
            var entrances = new List<JunctionEntrance>();
            foreach (var (page, e) in Array(r.Sys, j + 0x08, EntranceSize))
            {
                var turns = Array(page, e + 0x08, TurnSize).Select(t => new JunctionTurn(U32(t.Page, t.At + 0x78), F32(t.Page, t.At + 0x8c),
                    V3(t.Page, t.At + 0x90), V3(t.Page, t.At + 0x9c), t.Page[t.At + 0xa8])).ToArray();
                entrances.Add(new JunctionEntrance(U32(page, e + 0x18), page[e + 0x46], page[e + 0x47] != 0, page[e + 0x48] != 0, turns));
            }
            var phases = Array(r.Sys, j + 0x28, PhaseSize).Select(p => new JunctionPhase(F32(p.Page, p.At),
                [.. Array(p.Page, p.At + 0x08, PhaseLightSize).Select(l => new JunctionLight(System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(l.Page.AsSpan(l.At)), l.Page[l.At + 8]))])).ToArray();
            result.Add(new RoadJunction(r.U32(j), [.. entrances], phases));
        }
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
        List<RoadJunction>? junctions = null;
        var gate = new Lock();
        var candidates = index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Size >= MinimumFileBytes).OrderByDescending(e => e.Size).ToList();
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, (e, state) =>
        {
            lock (gate) if (nodes is not null && links is not null && junctions is not null) { state.Stop(); return; }
            try
            {
                var r = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false);
                var blocks = MapPlacement.Blocks(r);
                if (blocks.Exists(b => b.Hash == JunctionStruct))
                {
                    var full = RageResource.FromPages(e.ReadAll(Path.Combine(gameRoot, e.Archive)), []);
                    if (ReadJunctions(full) is { Count: > 0 } j)
                        lock (gate) if (junctions is null || j.Count > junctions.Count) junctions = j;
                }
                if (blocks.Exists(b => b.Hash == NodeStruct) && ReadNodes(r) is { Count: > 0 } n)
                    lock (gate) if (nodes is null || n.Count > nodes.Count) nodes = n;
                if (blocks.Exists(b => b.Hash == LinkStruct) && ReadLinks(r) is { Count: > 0 } l)
                    lock (gate) if (links is null || l.Count > links.Count) links = l;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return nodes is null || links is null ? null : new RoadNetwork { Nodes = nodes, Links = links, Junctions = junctions ?? [] };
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

    public static Dictionary<uint, (string Key, string Label)> StreetLabels(string xml)
    {
        var result = new Dictionary<uint, (string, string)>();
        foreach (System.Text.RegularExpressions.Match m in StreetItem().Matches(xml))
            result.TryAdd(RageForge.Core.Hashing.Joaat.Hash(m.Groups[1].Value), (m.Groups[1].Value, m.Groups[2].Value.Trim()));
        return result;
    }

    public static Dictionary<uint, (string Key, string Label)> LoadStreetLabels(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var result = new Dictionary<uint, (string, string)>();
        foreach (var e in index)
        {
            if (e.Kind != ResourceKind.Xml || !e.Archive.Equals(Timecycles.CommonArchive, StringComparison.OrdinalIgnoreCase)) continue;
            string text;
            try { text = System.Text.Encoding.UTF8.GetString(e.ReadAll(Path.Combine(gameRoot, e.Archive))); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { continue; }
            if (!text.Contains("CustomEntity", StringComparison.Ordinal)) continue;
            foreach (var (hash, value) in StreetLabels(text)) result.TryAdd(hash, value);
        }
        return result;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"<Item\s+key=""(CustomEntity[^""]*)""\s*>\s*<Name>([^<]*)</Name>", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex StreetItem();
}
