/* RAGEFORGE - RDR2 Interiors */

using System.Numerics;
using RageForge.Rage.World;

namespace RageForge.Rdr2.Maps;

public sealed record Rdr2EntitySet(uint Name, IReadOnlyList<Placement> Entities);

public sealed record Rdr2Interior(uint Name, IReadOnlyList<Placement> Entities, IReadOnlyList<Rdr2EntitySet> EntitySets)
{
    public int EntityCount => Entities.Count + EntitySets.Sum(s => s.Entities.Count);

    public IEnumerable<Placement> DefaultEntities(IReadOnlyList<uint> defaultSets) =>
        Entities.Concat(EntitySets.Where(s => defaultSets.Contains(s.Name)).SelectMany(s => s.Entities));
}

public readonly record struct Rdr2PlacedEntity(Placement Placement, int Source, float MaxDistance);

public static class Rdr2Interiors
{
    public const uint ArchetypeType = 0x10506455;
    public const uint Entities = 0xCCAB9307;
    public const uint EntitySets = 0x45BCB930;
    public const uint EntitySetName = 0xE6E17F14;

    public static Rdr2Interior Read(Rsc8MetaObject archetype) => new(
        archetype.U32(Rdr2MapTypes.Name),
        ReadEntities(archetype),
        [.. archetype.Objects(EntitySets).Select(s => new Rdr2EntitySet(s.U32(EntitySetName), ReadEntities(s)))]);

    private static List<Placement> ReadEntities(Rsc8MetaObject owner) =>
        [.. owner.Objects(Entities).Where(e => e.Type.Name == Rdr2MapData.EntityType).Select(Rdr2MapData.ReadEntity)];

    public static Placement PlaceIn(Placement child, Placement interior) => child with
    {
        Position = interior.Position + Vector3.Transform(child.Position, interior.Orientation),
        Orientation = Quaternion.Normalize(interior.Orientation * child.Orientation),
        LodParent = -1,
    };
}
