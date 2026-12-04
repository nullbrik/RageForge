/* RAGEFORGE - Navigation Mesh */

using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.World;

public readonly record struct NavPolygon(int[] Vertices, uint Flags, uint Area)
{
    public bool IsRoad => (Flags & NavMesh.RoadFlag) != 0;
}

public sealed class NavMesh
{
    public const uint Version = 0x00010015;
    public const uint RoadFlag = 0x2000;
    private const int VertexSize = 6;
    private const int PolygonSize = 44;

    public required Vector3[] Vertices { get; init; }
    public required NavPolygon[] Polygons { get; init; }
    public required Vector3 Min { get; init; }
    public required Vector3 Max { get; init; }
    public uint AreaId { get; init; }
    public uint ContentFlags { get; init; }

    public int RoadPolygons => Polygons.Count(p => p.IsRoad);

    public Dictionary<uint, int> FlagCounts()
    {
        var result = new Dictionary<uint, int>();
        foreach (var p in Polygons) result[p.Flags] = result.GetValueOrDefault(p.Flags) + 1;
        return result;
    }

    public static bool Probe(RageResource r) => r.Sys.Length >= 0xd0 && r.U32(0x14) == Version;

    public static (Vector3 Min, Vector3 Max)? Bounds(RageResource r)
    {
        if (!Probe(r) || r.SysOff(r.U64(0xa0)) is not { } tree) return null;
        return (new Vector3(r.F32(tree), r.F32(tree + 4), r.F32(tree + 8)), new Vector3(r.F32(tree + 0x10), r.F32(tree + 0x14), r.F32(tree + 0x18)));
    }

    public static NavMesh? Parse(RageResource r)
    {
        if (!Probe(r)) return null;
        var size = new Vector3(r.F32(0x60), r.F32(0x64), r.F32(0x68));
        if (r.SysOff(r.U64(0xa0)) is not { } tree) return null;
        var min = new Vector3(r.F32(tree), r.F32(tree + 4), r.F32(tree + 8));
        var max = new Vector3(r.F32(tree + 0x10), r.F32(tree + 0x14), r.F32(tree + 0x18));
        if (size.Z <= 0) size.Z = max.Z - min.Z;
        var vertexItems = Items(r, 0x70, VertexSize);
        var indexItems = Items(r, 0x80, 2);
        var polygonItems = Items(r, 0x98, PolygonSize);
        if (vertexItems is null || indexItems is null || polygonItems is null) return null;

        var vertices = new Vector3[vertexItems.Count];
        for (int i = 0; i < vertices.Length; i++)
        {
            int o = vertexItems[i];
            vertices[i] = min + new Vector3(r.U16(o), r.U16(o + 2), r.U16(o + 4)) / 65535f * size;
        }
        var polygons = new List<NavPolygon>(polygonItems.Count);
        foreach (int o in polygonItems)
        {
            uint packed = r.U32(o + 4);
            int first = (int)(packed >> 4), count = (int)(packed & 0xf);
            if (count < 3 || first + count > indexItems.Count) continue;
            var corners = new int[count];
            bool valid = true;
            for (int k = 0; k < count; k++)
            {
                corners[k] = r.U16(indexItems[first + k]);
                if (corners[k] >= vertices.Length) valid = false;
            }
            if (valid) polygons.Add(new NavPolygon(corners, r.U32(o + 0x18), r.U32(o)));
        }
        return new NavMesh { Vertices = vertices, Polygons = [.. polygons], Min = min, Max = max, AreaId = r.U32(0xc8), ContentFlags = r.U32(0x10) };
    }

    private static List<int>? Items(RageResource r, int field, int stride)
    {
        if (r.SysOff(r.U64(field)) is not { } list) return null;
        int count = (int)r.U32(list + 8);
        int parts = (int)r.U32(list + 0x20);
        if (count == 0) return [];
        if (parts <= 0 || parts > 65536 || r.SysOff(r.U64(list + 0x10)) is not { } table) return null;
        var result = new List<int>(count);
        for (int p = 0; p < parts && result.Count < count; p++)
        {
            int row = table + 16 * p;
            int n = (int)r.U32(row + 8);
            if (r.SysOff(r.U64(row)) is not { } at || at + (long)n * stride > r.Sys.Length) return null;
            for (int k = 0; k < n && result.Count < count; k++)
                result.Add(at + k * stride);
        }
        return result.Count == count ? result : null;
    }

    public DecodedMesh ToMesh(bool roadsOnly = false)
    {
        var positions = new List<Vec3>();
        var indices = new List<uint>();
        var colours = new List<byte>();
        foreach (var p in Polygons)
        {
            if (roadsOnly && !p.IsRoad) continue;
            uint start = (uint)positions.Count;
            byte[] colour = p.IsRoad ? [90, 90, 96, 255] : [70, 150, 90, 255];
            foreach (int v in p.Vertices)
            {
                var q = Vertices[v];
                positions.Add(new Vec3(q.X, q.Y, q.Z));
                colours.AddRange(colour);
            }
            for (int k = 1; k + 1 < p.Vertices.Length; k++)
            {
                indices.Add(start);
                indices.Add(start + (uint)k);
                indices.Add(start + (uint)k + 1);
            }
        }
        return new DecodedMesh { Positions = positions, Indices = indices, Colors = [.. colours] };
    }
}
