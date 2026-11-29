/* RAGEFORGE - GTA V Map Data */

using System.Buffers.Binary;
using System.Numerics;
using RageForge.Gta5.Resources;

namespace RageForge.Gta5.Maps;

public enum Gta5LodLevel
{
    Hd = 0,
    Lod = 1,
    Slod1 = 2,
    Slod2 = 3,
    Slod3 = 4,
    OrphanHd = 5,
    Slod4 = 6,
}

public sealed record Gta5MapEntity
{
    public required uint Archetype { get; init; }
    public uint Flags { get; init; }
    public uint Guid { get; init; }
    public required Vector3 Position { get; init; }
    public required Quaternion Rotation { get; init; }
    public float ScaleXY { get; init; } = 1;
    public float ScaleZ { get; init; } = 1;
    public int ParentIndex { get; init; } = -1;
    public float LodDistance { get; init; }
    public float ChildLodDistance { get; init; }
    public Gta5LodLevel LodLevel { get; init; }
    public int ChildCount { get; init; }
    public uint Tint { get; init; }
    public bool IsInterior { get; init; }
    public IReadOnlyList<uint> EntitySets { get; init; } = [];

    public bool IsReflectionProxy => Flags is 135790592 or 135790593 or 672661504 or 536870912 or 35127296 or 39321602;

    public bool IsLodInParentMap => (Flags & 8) != 0;

    public Quaternion Orientation => IsInterior ? Normalized(Rotation) : Inverted(Rotation);

    public Matrix4x4 Transform =>
        Matrix4x4.CreateScale(ScaleXY, ScaleXY, ScaleZ)
        * Matrix4x4.CreateFromQuaternion(Orientation)
        * Matrix4x4.CreateTranslation(Position);

    public Gta5MapEntity PlacedIn(Gta5MapEntity interior)
    {
        var parent = interior.Orientation;
        return this with
        {
            Position = interior.Position + Vector3.Transform(Position, parent),
            Rotation = Quaternion.Conjugate(Quaternion.Normalize(parent * Orientation)),
            IsInterior = false,
        };
    }

    private static Quaternion Normalized(Quaternion q) =>
        q.LengthSquared() < 1e-8f ? Quaternion.Identity : Quaternion.Normalize(q);

    private static Quaternion Inverted(Quaternion q) => Quaternion.Conjugate(Normalized(q));
}

public readonly record struct Gta5GrassInstance(ushort X, ushort Y, ushort Z, byte NormalX, byte NormalY, byte Scale, byte Ao, byte R = 255, byte G = 255, byte B = 255);

public readonly record struct Gta5DistantLight(Vector3 Position, uint Rgbi);

public readonly record struct Gta5LodLightInfo(Vector3 Direction, float Falloff, float FalloffExponent, uint TimeAndStateFlags, uint Hash,
    byte ConeInnerAngle, byte ConeOuterAngleOrCapExt, byte CoronaIntensity)
{
    public int Type => (int)((TimeAndStateFlags >> 26) & 7);

    public bool IsOnAt(int hour) => (TimeAndStateFlags & 0xFFFFFF) == 0 || (TimeAndStateFlags & (1u << (hour % 24))) != 0;
}

public sealed record Gta5GrassBatch(uint Archetype, Vector3 Min, Vector3 Max, Vector3 ScaleRange, float LodDistance, float OrientToTerrain, Gta5GrassInstance[] Instances)
{
    public Vector3 Center => (Min + Max) * 0.5f;

