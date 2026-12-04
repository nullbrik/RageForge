/* RAGEFORGE - World Records */

using System.Buffers.Binary;
using System.Numerics;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.World;

public readonly record struct BoxOccluder(Vector3 LocalMin, Vector3 LocalMax, Vector3 AxisX, Vector3 AxisY, Vector3 AxisZ)
{
    public Vector3 Transform(Vector3 p) => p.X * AxisX + p.Y * AxisY + p.Z * AxisZ;

    public Vector3[] Corners()
    {
        var result = new Vector3[8];
        for (int i = 0; i < 8; i++)
        {
            int k = i & 3;
            float x = k is 1 or 2 ? LocalMax.X : LocalMin.X, y = k >= 2 ? LocalMax.Y : LocalMin.Y, z = i >= 4 ? LocalMax.Z : LocalMin.Z;
            result[i] = Transform(new Vector3(x, y, z));
        }
        return result;
    }
}

public sealed record OccludeModel(Vector3 Min, Vector3 Max, uint Flags, Vector3[] Vertices, int[] Indices);

public readonly record struct ReflectionProbe(Vector3 Centre, Vector3 HalfExtents, Quaternion Rotation, Vector3 Influence, byte Priority, ulong Guid, bool InteriorLocal);

public readonly record struct ScenarioTimeOverride(byte Start, byte End, uint Type, uint ModelSet);

public sealed record ScenarioPoint(ulong Guid, uint Type, uint ModelSet, Vector3 Position, float Heading, ulong[] Flags)
{
    public int PedRole { get; init; }
    public byte TimeTillPedLeaves { get; init; }
    public ulong Cluster { get; init; }
    public ScenarioTimeOverride[] TimeOverrides { get; init; } = [];

    public IEnumerable<int> FlagBits()
    {
        for (int w = 0; w < Flags.Length; w++)
            for (int b = 0; b < 64; b++)
                if ((Flags[w] >> b & 1) != 0) yield return w * 64 + b;
    }
}

public readonly record struct ScenarioChainEdge(ulong From, ulong To, byte NavMode, byte Action, byte Speed, sbyte Extra);

public sealed record ScenarioChain(ulong Id, byte MaxUsers, byte Flags, ulong[] Nodes, ScenarioChainEdge[] Edges);

public sealed record ScenarioCluster(ulong Guid, Vector3 Centre, float Radius, ulong[] Points);

public readonly record struct CoverReference(uint Region, uint Local, ulong Guid);

public readonly record struct CoverPoint(Vector3 Position, float Direction, float Height, byte Usage, byte HeightClass)
{
    public ulong Flags { get; init; }
    public ulong StanceFlags0 { get; init; }
    public ulong StanceFlags1 { get; init; }
    public ulong StanceFlags2 { get; init; }
    public byte StanceHeight0 { get; init; }
    public byte StanceHeight1 { get; init; }
    public byte StanceHeight2 { get; init; }
    public CoverReference Self { get; init; }
    public CoverReference Previous { get; init; }
    public CoverReference Next { get; init; }
    public ulong Material { get; init; }

    public ulong AllFlags => Flags | StanceFlags0 | StanceFlags1 | StanceFlags2;
}

public sealed record CoverRegion(int Version, uint Name, Vector3 Min, Vector3 Max, int Edges, List<CoverPoint> Points)
{
    public bool Standalone { get; init; }
}

public readonly record struct CoverSwap(uint Region, ulong Name, uint A, uint B);

public readonly record struct ElevatorStop(int Shaft, uint ShaftName, Vector3 Position, uint Name, int Floor, bool Disabled)
{
    public Vector3 Rotation { get; init; }
    public uint Label { get; init; }
    public float WaitTime { get; init; }
    public uint Flags { get; init; }
    public uint Interior { get; init; }
    public ulong[] Entities { get; init; } = [];
}

public sealed record ElevatorCar(uint Name, float Speed, float Acceleration, float Deceleration, uint AudioUp, uint AudioDown, float MaxRange, Vector3 ExtentsA, Vector3 ExtentsB, Vector3 ExtentsC);

public sealed record ElevatorShaft(int Index, uint Name, uint Car, uint Tag, ulong Guid, uint Mode, uint Flags, float[] Timing, uint[] LinkedHashes, ulong[] LinkedGuids, List<ElevatorStop> Stops);

