/* RAGEFORGE - Verlet Cloth Resources */

using System.Numerics;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.Physics;

public readonly record struct ClothEdge(ushort A, ushort B, float Rest, float Stiffness, uint Flags)
{
    public bool IsPadding => A == 0 && B == 0 && Stiffness == 0;
}

public readonly record struct ClothSkin(uint[] Bones, byte[] Weights)
{
    public IEnumerable<(uint Bone, float Weight)> Influences()
    {
        for (int k = 0; k < Bones.Length; k++)
            if (Bones[k] != 0 && Weights[k] != 0)
                yield return (Bones[k], Weights[k]);
    }
}

public sealed record ClothChannel(uint Hash, string? Name, byte[] Values);

public sealed record ClothSelection(uint Hash, ushort[] Indices);

public sealed class ClothLod
{
    public required Vector4[] Particles { get; init; }
    public required ClothEdge[] Edges { get; init; }
    public ulong Guid { get; init; }
    public float TotalMass { get; init; }
    public ushort StretchEdges { get; init; }
    public ushort ShearEdges { get; init; }
    public uint BendEdges { get; init; }
    public ushort[][] Quads { get; init; } = [];
    public Quaternion[] Frames { get; init; } = [];
    public float[] VoronoiAreas { get; init; } = [];
    public ClothSkin[] GarmentSkin { get; init; } = [];
    public ClothSkin[] BodySkin { get; init; } = [];
    public ClothChannel[] Channels { get; init; } = [];
    public ClothSelection[] Selections { get; init; } = [];

    public int Count => Particles.Length;

    public IEnumerable<ClothEdge> RealEdges => Edges.Where(e => !e.IsPadding);

    public int RealEdgeCount => Edges.Count(e => !e.IsPadding);

    public int PaddingEdgeCount => Edges.Count(e => e.IsPadding);

    public Vector3 Position(int i) => new(Particles[i].X, Particles[i].Y, Particles[i].Z);

    public int RestMatches() => RealEdges.Count(e =>
    {
        float d = Vector3.Distance(Position(e.A), Position(e.B));
        return MathF.Abs(d - e.Rest) <= 1e-3f + 1e-3f * e.Rest;
    });

    public float SurfaceArea()
    {
        if (Quads.Length == 0) return VoronoiAreas.Sum();
        float area = 0;
        foreach (var q in Quads)
            area += Triangle(q[0], q[1], q[2]) + Triangle(q[0], q[2], q[3]);
        return area;
    }

    private float Triangle(int a, int b, int c) =>
        0.5f * Vector3.Cross(Position(b) - Position(a), Position(c) - Position(a)).Length();

    public float? ArealDensityGsm()
    {
        float area = SurfaceArea();
        float mass = TotalMass > 0 ? TotalMass : Particles.Where(p => p.W > 0).Sum(p => 1 / p.W);
        return area > 1e-7f && mass > 0 ? mass / area * 1000 : null;
    }

    public ClothChannel? Channel(uint hash) => Channels.FirstOrDefault(c => c.Hash == hash);

    public float[] PinWeights()
    {
        if (Channel(VerletCloth.ChannelDefault) is { } ch)
            return [.. ch.Values.Select(v => v / 255f)];
        return [.. Particles.Select(p => p.W > 0 ? 1f : 0f)];
    }

    public uint[] Triangles(uint baseVertex = 0)
    {
        var tris = new List<uint>(Quads.Length * 6);
        foreach (var q in Quads)
        {
            uint a = baseVertex + q[0], b = baseVertex + q[1], c = baseVertex + q[2], d = baseVertex + q[3];
            if (a != b && b != c && a != c) tris.AddRange([a, b, c]);
            if (a != c && c != d && a != d) tris.AddRange([a, c, d]);
        }
        return [.. tris];
    }

    public static uint[] UniqueBones(IEnumerable<ClothSkin> skins) =>
        [.. skins.SelectMany(s => s.Influences()).Select(x => x.Bone).Distinct().Order()];
}

