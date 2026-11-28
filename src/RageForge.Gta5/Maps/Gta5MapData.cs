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

public sealed record Gta5MapData
{
    public const int Version = 2;
    public const uint MapDataType = 3545841574;
    public const uint EntityType = 3461354627;
    public const uint InteriorType = 164374718;
    public const int EntitySize = 128;

    public required uint Name { get; init; }
    public uint Parent { get; init; }
    public uint Flags { get; init; }
    public uint ContentFlags { get; init; }
    public Vector3 StreamingMin { get; init; }
    public Vector3 StreamingMax { get; init; }
    public Vector3 EntitiesMin { get; init; }
    public Vector3 EntitiesMax { get; init; }
    public required IReadOnlyList<Gta5MapEntity> Entities { get; init; }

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
        };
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