public sealed record ElevatorSystem(List<ElevatorCar> Cars, List<ElevatorShaft> Shafts);

public abstract record ParkingZone(Vector3 Scale, byte Spaces, uint Flags, float SpacingA, float SpacingB, float Fill)
{
    public abstract Vector3[] Footprint();
}

public sealed record ParkingGrid(Vector3 Position, Vector3 Orientation, Vector3 Scale, byte Spaces, uint Flags, float SpacingA, float SpacingB, float Fill)
    : ParkingZone(Scale, Spaces, Flags, SpacingA, SpacingB, Fill)
{
    public override Vector3[] Footprint() => WorldRecords.Rectangle(Position, Scale.X, Scale.Y, Orientation.Z);
}

public sealed record ParkingCurve(Vector3 Centre, Vector3 Scale, float ArcLength, float Radius, float Heading, float Yaw, bool Clockwise, byte Spaces, uint Flags, float SpacingA, float SpacingB, float Fill)
    : ParkingZone(Scale, Spaces, Flags, SpacingA, SpacingB, Fill)
{
    public override Vector3[] Footprint()
    {
        float r = MathF.Max(MathF.Abs(Radius), 1f);
        float sweep = MathF.Abs(ArcLength) > 1e-4f ? MathF.Min(MathF.Abs(ArcLength) / r, MathF.Tau * 0.99f) : 0.5f;
        float sign = Clockwise ? -1f : 1f, half = MathF.Max(Scale.Y, 2.5f) / 2;
        int steps = Math.Clamp((int)MathF.Ceiling(sweep / 0.2f), 4, 24);
        float inner = MathF.Max(r - half, 0.25f), outer = r + half;
        var ring = new List<Vector3>(2 * steps + 2);
        for (int i = 0; i <= steps; i++)
        {
            float a = Heading + sign * ((float)i / steps - 0.5f) * sweep;
            ring.Add(Centre + new Vector3(outer * MathF.Cos(a), outer * MathF.Sin(a), 0));
        }
        for (int i = steps; i >= 0; i--)
        {
            float a = Heading + sign * ((float)i / steps - 0.5f) * sweep;
            ring.Add(Centre + new Vector3(inner * MathF.Cos(a), inner * MathF.Sin(a), 0));
        }
        return [.. ring];
    }
}

public readonly record struct CarParkEntrance(Vector3 Position, uint Type);

public readonly record struct VehicleWeight(uint Model, uint Weight);

public sealed record CarPark(uint Name, Vector3 Position, float Yaw, Vector3 Size, int Spaces)
{
    public int Index { get; init; }
    public Vector3 Orientation { get; init; }
    public uint Density { get; init; }
    public uint FlagsA { get; init; }
    public uint FlagsB { get; init; }
    public float MinY { get; init; }
    public float MaxY { get; init; }
    public List<ParkingZone> Zones { get; init; } = [];
    public List<CarParkEntrance> Entrances { get; init; } = [];
    public List<VehicleWeight> Weights { get; init; } = [];
    public uint[] Tags { get; init; } = [];
}

public sealed record DensityProfile(uint Name, float[] Densities);

public sealed record CarParkSystem(List<CarPark> CarParks, List<DensityProfile> Profiles);

public readonly record struct InteriorProbe(uint Interior, uint Room, ReflectionProbe Local);

public static class WorldRecords
{
    public const uint BoxOccluderStruct = 0x3a282e1d;
    public const uint OccludeModelStruct = 0xa36c4ead;
    public const uint ProbeStruct = 0x7bef699e;
    public const uint ScenarioPointStruct = 0x12b53255;
    public const uint ScenarioClusterStruct = 0xcddaba88;
    public const uint CoverPointStruct = 0x0bcb00e4;
    public const uint ElevatorManagerStruct = 0xa41c7ed3;
    public const uint CarParkManagerStruct = 0x447b8fe0;
    public const uint PointerArrayBlock = 7;
    public const uint ScenarioChainStruct = 0x1fced0e2;
    public const uint ScenarioScheduleExtension = 0x5aebfd29;
    public const uint ScenarioClusterExtension = 0xa01d410f;
    public const uint CoverRegionStruct = 0x2283b2cb;
    public const uint CoverEdgeStruct = 0xbb5a70d8;
    public const uint CoverSwapManifestStruct = 0xb6dbe11b;
    public const uint CoverSwapEntryStruct = 0x0904902e;
    public const uint CoverFlagsEnum = 0x42338022;
    public const uint ScenarioFlagsEnum = 0x29be262a;
    public const uint ParkingGridStruct = 0xc1e82af8;
    public const uint ParkingCurveStruct = 0x627a945e;
    private const uint CoverReferenceStruct = 0xa33600ff;
    private const uint CoverStanceStruct = 0x7f072f43;
    private const uint BoxStruct = 0xf377e8c8;
    private const uint ArchetypeRoomsMember = 0xcd20d7a8;
    private const uint RoomProbesMember = 0x4b496f93;