public sealed class VerletCloth
{
    public const byte ClothType = 2;
    public const byte VolumesType = 5;
    public const uint SoftTag = 0x7d8f3db3;
    public const int Lod0Base = 0x020;
    public const int LodStride = 0x2A0;
    public const uint ChannelDefault = 0xe4df46d5;
    public const uint ChannelLegacy = 0xe3da9c8b;
    public const uint AnchorSelection = 0x89ddc1f5;

    public bool Soft { get; init; }
    public required ClothLod[] Lods { get; init; }
    public int[] TransferCounts { get; init; } = [0, 0];
    public (int Offset, string Name)[] Names { get; init; } = [];

    public static bool IsCloth(RageResource r)
    {
        if (r.Sys.Length < 0x48 || r.Sys[0x1A] != ClothType) return false;
        uint tag = r.U32(0x1C);
        return tag == 0 || tag == SoftTag;
    }

    public static bool IsVolumes(RageResource r) =>
        r.Sys.Length >= 0x48 && r.Sys[0x1A] == VolumesType && r.U32(0x1C) == SoftTag;

    public static VerletCloth? Parse(RageResource r, Func<uint, string?>? names = null)
    {
        if (!IsCloth(r)) return null;
        if (ReadLod(r, Lod0Base, names) is not { } lod0) return null;
        var lods = new List<ClothLod> { lod0 };
        if (ReadLod(r, Lod0Base + LodStride, names) is { } lod1) lods.Add(lod1);

        var transfer = new int[2];
        if (r.Sys.Length >= 0x588)
        {
            (int Count, int Pointer)[] slots = [(0x568, 0x570), (0x578, 0x580)];
            for (int s = 0; s < 2; s++)
            {
                int n = (int)r.U32(slots[s].Count);
                if (n is > 0 and <= 65536 && r.SysOff(r.U64(slots[s].Pointer)) is { } p && p + 32L * n <= r.Sys.Length)
                    transfer[s] = n;
            }
        }

        var found = new List<(int, string)>();
        if (names is not null)
            for (int o = 0; o + 4 <= r.Sys.Length; o += 4)
            {
                uint h = r.U32(o);
                if (h < 0x1000 || h == SoftTag) continue;
                if (names(h) is { Length: > 3 } n) found.Add((o, n));
            }

        return new VerletCloth { Soft = r.U32(0x1C) == SoftTag, Lods = [.. lods], TransferCounts = transfer, Names = [.. found] };
    }

    private static ClothLod? ReadLod(RageResource r, int lodBase, Func<uint, string?>? names)
    {
        int at = lodBase + 0x008;
        if (r.Sys.Length < at + 0x1C) return null;
        int n = r.U16(at + 8), m = r.U16(at + 0x18);
        if (n == 0) return null;
        if (r.SysOff(r.U64(at)) is not { } po) return null;
        int eo = 0;
        if (m > 0)
        {
            if (r.SysOff(r.U64(at + 0x10)) is not { } e) return null;
            eo = e;
        }
        if (po + 16L * n > r.Sys.Length || eo + 16L * m > r.Sys.Length) return null;

        var particles = new Vector4[n];
        for (int i = 0; i < n; i++)
        {
            int o = po + 16 * i;
            particles[i] = new Vector4(r.F32(o), r.F32(o + 4), r.F32(o + 8), r.F32(o + 12));
            if (!Finite(particles[i].X) || !Finite(particles[i].Y) || !Finite(particles[i].Z)) return null;
        }
        var edges = new ClothEdge[m];
        for (int i = 0; i < m; i++)
        {
            int o = eo + 16 * i;
            edges[i] = new ClothEdge(r.U16(o), r.U16(o + 2), r.F32(o + 4), r.F32(o + 8), r.U32(o + 12));
            if (edges[i].A >= n || edges[i].B >= n) return null;
        }

        if (lodBase + LodStride > r.Sys.Length)
            return new ClothLod { Particles = particles, Edges = edges };

        float mass = r.F32(lodBase + 0x120);
        var (frames, areas) = RestState(r, lodBase, n);
        return new ClothLod
        {
            Particles = particles,
            Edges = edges,
            Guid = r.U64(lodBase + 0x0F0),
            TotalMass = float.IsFinite(mass) && mass >= 0 ? mass : 0,
            StretchEdges = r.U16(lodBase + 0x298),
            ShearEdges = r.U16(lodBase + 0x29A),
            BendEdges = r.U32(lodBase + 0x29C),
            Quads = Quads(r, lodBase, n),
            Frames = frames,
            VoronoiAreas = areas,
            GarmentSkin = Skins(r, lodBase + 0x190, n),
            BodySkin = Skins(r, lodBase + 0x200, n),
            Channels = Channels(r, lodBase, n, names),
            Selections = Selections(r, lodBase, n),
        };
    }