    public Matrix4x4 Transform(int index)
    {
        var i = Instances[index];
        var position = Min + (Max - Min) * new Vector3(i.X, i.Y, i.Z) / 65535f;
        uint seed = (uint)index * 2654435761u ^ i.X ^ ((uint)i.Y << 16);
        float random = ((seed * 747796405u + 2891336453u) >> 8) / (float)(1 << 24);
        float scale = MathF.Max(ScaleRange.X + (ScaleRange.Y - ScaleRange.X) * i.Scale / 255f + ScaleRange.Y * ScaleRange.Z * (2f * random - 1f), 0.01f);
        float nx = i.NormalX / 127.5f - 1f, ny = i.NormalY / 127.5f - 1f;
        var normal = new Vector3(nx, ny, MathF.Sqrt(MathF.Max(0f, 1f - nx * nx - ny * ny)));
        var tilt = Quaternion.Identity;
        var axis = Vector3.Cross(Vector3.UnitZ, normal);
        if (axis.LengthSquared() > 1e-8f)
            tilt = Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(Math.Clamp(normal.Z, -1f, 1f)) * Math.Clamp(OrientToTerrain, 0f, 1f));
        float yaw = (seed >> 8) / (float)(1 << 24) * MathF.Tau;
        var m = Matrix4x4.CreateScale(scale)
            * Matrix4x4.CreateFromQuaternion(Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, yaw), tilt))
            * Matrix4x4.CreateTranslation(position);
        m.M14 = 1f - i.R / 255f;
        m.M24 = 1f - i.G / 255f;
        m.M34 = 1f - i.B / 255f;
        return m;
    }
}

public sealed record Gta5MapData
{
    public const int Version = 2;
    public const uint MapDataType = 3545841574;
    public const uint EntityType = 3461354627;
    public const uint InteriorType = 164374718;
    public const int EntitySize = 128;
    public const int GrassBatchSize = 96;
    public const int GrassInstanceSize = 16;
    public const int RootSize = 0x200;

    public required uint Name { get; init; }
    public uint Parent { get; init; }
    public uint Flags { get; init; }
    public uint ContentFlags { get; init; }
    public Vector3 StreamingMin { get; init; }
    public Vector3 StreamingMax { get; init; }
    public Vector3 EntitiesMin { get; init; }
    public Vector3 EntitiesMax { get; init; }
    public required IReadOnlyList<Gta5MapEntity> Entities { get; init; }
    public IReadOnlyList<Gta5GrassBatch> Grass { get; init; } = [];
    public IReadOnlyList<Gta5DistantLight> DistantLights { get; init; } = [];
    public IReadOnlyList<Gta5LodLightInfo> LodLights { get; init; } = [];

    public static Gta5MapData Read(Rsc7Resource r)
    {
        if (r.Version != Version)
            throw new NotSupportedException($"map data version {r.Version} not supported (expected {Version}).");
        return Read(Gta5Meta.Read(r));
    }

    public static Gta5MapData Read(Gta5Meta meta)
    {
        if (meta.Find(MapDataType) is not { } root)
            throw new InvalidDataException("no CMapData block.");
        var s = meta.Span(root, 0xB0);
        var entities = new List<Gta5MapEntity>();
        foreach (var at in meta.Pointers(s[0x60..]))
        {
            uint type = meta.BlockName(at);
            if (type == EntityType)
                entities.Add(ReadEntity(meta.Span(at, EntitySize)));
            else if (type == InteriorType)
            {
                var d = meta.Span(at, 0xA0);
                entities.Add(ReadEntity(d) with { IsInterior = true, EntitySets = meta.Hashes(d[0x88..]) });
            }
        }
        return new Gta5MapData
        {
            Name = U32(s, 0x08),
            Parent = U32(s, 0x0C),
            Flags = U32(s, 0x10),
            ContentFlags = U32(s, 0x14),
            StreamingMin = Vec3(s, 0x20),
            StreamingMax = Vec3(s, 0x30),
            EntitiesMin = Vec3(s, 0x40),
            EntitiesMax = Vec3(s, 0x50),
            Entities = entities,
            Grass = meta.Blocks[root.Block].Data.Length - root.Offset >= RootSize ? ReadGrass(meta, meta.Span(root, RootSize)) : [],
            DistantLights = meta.Blocks[root.Block].Data.Length - root.Offset >= RootSize ? ReadDistantLights(meta, meta.Span(root, RootSize)) : [],
            LodLights = meta.Blocks[root.Block].Data.Length - root.Offset >= RootSize ? ReadLodLights(meta, meta.Span(root, RootSize)) : [],
        };
    }