    private static IEnumerable<int> Records(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, uint hash, int size)
    {
        foreach (var b in blocks)
        {
            if (b.Hash != hash || size <= 0 || r.SysOff(b.Ptr) is not { } at || at + (long)b.Size > r.Sys.Length) continue;
            for (int o = at; o + size <= at + b.Size; o += size)
                yield return o;
        }
    }

    private static Vector3 V3(RageResource r, int o) => new(r.F32(o), r.F32(o + 4), r.F32(o + 8));

    public static List<BoxOccluder> BoxOccluders(RageResource r)
    {
        var result = new List<BoxOccluder>();
        foreach (int o in Records(r, MapPlacement.Blocks(r), BoxOccluderStruct, 80))
            result.Add(new BoxOccluder(V3(r, o), V3(r, o + 0x10), V3(r, o + 0x20), V3(r, o + 0x30), V3(r, o + 0x40)));
        return result;
    }

    public static List<OccludeModel> OccludeModels(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        var result = new List<OccludeModel>();
        foreach (int o in Records(r, blocks, OccludeModelStruct, 64))
        {
            int size = (int)r.U32(o + 0x20), vertexBytes = r.U16(o + 0x30), triangles = r.U16(o + 0x32);
            if (vertexBytes % 12 != 0 || vertexBytes > size || Target(r, blocks, r.U64(o + 0x28)) is not { } buffer || buffer.Page != r.Sys || buffer.At + (long)size > r.Sys.Length) continue;
            int count = vertexBytes / 12;
            var vertices = new Vector3[count];
            for (int i = 0; i < count; i++) vertices[i] = V3(r, buffer.At + 12 * i);
            triangles = Math.Min(triangles, (size - vertexBytes) / 3);
            var indices = new List<int>(triangles * 3);
            for (int t = 0; t < triangles; t++)
            {
                int at = buffer.At + vertexBytes + 3 * t;
                int a = r.Sys[at], b = r.Sys[at + 1], c = r.Sys[at + 2];
                if (a < count && b < count && c < count) indices.AddRange([a, b, c]);
            }
            result.Add(new OccludeModel(V3(r, o), V3(r, o + 0x10), r.U32(o + 0x34), vertices, [.. indices]));
        }
        return result;
    }

    public static List<ReflectionProbe> Probes(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        var result = new List<ReflectionProbe>();
        if (!blocks.Exists(b => b.Hash == ProbeStruct)) return result;
        var schema = PlacementSchema.Struct(r, ProbeStruct);
        int At(uint member, int fallback) => schema?.OffsetOf(member) ?? fallback;
        int min = At(0x98474238, 0x10), max = At(0xea55969b, 0x20), rotation = At(0x77dd4010, 0x30), influence = At(0x0ed751b9, 0x40), priority = At(0xb835b0fa, 0x50), guid = At(0x9a7b6e6d, 0x58);
        bool interior = blocks.Exists(b => b.Hash == MapPlacement.InteriorArchetypeField);
        foreach (int o in Records(r, blocks, ProbeStruct, schema?.Size ?? 96))
        {
            Vector3 a = V3(r, o + min), b = V3(r, o + max), lo = Vector3.Min(a, b), hi = Vector3.Max(a, b);
            var q = new Quaternion(r.F32(o + rotation), r.F32(o + rotation + 4), r.F32(o + rotation + 8), r.F32(o + rotation + 12));
            q = q.LengthSquared() < 1e-12f ? Quaternion.Identity : Quaternion.Normalize(q);
            result.Add(new ReflectionProbe((lo + hi) / 2, (hi - lo) / 2, q, V3(r, o + influence), r.Sys[o + priority], r.U64(o + guid), interior));
        }
        return result;
    }