    private static bool Finite(float v) => float.IsFinite(v) && MathF.Abs(v) < 1e4f;

    private static ushort[][] Quads(RageResource r, int lodBase, int n)
    {
        int count = (int)r.U32(lodBase + 0x240);
        if (count < 4 || count % 4 != 0 || count > 65536) return [];
        if (r.SysOff(r.U64(lodBase + 0x248)) is not { } qo || qo + 2L * count > r.Sys.Length) return [];
        var quads = new ushort[count / 4][];
        for (int q = 0; q < quads.Length; q++)
        {
            quads[q] = [r.U16(qo + 8 * q), r.U16(qo + 8 * q + 2), r.U16(qo + 8 * q + 4), r.U16(qo + 8 * q + 6)];
            if (quads[q].Any(v => v >= n)) return [];
        }
        return quads;
    }

    private static (Quaternion[], float[]) RestState(RageResource r, int lodBase, int n)
    {
        int lanes = (n + 7) & ~7;
        if (r.SysOff(r.U64(lodBase + 0x268)) is not { } so || so + 36L * lanes > r.Sys.Length) return ([], []);
        float At(int array, int i) => r.F32(so + 4 * (array * lanes + i));
        var frames = new Quaternion[n];
        var areas = new float[n];
        for (int i = 0; i < n; i++)
        {
            var q = new Quaternion(At(3, i), At(4, i), At(5, i), At(6, i));
            float area = At(8, i);
            float len = q.LengthSquared();
            if (!float.IsFinite(area) || area < 0 || !float.IsFinite(len) || MathF.Abs(len - 1) > 0.05f) return ([], []);
            frames[i] = q;
            areas[i] = area;
        }
        return (frames, areas);
    }

    private static ClothSkin[] Skins(RageResource r, int pointerAt, int n)
    {
        if (r.SysOff(r.U64(pointerAt)) is not { } o || o + 40L * n > r.Sys.Length) return [];
        var skins = new ClothSkin[n];
        for (int i = 0; i < n; i++)
        {
            int s = o + 40 * i;
            var bones = new uint[8];
            for (int k = 0; k < 8; k++) bones[k] = r.U32(s + 4 * k);
            skins[i] = new ClothSkin(bones, r.Sys.AsSpan(s + 32, 8).ToArray());
        }
        return skins;
    }

    private static ClothChannel[] Channels(RageResource r, int lodBase, int n, Func<uint, string?>? names)
    {
        int count = Math.Min((int)r.U32(lodBase + 0x230), 64);
        if (count == 0 || r.SysOff(r.U64(lodBase + 0x238)) is not { } co || co + 24L * count > r.Sys.Length) return [];
        var list = new List<ClothChannel>();
        for (int i = 0; i < count; i++)
        {
            int e = co + 24 * i;
            uint hash = r.U32(e);
            if ((int)r.U32(e + 8) != n || r.SysOff(r.U64(e + 16)) is not { } vo || vo + (long)n > r.Sys.Length) continue;
            string? name = hash switch
            {
                ChannelDefault => "default",
                ChannelLegacy => "Legacy",
                _ => names?.Invoke(hash),
            };
            list.Add(new ClothChannel(hash, name, r.Sys.AsSpan(vo, n).ToArray()));
        }
        return [.. list];
    }

