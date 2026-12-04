/* RAGEFORGE - Collision Bounds */

using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.World;

public enum CollisionPrimitiveKind : byte
{
    Sphere = 1,
    Capsule = 2,
    Box = 3,
    Cylinder = 4,
}

public readonly record struct CollisionPrimitive(CollisionPrimitiveKind Kind, Vector3 A, Vector3 B, float Radius, ushort Surface);

public sealed class CollisionBounds
{
    public const byte GeometryType = 5;
    public const byte CompositeType = 6;
    private const float Margin = 0.005f;
    private const int PolygonSize = 16;
    private const int MaxDepth = 8;

    public required List<Vector3> Positions { get; init; }
    public required List<uint> Indices { get; init; }
    public List<ushort> Surfaces { get; init; } = [];
    public List<CollisionPrimitive> Primitives { get; init; } = [];

    public static bool Probe(RageResource r) =>
        r.Sys.Length >= 0xa0 && r.Sys[0x10] is GeometryType or CompositeType && MathF.Abs(r.F32(0x2c) - Margin) < 1e-5f;

    public static CollisionBounds? Parse(RageResource r)
    {
        if (!Probe(r)) return null;
        var result = new CollisionBounds { Positions = [], Indices = [] };
        Read(r, 0, Matrix4x4.Identity, result, 0);
        return result.Indices.Count > 0 || result.Primitives.Count > 0 ? result : null;
    }

    private static void Read(RageResource r, int at, Matrix4x4 transform, CollisionBounds into, int depth)
    {
        if (depth > MaxDepth || at < 0 || at + 0x70 > r.Sys.Length) return;
        switch (r.Sys[at + 0x10])
        {
            case CompositeType:
                int count = r.U16(at + 0x98);
                if (count is 0 or > 65535 || r.SysOff(r.U64(at + 0x70)) is not { } children) return;
                int? transforms = r.SysOff(r.U64(at + 0x78));
                for (int k = 0; k < count && children + 8 * k + 8 <= r.Sys.Length; k++)
                {
                    if (r.SysOff(r.U64(children + 8 * k)) is not { } child) continue;
                    var local = Matrix4x4.Identity;
                    if (transforms is { } t && t + 64 * (k + 1) <= r.Sys.Length)
                    {
                        int o = t + 64 * k;
                        local = new Matrix4x4(
                            r.F32(o), r.F32(o + 4), r.F32(o + 8), 0,
                            r.F32(o + 16), r.F32(o + 20), r.F32(o + 24), 0,
                            r.F32(o + 32), r.F32(o + 36), r.F32(o + 40), 0,
                            r.F32(o + 48), r.F32(o + 52), r.F32(o + 56), 1);
                    }
                    Read(r, child, local * transform, into, depth + 1);
                }
                break;
            case GeometryType:
                Geometry(r, at, transform, into);
                break;
        }
    }

    private static void Geometry(RageResource r, int at, Matrix4x4 transform, CollisionBounds into)
    {
        int vertexCount = (int)r.U32(at + 0xd0);
        int polygonCount = (int)r.U32(at + 0xd4);
        if (vertexCount <= 0 || polygonCount <= 0 || r.SysOff(r.U64(at + 0xb0)) is not { } vertices || r.SysOff(r.U64(at + 0x88)) is not { } polygons) return;
        if (vertices + 6L * vertexCount > r.Sys.Length || polygons + (long)PolygonSize * polygonCount > r.Sys.Length) return;
        var quantum = new Vector3(r.F32(at + 0x90), r.F32(at + 0x94), r.F32(at + 0x98));
        var centre = new Vector3(r.F32(at + 0xa0), r.F32(at + 0xa4), r.F32(at + 0xa8));
        int? materials = r.SysOff(r.U64(at + 0xf0));
        int? materialIndex = r.SysOff(r.U64(at + 0x118));
        int materialCount = at + 0x120 < r.Sys.Length ? r.Sys[at + 0x120] : 0;
        ushort SurfaceOf(int polygon)
        {
            if (materials is not { } m || materialCount == 0) return 0;
            int k = materialIndex is { } mi && mi + polygon < r.Sys.Length ? r.Sys[mi + polygon] : 0;
            if (k >= materialCount) k = 0;
            return m + 8 * k + 2 <= r.Sys.Length ? r.U16(m + 8 * k) : (ushort)0;
        }
        Vector3 Vertex(int index)
        {
            index &= 0x7fff;
            if (index >= vertexCount) return Vector3.Transform(centre, transform);
            int o = vertices + 6 * index;
            return Vector3.Transform(new Vector3((short)r.U16(o), (short)r.U16(o + 2), (short)r.U16(o + 4)) * quantum + centre, transform);
        }
        uint start = (uint)into.Positions.Count;
        for (int i = 0; i < vertexCount; i++)
            into.Positions.Add(Vertex(i));
        for (int p = 0; p < polygonCount; p++)
        {
            int o = polygons + PolygonSize * p;
            ushort surface = SurfaceOf(p);
            switch (r.Sys[o + 3] & 7)
            {
                case 0:
                    int a = r.U16(o + 4) & 0x7fff, b = r.U16(o + 6) & 0x7fff, c = r.U16(o + 8) & 0x7fff;
                    if (a >= vertexCount || b >= vertexCount || c >= vertexCount) continue;
                    into.Indices.Add(start + (uint)a);
                    into.Indices.Add(start + (uint)b);
                    into.Indices.Add(start + (uint)c);
                    into.Surfaces.Add(surface);
                    break;
                case 1:
                    into.Primitives.Add(new CollisionPrimitive(CollisionPrimitiveKind.Sphere, Vertex(r.U16(o)), Vertex(r.U16(o)), r.F32(o + 4), surface));
                    break;
                case 2:
                case 4:
                    into.Primitives.Add(new CollisionPrimitive((r.Sys[o + 3] & 7) == 2 ? CollisionPrimitiveKind.Capsule : CollisionPrimitiveKind.Cylinder,
                        Vertex(r.U16(o)), Vertex(r.U16(o + 8)), r.F32(o + 4), surface));
                    break;
                case 3:
                    var corners = new Vector3[8];
                    for (int k = 0; k < 4; k++) corners[k] = Vertex(r.U16(o + 4 + 2 * k));
                    var mid = (corners[0] + corners[1] + corners[2] + corners[3]) * 0.25f;
                    for (int k = 0; k < 4; k++) corners[4 + k] = 2 * mid - corners[k];
                    uint first = (uint)into.Positions.Count;
                    into.Positions.AddRange(corners);
                    for (int i = 0; i < 4; i++)
                        for (int j = i + 1; j < 4; j++)
                        {
                            int k = Enumerable.Range(0, 4).First(x => x != i && x != j), l = 6 - i - j - k;
                            into.Indices.AddRange([first + (uint)i, first + 4 + (uint)k, first + (uint)j, first + (uint)i, first + (uint)j, first + 4 + (uint)l]);
                            into.Surfaces.Add(surface);
                            into.Surfaces.Add(surface);
                        }
                    into.Primitives.Add(new CollisionPrimitive(CollisionPrimitiveKind.Box, Vector3.Min(Vector3.Min(corners[0], corners[1]), Vector3.Min(corners[2], corners[3])),
                        Vector3.Max(Vector3.Max(corners[0], corners[1]), Vector3.Max(corners[2], corners[3])), 0, surface));
                    break;
            }
        }
    }

    public DecodedMesh ToMesh() => new()
    {
        Positions = [.. Positions.Select(p => new Vec3(p.X, p.Y, p.Z))],
        Indices = [.. Indices],
    };
}