    public static List<ScenarioPoint> ScenarioPoints(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        var result = new List<ScenarioPoint>();
        foreach (int o in Records(r, blocks, ScenarioPointStruct, 80))
        {
            int role = 0;
            byte leaves = 0;
            ulong cluster = 0;
            var overrides = new List<ScenarioTimeOverride>();
            int extensions = (int)r.U32(o + 0x40);
            if (extensions is > 0 and <= 64 && Pool(r, blocks, r.U64(o + 0x48)) is { } list)
                for (int i = 0; i < extensions; i++)
                {
                    if (Pool(r, blocks, r.U64(list.At + 8 * i)) is not { } ext) continue;
                    if (ext.Hash == ScenarioScheduleExtension && ext.At + 32 <= r.Sys.Length)
                    {
                        leaves = r.Sys[ext.At + 0x18];
                        role = (int)r.U32(ext.At + 0x1c);
                        int n = (int)r.U32(ext.At + 0x08);
                        if (n is > 0 and <= 64 && Pool(r, blocks, r.U64(ext.At + 0x10)) is { } times)
                            for (int t = 0; t < n && times.At + 16 * t + 16 <= r.Sys.Length; t++)
                            {
                                int at = times.At + 16 * t;
                                overrides.Add(new ScenarioTimeOverride(r.Sys[at], r.Sys[at + 1], r.U32(at + 4), r.U32(at + 8)));
                            }
                    }
                    else if (ext.Hash == ScenarioClusterExtension && ext.At + 16 <= r.Sys.Length)
                        cluster = r.U64(ext.At + 8);
                }
            result.Add(new ScenarioPoint(r.U64(o), r.U32(o + 8), r.U32(o + 0x0c), V3(r, o + 0x30), r.F32(o + 0x3c), [r.U64(o + 0x10), r.U64(o + 0x18), r.U64(o + 0x20), r.U64(o + 0x28)])
            {
                PedRole = role, TimeTillPedLeaves = leaves, Cluster = cluster, TimeOverrides = [.. overrides],
            });
        }
        return result;
    }

    public static List<ScenarioChain> ScenarioChains(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        var result = new List<ScenarioChain>();
        foreach (int o in Records(r, blocks, ScenarioChainStruct, 56))
        {
            var edges = new List<ScenarioChainEdge>();
            int n = (int)r.U32(o + 0x20);
            if (n is > 0 and <= 10_000 && Pool(r, blocks, r.U64(o + 0x28)) is { } list)
                for (int i = 0; i < n && list.At + 24 * i + 20 <= r.Sys.Length; i++)
                {
                    int e = list.At + 24 * i;
                    edges.Add(new ScenarioChainEdge(r.U64(e), r.U64(e + 8), r.Sys[e + 16], r.Sys[e + 17], r.Sys[e + 18], (sbyte)r.Sys[e + 19]));
                }
            result.Add(new ScenarioChain(r.U64(o + 8), r.Sys[o], r.Sys[o + 1], Guids(r, blocks, o + 0x10), [.. edges]));
        }
        return result;
    }

    public static List<ScenarioCluster> ScenarioClusters(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        var result = new List<ScenarioCluster>();
        foreach (int o in Records(r, blocks, ScenarioClusterStruct, 80))
            result.Add(new ScenarioCluster(r.U64(o), V3(r, o + 0x20), r.F32(o + 0x2c), Guids(r, blocks, o + 0x08)));
        return result;
    }

    private static ulong[] Guids(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, int field)
    {
        int n = (int)r.U32(field);
        if (n is <= 0 or > 100_000 || Pool(r, blocks, r.U64(field + 8)) is not { } list) return [];
        var result = new List<ulong>(n);
        for (int i = 0; i < n && list.At + 8 * i + 8 <= r.Sys.Length; i++) result.Add(r.U64(list.At + 8 * i));
        return [.. result];
    }

    public static (uint Hash, int At)? Pool(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, ulong v)
    {
        int index = (int)(v & 0xfff) - 1;
        long offset = (long)(v >> 20);
        if (index >= 0 && index < blocks.Count && offset < blocks[index].Size && r.SysOff(blocks[index].Ptr) is { } at)
            return (blocks[index].Hash, at + (int)offset);
        return r.SysOff(v) is { } direct ? (0u, direct) : null;
    }