    private static ClothSelection[] Selections(RageResource r, int lodBase, int n)
    {
        int count = Math.Min((int)r.U32(lodBase + 0x270), 64);
        if (count == 0 || r.SysOff(r.U64(lodBase + 0x278)) is not { } table) return [];
        var list = new List<ClothSelection>();
        for (int k = 0; k < count; k++)
        {
            int e = table + 16 + 24 * k;
            if (e + 24 > r.Sys.Length) break;
            int cnt = (int)r.U32(e + 8);
            if (cnt <= 0 || cnt > n || r.SysOff(r.U64(e + 16)) is not { } lo || lo + 2L * cnt > r.Sys.Length) continue;
            var idx = new ushort[cnt];
            for (int j = 0; j < cnt; j++) idx[j] = r.U16(lo + 2 * j);
            if (idx.All(v => v < n)) list.Add(new ClothSelection(r.U32(e), idx));
        }
        return [.. list];
    }

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var lod in Lods)
            for (int i = 0; i < lod.Count; i++)
            {
                min = Vector3.Min(min, lod.Position(i));
                max = Vector3.Max(max, lod.Position(i));
            }
        return (min, max);
    }
}

public readonly record struct VolumeBox(Vector3 Centre, Quaternion Rotation, Vector3 HalfExtents)
{
    public Vector3[] Corners()
    {
        var c = new Vector3[8];
        for (int i = 0; i < 8; i++)
        {
            var local = new Vector3((i & 1) != 0 ? HalfExtents.X : -HalfExtents.X, (i & 2) != 0 ? HalfExtents.Y : -HalfExtents.Y, (i & 4) != 0 ? HalfExtents.Z : -HalfExtents.Z);
            c[i] = Centre + Vector3.Transform(local, Rotation);
        }
        return c;
    }
}

public sealed record ClothVolumes(VolumeBox[] Boxes, (uint Key, ushort[] Boxes)[] Groups)
{
    public const int BoxSize = 0x90;

    public static ClothVolumes? Parse(RageResource r)
    {
        if (!VerletCloth.IsVolumes(r)) return null;
        int n = (int)r.U32(0x28);
        if (n is 0 or > 4096 || r.SysOff(r.U64(0x30)) is not { } arr || arr + (long)BoxSize * n > r.Sys.Length) return null;
        var boxes = new VolumeBox[n];
        for (int i = 0; i < n; i++)
        {
            int e = arr + BoxSize * i;
            var centre = new Vector3(r.F32(e), r.F32(e + 4), r.F32(e + 8));
            var rot = new Quaternion(r.F32(e + 0x10), r.F32(e + 0x14), r.F32(e + 0x18), r.F32(e + 0x1C));
            var half = new Vector3(r.F32(e + 0x50), r.F32(e + 0x54), r.F32(e + 0x58));
            if (MathF.Abs(rot.LengthSquared() - 1) > 1e-2f) return null;
            if (!new[] { centre.X, centre.Y, centre.Z, half.X, half.Y, half.Z }.All(v => float.IsFinite(v) && MathF.Abs(v) < 1e4f)) return null;
            boxes[i] = new VolumeBox(centre, rot, half);
        }
        var groups = new List<(uint, ushort[])>();
        if (r.SysOff(r.U64(0x40)) is { } map)
            for (int k = 0; k < Math.Min((int)r.U32(0x3C), 1024); k++)
            {
                int e = map + 16 + 24 * k;
                if (e + 24 > r.Sys.Length) break;
                int cnt = (int)r.U32(e + 8);
                ushort[] idx = [];
                if (cnt >= 0 && cnt <= n && r.SysOff(r.U64(e + 16)) is { } l && l + 2L * cnt <= r.Sys.Length)
                {
                    idx = new ushort[cnt];
                    for (int j = 0; j < cnt; j++) idx[j] = r.U16(l + 2 * j);
                }
                groups.Add((r.U32(e), idx));
            }
        return new ClothVolumes(boxes, [.. groups]);
    }
}
