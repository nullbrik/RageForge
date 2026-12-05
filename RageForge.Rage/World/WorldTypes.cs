/* RAGEFORGE - World Types */

using System.Numerics;

namespace RageForge.Rage.World;

public enum LodLevel : byte
{
    Hd = 0,
    Lod = 1,
    Slod1 = 2,
    Slod2 = 3,
    Slod3 = 4,
    OrphanHd = 5,
    Slod4 = 6,
    Unknown = 255,
}

public sealed record Placement
{
    public required uint Archetype { get; init; }
    public required Vector3 Position { get; init; }
    public Quaternion Orientation { get; init; } = Quaternion.Identity;
    public Vector3 Scale { get; init; } = Vector3.One;
    public LodLevel Level { get; init; } = LodLevel.Unknown;
    public int LodParent { get; init; } = -1;
    public float LodDistance { get; init; }
    public float ChildLodDistance { get; init; }
    public uint Flags { get; init; }
    public ulong Guid { get; init; }
    public uint Tint { get; init; }
    public int ChildCount { get; init; }

    public Matrix4x4 Transform =>
        Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Orientation) * Matrix4x4.CreateTranslation(Position);
}

public sealed record MapPlacements(uint Name, uint ParentName, IReadOnlyList<Placement> Placements)
{
    public uint Flags { get; init; }
    public uint ContentFlags { get; init; }
    public Vector3 StreamingMin { get; init; }
    public Vector3 StreamingMax { get; init; }
    public Vector3 EntitiesMin { get; init; }
    public Vector3 EntitiesMax { get; init; }
    public int SkippedEntities { get; init; }
    public IReadOnlyList<InteriorPlacement> Interiors { get; init; } = [];
}

public readonly record struct InteriorPlacement(int Index, IReadOnlyList<uint> DefaultEntitySets);

public enum ArchetypeAsset : byte
{
    Unknown,
    Drawable,
    Fragment,
    DrawableDictionary,
    Assetless,
}

public sealed record Archetype
{
    public required uint Name { get; init; }
    public float LodDistance { get; init; }
    public Vector3 BoundsMin { get; init; }
    public Vector3 BoundsMax { get; init; }
    public Vector3 SphereCentre { get; init; }
    public float SphereRadius { get; init; }
    public uint TextureDictionary { get; init; }
    public uint DrawableDictionary { get; init; }
    public ArchetypeAsset Asset { get; init; }
    public uint AssetName { get; init; }
    public uint Flags { get; init; }
    public uint? ActiveHours { get; init; }

    public bool IsActiveAt(int hour) => ActiveHours is not { } hours || hour < 0 || hour > 23 || ((hours >> hour) & 1) != 0;
}

public readonly record struct PlacementRef(int File, int Index);

public readonly record struct LodLink(PlacementRef Child, PlacementRef Parent);

public static class LodLinks
{
    public static List<LodLink> Within(int file, IReadOnlyList<Placement> placements)
    {
        var links = new List<LodLink>();
        for (int i = 0; i < placements.Count; i++)
        {
            int parent = placements[i].LodParent;
            if (parent >= 0 && parent < placements.Count && parent != i)
                links.Add(new LodLink(new PlacementRef(file, i), new PlacementRef(file, parent)));
        }
        return links;
    }
}

public enum LightKind : byte
{
    Point = 1,
    Spot = 2,
    Capsule = 4,
}

public readonly record struct Light(
    LightKind Kind,
    Vector3 Position,
    Vector3 Direction,
    uint Colour,
    float Intensity,
    float Range,
    float FalloffExponent,
    float ConeInner,
    float ConeOuter,
    uint Hours)
{
    public bool IsOnAt(int hour) => Hours == 0 || (Hours & (1u << (((hour % 24) + 24) % 24))) != 0;
}

public enum CollisionShape : byte
{
    Sphere = 1,
    Capsule = 2,
    Box = 3,
    Cylinder = 4,
}

public readonly record struct CollisionPrimitive(CollisionShape Shape, Vector3 A, Vector3 B, float Radius, ushort Material);

public sealed record CollisionMesh(IReadOnlyList<Vector3> Positions, IReadOnlyList<uint> Indices, IReadOnlyList<ushort> Materials, IReadOnlyList<CollisionPrimitive> Primitives);