    public static List<CoverPoint> CoverPoints(RageResource r) => CoverRegions(r) is { } region ? region.Points : [];

    public static CoverRegion? CoverRegions(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        if (!blocks.Exists(b => b.Hash == CoverPointStruct || b.Hash == CoverRegionStruct)) return null;
        var schema = PlacementSchema.Structs(r).GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First());
        int At(uint s, uint member, int fallback) => schema.TryGetValue(s, out var d) ? d.OffsetOf(member) ?? fallback : fallback;
        int? Opt(uint s, uint member) => schema.TryGetValue(s, out var d) ? d.OffsetOf(member) : null;
        int position = At(CoverPointStruct, 0x22fd8635, 0x30), direction = At(CoverPointStruct, 0xa0567985, 0x40), height = At(CoverPointStruct, 0x549f516c, 0x44),
            usage = At(CoverPointStruct, 0x5dfe946b, 0x48), heightClass = At(CoverPointStruct, 0xf187b0d3, 0x49);
        int? flags = Opt(CoverPointStruct, 0x4b621302), self = Opt(CoverPointStruct, 0x1863ce8e), previous = Opt(CoverPointStruct, 0x81bfd8cf), next = Opt(CoverPointStruct, 0x1806fc29),
            material = Opt(CoverPointStruct, 0x9a5427e8), stance0 = Opt(CoverPointStruct, 0x94a7f161), stance1 = Opt(CoverPointStruct, 0xac5e4dde), stance2 = Opt(CoverPointStruct, 0xfb8375c7);
        int refGuid = At(CoverReferenceStruct, 0xc27eb16e, 0), refRegion = At(CoverReferenceStruct, 0xbaa62f85, 8), refLocal = At(CoverReferenceStruct, 0x80b64ecc, 12);
        int stanceHeight = At(CoverStanceStruct, 0xf187b0d3, 0), stanceFlags = At(CoverStanceStruct, 0x4b621302, 1);
        int size = schema.TryGetValue(CoverPointStruct, out var pd) ? pd.Size : 160;
        CoverReference Ref(int at) => new(r.U32(at + refRegion), r.U32(at + refLocal), r.U64(at + refGuid));
        ulong U56(int at)
        {
            ulong v = 0;
            for (int i = 0; i < 7 && at + i < r.Sys.Length; i++) v |= (ulong)r.Sys[at + i] << (8 * i);
            return v;
        }
        CoverPoint Read(int o) => new(V3(r, o + position), r.F32(o + direction), r.F32(o + height), r.Sys[o + usage], r.Sys[o + heightClass])
        {
            Flags = flags is { } f ? U56(o + f) : 0,
            StanceFlags0 = stance0 is { } s0 ? U56(o + s0 + stanceFlags) : 0,
            StanceFlags1 = stance1 is { } s1 ? U56(o + s1 + stanceFlags) : 0,
            StanceFlags2 = stance2 is { } s2 ? U56(o + s2 + stanceFlags) : 0,
            StanceHeight0 = stance0 is { } h0 ? r.Sys[o + h0 + stanceHeight] : (byte)0,
            StanceHeight1 = stance1 is { } h1 ? r.Sys[o + h1 + stanceHeight] : (byte)0,
            StanceHeight2 = stance2 is { } h2 ? r.Sys[o + h2 + stanceHeight] : (byte)0,
            Self = self is { } a ? Ref(o + a) : default,
            Previous = previous is { } b ? Ref(o + b) : default,
            Next = next is { } c ? Ref(o + c) : default,
            Material = material is { } m ? r.U64(o + m) : 0,
        };
        var points = new List<CoverPoint>();
        foreach (int o in Records(r, blocks, CoverPointStruct, size))
            if (o + size <= r.Sys.Length) points.Add(Read(o));
        int edges = schema.TryGetValue(CoverEdgeStruct, out var ed) && ed.Size > 0 ? blocks.Where(b => b.Hash == CoverEdgeStruct).Sum(b => (int)(b.Size / ed.Size)) : 0;
        int regionSize = schema.TryGetValue(CoverRegionStruct, out var rd) ? rd.Size : 304;
        foreach (int o in Records(r, blocks, CoverRegionStruct, regionSize))
        {
            int box = o + At(CoverRegionStruct, 0x635909d7, 0);
            return new CoverRegion((int)r.U32(o + At(CoverRegionStruct, 0x53149a19, 0)), r.U32(o + At(CoverRegionStruct, 0xacec22be, 4)),
                V3(r, box + At(BoxStruct, 0xfe30e6f3, 0)), V3(r, box + At(BoxStruct, 0x606068c4, 16)), edges, points);
        }
        if (points.Count == 0) return null;
        return new CoverRegion(-1, 0, points.Select(p => p.Position).Aggregate(Vector3.Min), points.Select(p => p.Position).Aggregate(Vector3.Max), edges, points) { Standalone = true };
    }

    public static List<CoverSwap> CoverSwaps(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        var result = new List<CoverSwap>();
        if (!blocks.Exists(b => b.Hash == CoverSwapManifestStruct)) return result;
        var schema = PlacementSchema.Struct(r, CoverSwapEntryStruct);
        int At(uint member, int fallback) => schema?.OffsetOf(member) ?? fallback;
        int region = At(RageForge.Gta6.Names.NameDictionary.ExactHash("RegionIndex"), 0), name = At(RageForge.Gta6.Names.NameDictionary.ExactHash("SwapName"), 8), a = At(0x52fb33a7, 16), b = At(0xace65c57, 20);
        foreach (int o in Records(r, blocks, CoverSwapEntryStruct, schema?.Size ?? 24))
            result.Add(new CoverSwap(r.U32(o + region), r.U64(o + name), r.U32(o + a), r.U32(o + b)));
        return result;
    }

    public static List<InteriorProbe> InteriorProbes(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        var result = new List<InteriorProbe>();
        if (!blocks.Exists(b => b.Hash == MapPlacement.InteriorArchetypeField) || !blocks.Exists(b => b.Hash == ProbeStruct)) return result;
        var schema = PlacementSchema.Structs(r).GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First());
        int? Opt(uint s, uint member) => schema.TryGetValue(s, out var d) ? d.OffsetOf(member) : null;
        int Size(uint s) => schema.TryGetValue(s, out var d) ? d.Size : 0;
        int roomSize = Size(MapPlacement.RoomsField), probeSize = Size(ProbeStruct), archetypeSize = Size(MapPlacement.InteriorArchetypeField);
        if (roomSize <= 0 || probeSize <= 0 || archetypeSize <= 0 || Opt(MapPlacement.InteriorArchetypeField, ArchetypeRoomsMember) is not { } rooms || Opt(MapPlacement.RoomsField, RoomProbesMember) is not { } probes) return result;
        int archetypeName = Opt(MapPlacement.InteriorArchetypeField, 0xe6e17f14) ?? 0x74, roomName = Opt(MapPlacement.RoomsField, 0xe6e17f14) ?? 0;
        int min = Opt(ProbeStruct, 0x98474238) ?? 0x10, max = Opt(ProbeStruct, 0xea55969b) ?? 0x20, rotation = Opt(ProbeStruct, 0x77dd4010) ?? 0x30,
            influence = Opt(ProbeStruct, 0x0ed751b9) ?? 0x40, priority = Opt(ProbeStruct, 0xb835b0fa) ?? 0x50, guid = Opt(ProbeStruct, 0x9a7b6e6d) ?? 0x58;
        foreach (int o in Records(r, blocks, MapPlacement.InteriorArchetypeField, archetypeSize))
        {
            uint name = r.U32(o + archetypeName);
            if (Pool(r, blocks, r.U64(o + rooms)) is not { } roomList) continue;
            int roomCount = Math.Min((int)r.U16(o + rooms + 8), 4096);
            for (int k = 0; k < roomCount; k++)
            {
                int room = roomList.At + k * roomSize;
                if (room + roomSize > r.Sys.Length) break;
                if (Pool(r, blocks, r.U64(room + probes)) is not { } list) continue;
                int count = Math.Min((int)r.U16(room + probes + 8), 256);
                for (int j = 0; j < count; j++)
                {
                    int p = list.At + j * probeSize;
                    if (p + probeSize > r.Sys.Length) break;
                    Vector3 a = V3(r, p + min), b = V3(r, p + max), lo = Vector3.Min(a, b), hi = Vector3.Max(a, b);
                    var q = new Quaternion(r.F32(p + rotation), r.F32(p + rotation + 4), r.F32(p + rotation + 8), r.F32(p + rotation + 12));
                    q = q.LengthSquared() < 1e-12f ? Quaternion.Identity : Quaternion.Normalize(q);
                    result.Add(new InteriorProbe(name, r.U32(room + roomName), new ReflectionProbe((lo + hi) / 2, (hi - lo) / 2, q, V3(r, p + influence), r.Sys[p + priority], r.U64(p + guid), true)));
                }
            }
        }
        return result;
    }

    public static List<InteriorInstance> InteriorInstances(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        var result = new List<InteriorInstance>();
        if (!blocks.Exists(b => b.Hash == MapPlacement.InteriorInstanceField)) return result;
        int size = PlacementSchema.Struct(r, MapPlacement.InteriorInstanceField)?.Size ?? 592;
        foreach (int o in Records(r, blocks, MapPlacement.InteriorInstanceField, size))
            if (o + 0x48 <= r.Sys.Length)
                result.Add(new InteriorInstance(r.U32(o + 0x44), V3(r, o + 0x38), new Quaternion(r.F32(o + 0x10), r.F32(o + 0x14), r.F32(o + 0x18), r.F32(o + 0x1c))));
        return result;
    }

    public static ReflectionProbe Place(in ReflectionProbe local, in InteriorInstance at) =>
        local with { Centre = at.Position + Vector3.Transform(local.Centre, at.Rotation), Rotation = Quaternion.Normalize(Quaternion.Concatenate(local.Rotation, at.Rotation)), InteriorLocal = false };

    public static Vector3[] Rectangle(Vector3 centre, float sizeX, float sizeY, float yaw)
    {
        float hx = MathF.Abs(sizeX) / 2, hy = MathF.Abs(sizeY) / 2, c = MathF.Cos(yaw), s = MathF.Sin(yaw);
        return [.. new[] { new Vector2(-hx, -hy), new Vector2(hx, -hy), new Vector2(hx, hy), new Vector2(-hx, hy) }
            .Select(v => new Vector3(centre.X + v.X * c - v.Y * s, centre.Y + v.X * s + v.Y * c, centre.Z))];
    }

    private static (byte[] Page, int At)? Target(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, ulong v)
    {
        int index = (int)(v & 0xffff) - 1;
        long offset = (long)(v >> 20);
        if (index >= 0 && index < blocks.Count && offset < blocks[index].Size)
        {
            if (r.SysOff(blocks[index].Ptr) is { } s) return (r.Sys, s + (int)offset);
            if (r.GfxOff(blocks[index].Ptr) is { } g) return (r.Gfx, g + (int)offset);
        }
        return r.SysOff(v) is { } direct ? (r.Sys, direct) : null;
    }

    public static IEnumerable<int> PsoArray(PsoFile pso, int field, int stride)
    {
        int count = pso.U16(field + 8);
        ulong reference = pso.U64(field);
        if (count == 0 || pso.Resolve(reference) is not { } at) yield break;
        int block = (int)(reference & 0xfffff) - 1;
        if (block >= 0 && block < pso.Blocks.Count && pso.Blocks[block].Hash == PointerArrayBlock)
        {
            for (int k = 0; k < count; k++)
                if (pso.Resolve(pso.U64(at + 8 * k)) is { } element) yield return element;
            yield break;
        }
        if (at + (long)count * stride > pso.Data.Length) yield break;
        for (int k = 0; k < count; k++) yield return at + k * stride;
    }

    private static Vector3 V3(PsoFile p, int o) => new(p.F32(o), p.F32(o + 4), p.F32(o + 8));

    public static ElevatorSystem Elevators(PsoFile pso)
    {
        var cars = new List<ElevatorCar>();
        var shafts = new List<ElevatorShaft>();
        foreach (int manager in pso.Objects(ElevatorManagerStruct))
        {
            foreach (var (_, o) in PsoAccess.Array(pso, manager, 272))
                cars.Add(new ElevatorCar(pso.U32(o), pso.F32(o + 0x30), pso.F32(o + 0x34), pso.F32(o + 0x38), pso.U32(o + 0x48), pso.U32(o + 0x4c), pso.F32(o + 0x68),
                    V3(pso, o + 0x70), V3(pso, o + 0x80), V3(pso, o + 0x90)));
            foreach (var (_, s) in PsoAccess.Array(pso, manager + 0x40, 128))
            {
                int index = shafts.Count;
                uint name = pso.U32(s);
                var stops = new List<ElevatorStop>();
                foreach (var (_, stop) in PsoAccess.Array(pso, s + 0x68, 112))
                {
                    uint flags = pso.U32(stop + 0x34);
                    stops.Add(new ElevatorStop(index, name, V3(pso, stop), pso.U32(stop + 0x24), (int)pso.U32(stop + 0x2c), (flags & 2) != 0)
                    {
                        Rotation = V3(pso, stop + 0x10), Label = pso.U32(stop + 0x28), WaitTime = pso.F32(stop + 0x30), Flags = flags, Interior = pso.U32(stop + 0x38),
                        Entities = [pso.U64(stop + 0x40), pso.U64(stop + 0x48), pso.U64(stop + 0x50)],
                    });
                }
                shafts.Add(new ElevatorShaft(index, name, pso.U32(s + 4), pso.U32(s + 0x18), pso.U64(s + 0x30), pso.U32(s + 0x38), pso.U32(s + 0x64),
                    [.. Enumerable.Range(0, 6).Select(k => pso.F32(s + 0x3c + 4 * k))],
                    [.. PsoAccess.Array(pso, s + 0x08, 4).Select(h => pso.U32(h.At))],
                    [.. PsoAccess.Array(pso, s + 0x20, 8).Select(g => pso.U64(g.At))], stops));
            }
        }
        return new ElevatorSystem(cars, shafts);
    }

    public static CarParkSystem CarParks(PsoFile pso)
    {
        var parks = new List<CarPark>();
        var profiles = new List<DensityProfile>();
        foreach (int manager in pso.Objects(CarParkManagerStruct).Take(1))
        {
            foreach (var (_, o) in PsoAccess.Array(pso, manager + 0x60, 120))
                profiles.Add(new DensityProfile(pso.U32(o), [.. Enumerable.Range(0, 12).Select(k => pso.F32(o + 4 + 4 * k))]));
            foreach (var (_, c) in PsoAccess.Array(pso, manager + 0x50, 240))
            {
                var zones = new List<ParkingZone>();
                foreach (var (hash, z) in PsoAccess.Array(pso, c, 136))
                {
                    uint flags = pso.U32(z + 0x18);
                    float a = pso.F32(z + 0x28), b = pso.F32(z + 0x2c), fill = pso.F32(z + 0x3c);
                    var scale = V3(pso, z + 0x50);
                    byte spaces = PsoAccess.U8(pso, z + 0x5c);
                    zones.Add(hash == ParkingCurveStruct
                        ? new ParkingCurve(V3(pso, z + 0x68), scale, pso.F32(z + 0x74), pso.F32(z + 0x78), pso.F32(z + 0x7c), pso.F32(z + 0x80), PsoAccess.U8(pso, z + 0x84) != 0, spaces, flags, a, b, fill)
                        : new ParkingGrid(V3(pso, z + 0x60), V3(pso, z + 0x6c), scale, spaces, flags, a, b, fill));
                }
                var orientation = V3(pso, c + 0x90);
                parks.Add(new CarPark(pso.U32(c + 0xb0), V3(pso, c + 0x80), orientation.Z, V3(pso, c + 0xa0), zones.Sum(z => z.Spaces))
                {
                    Index = parks.Count, Orientation = orientation, Density = pso.U32(c + 0xb4), FlagsA = pso.U32(c + 0xbc), FlagsB = pso.U32(c + 0xc0),
                    MinY = pso.F32(c + 0xd8), MaxY = pso.F32(c + 0xdc), Zones = zones,
                    Entrances = [.. PsoAccess.Array(pso, c + 0x10, 32).Select(e => new CarParkEntrance(V3(pso, e.At), pso.U32(e.At + 0x10)))],
                    Weights = [.. PsoAccess.Array(pso, c + 0x20, 8).Select(w => new VehicleWeight(pso.U32(w.At), pso.U32(w.At + 4)))],
                    Tags = [.. PsoAccess.Array(pso, c + 0x30, 4, countFirst: true).Select(t => pso.U32(t.At))],
                });
            }
        }
        return new CarParkSystem(parks, profiles);
    }
}
