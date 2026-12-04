/* RAGEFORGE - GTA VI World Adapter */

using System.Numerics;
using RageForge.Gta6.World;
using RageForge.Rage.World;
using GameLodLevel = RageForge.Gta6.World.LodLevel;
using GameLodLinks = RageForge.Gta6.World.LodLinks;
using SharedCollisionPrimitive = RageForge.Rage.World.CollisionPrimitive;
using SharedLightKind = RageForge.Rage.World.LightKind;
using SharedLodLevel = RageForge.Rage.World.LodLevel;

namespace RageForge.Gta6.Adapters;

public static class Gta6WorldAdapter
{
    public static Placement ToPlacement(in MapEntity e)
    {
        var q = e.Rotation;
        return new Placement
        {
            Archetype = e.Archetype,
            Position = e.Position,
            Orientation = q == Quaternion.Identity || q.LengthSquared() < 1e-6f ? Quaternion.Identity : Quaternion.Normalize(Quaternion.Conjugate(q)),
            Scale = new Vector3(e.ScaleXY, e.ScaleXY, e.ScaleZ),
            Level = e.Level == GameLodLevel.Unknown ? SharedLodLevel.Unknown : (SharedLodLevel)(byte)e.Level,
            LodParent = e.LodParentIndex,
            LodDistance = e.LodDistance,
            ChildLodDistance = e.ChildLodDistance,
            Flags = e.Flags,
            Guid = e.Guid,
            Tint = e.Tint,
        };
    }

    public static MapPlacements ToPlacements(MapPlacement map) =>
        new(map.MapName, map.ParentMapName, map.Entities.Select(e => ToPlacement(e)).ToList());

    public static Archetype ToArchetype(ArchetypeDef a) => new()
    {
        Name = a.Name,
        LodDistance = a.LodDistance,
        SphereRadius = a.Radius,
    };

    public static List<LodLink> Links(IReadOnlyList<MapPlacement> files)
    {
        var parents = GameLodLinks.Resolve(files);
        var links = new List<LodLink>();
        for (int f = 0; f < parents.Length; f++)
            for (int i = 0; i < parents[f].Length; i++)
                if (parents[f][i] is { } p)
                    links.Add(new LodLink(new PlacementRef(f, i), new PlacementRef(p.File, p.Entity)));
        return links;
    }

    public static Light ToLight(ArchetypeLight l) => new(
        (SharedLightKind)(byte)l.Kind, l.Position, l.Direction, l.Colour, l.Intensity, l.Range, l.FalloffExponent, l.ConeInner, l.ConeOuter, l.Hours);

    public static CollisionMesh ToCollision(CollisionBounds bounds) => new(
        bounds.Positions,
        bounds.Indices,
        bounds.Surfaces,
        bounds.Primitives.Select(p => new SharedCollisionPrimitive((CollisionShape)(byte)p.Kind, p.A, p.B, p.Radius, p.Surface)).ToList());
}