    private static List<Gta5GrassBatch> ReadGrass(Gta5Meta meta, ReadOnlySpan<byte> root)
    {
        var batches = new List<Gta5GrassBatch>();
        foreach (var at in meta.Items(root[0xD0..], GrassBatchSize))
        {
            var b = meta.Span(at, GrassBatchSize);
            var refs = meta.Items(b[0x48..], GrassInstanceSize);
            var instances = new Gta5GrassInstance[refs.Count];
            for (int i = 0; i < refs.Count; i++)
            {
                var d = meta.Span(refs[i], GrassInstanceSize);
                instances[i] = new Gta5GrassInstance(
                    BinaryPrimitives.ReadUInt16LittleEndian(d), BinaryPrimitives.ReadUInt16LittleEndian(d[2..]), BinaryPrimitives.ReadUInt16LittleEndian(d[4..]),
                    d[6], d[7], d[11], d[12], d[8], d[9], d[10]);
            }
            batches.Add(new Gta5GrassBatch(U32(b, 0x30), Vec3(b, 0x00), Vec3(b, 0x10), Vec3(b, 0x20), U32(b, 0x34), F32(b, 0x40), instances));
        }
        return batches;
    }

    private static List<Gta5LodLightInfo> ReadLodLights(Gta5Meta meta, ReadOnlySpan<byte> root)
    {
        var directions = meta.Items(root[0x108..], 12);
        var falloff = meta.Items(root[0x118..], 4);
        var exponent = meta.Items(root[0x128..], 4);
        var flags = meta.Items(root[0x138..], 4);
        var hashes = meta.Items(root[0x148..], 4);
        var inner = meta.Items(root[0x158..], 1);
        var outer = meta.Items(root[0x168..], 1);
        var corona = meta.Items(root[0x178..], 1);
        int n = new[] { directions.Count, falloff.Count, exponent.Count, flags.Count, hashes.Count, inner.Count, outer.Count, corona.Count }.Min();
        var lights = new List<Gta5LodLightInfo>(n);
        for (int i = 0; i < n; i++)
            lights.Add(new Gta5LodLightInfo(Vec3(meta.Span(directions[i], 12), 0), F32(meta.Span(falloff[i], 4), 0), F32(meta.Span(exponent[i], 4), 0),
                U32(meta.Span(flags[i], 4), 0), U32(meta.Span(hashes[i], 4), 0), meta.Span(inner[i], 1)[0], meta.Span(outer[i], 1)[0], meta.Span(corona[i], 1)[0]));
        return lights;
    }

    private static List<Gta5DistantLight> ReadDistantLights(Gta5Meta meta, ReadOnlySpan<byte> root)
    {
        var positions = meta.Items(root[0x190..], 12);
        var colours = meta.Items(root[0x1A0..], 4);
        var lights = new List<Gta5DistantLight>(Math.Min(positions.Count, colours.Count));
        for (int i = 0; i < positions.Count && i < colours.Count; i++)
            lights.Add(new Gta5DistantLight(Vec3(meta.Span(positions[i], 12), 0), U32(meta.Span(colours[i], 4), 0)));
        return lights;
    }

    public static Gta5MapEntity ReadEntity(ReadOnlySpan<byte> e) => new()
    {
        Archetype = U32(e, 0x08),
        Flags = U32(e, 0x0C),
        Guid = U32(e, 0x10),
        Position = Vec3(e, 0x20),
        Rotation = new Quaternion(F32(e, 0x30), F32(e, 0x34), F32(e, 0x38), F32(e, 0x3C)),
        ScaleXY = F32(e, 0x40),
        ScaleZ = F32(e, 0x44),
        ParentIndex = (int)U32(e, 0x48),
        LodDistance = F32(e, 0x4C),
        ChildLodDistance = F32(e, 0x50),
        LodLevel = (Gta5LodLevel)U32(e, 0x54),
        ChildCount = (int)U32(e, 0x58),
        Tint = U32(e, 0x78),
    };

    internal static uint U32(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadUInt32LittleEndian(s[at..]);

    internal static float F32(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadSingleLittleEndian(s[at..]);

    internal static Vector3 Vec3(ReadOnlySpan<byte> s, int at) => new(F32(s, at), F32(s, at + 4), F32(s, at + 8));
}
