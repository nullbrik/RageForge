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

public readonly record struct ScenarioPoint(ulong Guid, uint Type, uint ModelSet, Vector3 Position, float Heading, ulong Flags0);

public readonly record struct ScenarioCluster(ulong Guid, Vector3 Centre, float Radius);

public readonly record struct CoverPoint(Vector3 Position, float Direction, float Height, byte Usage, byte HeightClass);

public readonly record struct ElevatorStop(int Shaft, uint ShaftName, Vector3 Position, uint Name, int Floor, bool Disabled);

public readonly record struct CarPark(uint Name, Vector3 Position, float Yaw, Vector3 Size, int Spaces);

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
        var result = new List<ScenarioPoint>();
        foreach (int o in Records(r, MapPlacement.Blocks(r), ScenarioPointStruct, 80))
            result.Add(new ScenarioPoint(r.U64(o), r.U32(o + 8), r.U32(o + 0x0c), V3(r, o + 0x30), r.F32(o + 0x3c), r.U64(o + 0x10)));
        return result;
    }

    public static List<ScenarioCluster> ScenarioClusters(RageResource r)
    {
        var result = new List<ScenarioCluster>();
        foreach (int o in Records(r, MapPlacement.Blocks(r), ScenarioClusterStruct, 80))
            result.Add(new ScenarioCluster(r.U64(o), V3(r, o + 0x20), r.F32(o + 0x2c)));
        return result;
    }

    public static List<CoverPoint> CoverPoints(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        var result = new List<CoverPoint>();
        if (!blocks.Exists(b => b.Hash == CoverPointStruct)) return result;
        var schema = PlacementSchema.Struct(r, CoverPointStruct);
        int At(uint member, int fallback) => schema?.OffsetOf(member) ?? fallback;
        int position = At(0x22fd8635, 0x30), direction = At(0xa0567985, 0x40), height = At(0x549f516c, 0x44), usage = At(0x5dfe946b, 0x48), heightClass = At(0xf187b0d3, 0x49);
        foreach (int o in Records(r, blocks, CoverPointStruct, schema?.Size ?? 160))
            result.Add(new CoverPoint(V3(r, o + position), r.F32(o + direction), r.F32(o + height), r.Sys[o + usage], r.Sys[o + heightClass]));
        return result;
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

    public static List<ElevatorStop> Elevators(PsoFile pso)
    {
        var result = new List<ElevatorStop>();
        int shaft = 0;
        foreach (int manager in pso.Objects(ElevatorManagerStruct))
            foreach (int s in PsoArray(pso, manager + 0x40, 128))
            {
                uint name = pso.U32(s);
                foreach (int stop in PsoArray(pso, s + 0x68, 112))
                    result.Add(new ElevatorStop(shaft, name, V3(pso, stop), pso.U32(stop + 0x24), (int)pso.U32(stop + 0x2c), (pso.U32(stop + 0x34) & 2) != 0));
                shaft++;
            }
        return result;
    }

    public static List<CarPark> CarParks(PsoFile pso)
    {
        var result = new List<CarPark>();
        foreach (int manager in pso.Objects(CarParkManagerStruct).Take(1))
            foreach (int c in PsoArray(pso, manager + 0x50, 240))
            {
                int spaces = 0;
                int zones = pso.U16(c + 8);
                if (zones > 0 && pso.Resolve(pso.U64(c)) is { } zoneArray)
                {
                    int block = (int)(pso.U64(c) & 0xfffff) - 1;
                    bool pointers = block >= 0 && block < pso.Blocks.Count && pso.Blocks[block].Hash == PointerArrayBlock;
                    for (int k = 0; k < zones; k++)
                        if ((pointers ? pso.Resolve(pso.U64(zoneArray + 8 * k)) : zoneArray + 136 * k) is { } zone)
                            spaces += pso.Data.Length > zone + 0x5c ? pso.Data[zone + 0x5c] : 0;
                }
                result.Add(new CarPark(pso.U32(c + 0xb0), V3(pso, c + 0x80), pso.F32(c + 0x98), V3(pso, c + 0xa0), spaces));
            }
        return result;
    }
}
