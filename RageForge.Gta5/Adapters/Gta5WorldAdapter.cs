/* RAGEFORGE - GTA V World Adapter */

using System.Numerics;
using RageForge.Gta5.Maps;
using RageForge.Rage.Meta;
using RageForge.Rage.World;

namespace RageForge.Gta5.Adapters;

public static class Gta5WorldAdapter
{
    public static Placement ToPlacement(Gta5MapEntity e) => new()
    {
        Archetype = e.Archetype,
        Position = e.Position,
        Orientation = e.Orientation,
        Scale = new Vector3(e.ScaleXY, e.ScaleXY, e.ScaleZ),
        Level = (LodLevel)(byte)e.LodLevel,
        LodParent = e.ParentIndex,
        LodDistance = e.LodDistance,
        ChildLodDistance = e.ChildLodDistance,
        Flags = e.Flags,
        Guid = e.Guid,
        Tint = e.Tint,
    };

    public static MapPlacements ToPlacements(Gta5MapData map) =>
        new(map.Name, map.Parent, map.Entities.Select(ToPlacement).ToList());

    public static Archetype ToArchetype(Gta5Archetype a) => new()
    {
        Name = a.Name,
        LodDistance = a.LodDistance,
        BoundsMin = a.BoundsMin,
        BoundsMax = a.BoundsMax,
        SphereCentre = a.SphereCentre,
        SphereRadius = a.SphereRadius,
        TextureDictionary = a.TextureDictionary,
        DrawableDictionary = a.DrawableDictionary,
        Asset = a.AssetType switch
        {
            Gta5AssetType.Drawable => ArchetypeAsset.Drawable,
            Gta5AssetType.Fragment => ArchetypeAsset.Fragment,
            Gta5AssetType.DrawableDictionary => ArchetypeAsset.DrawableDictionary,
            Gta5AssetType.Assetless => ArchetypeAsset.Assetless,
            _ => ArchetypeAsset.Unknown,
        },
        AssetName = a.AssetName,
        Flags = a.Flags,
    };

    public static List<Archetype> ToArchetypes(Gta5MapTypes types) => types.Archetypes.Select(ToArchetype).ToList();
}

public sealed class Gta5MetaDocument(Gta5Meta meta) : IMetaDocument
{
    public Gta5Meta Inner { get; } = meta;

    public IReadOnlyList<MetaBlock> Blocks { get; } = meta.Blocks.Select(b => new MetaBlock(b.Name, b.Data)).ToList();

    public MetaStruct? Struct(uint name) => null;

    public MetaRef? Resolve(ulong reference)
    {
        int block = (int)(reference & 0xFFF) - 1;
        int offset = (int)((reference >> 12) & 0xFFFFF);
        return block >= 0 && block < Blocks.Count && offset < Blocks[block].Data.Length ? new MetaRef(block, offset) : null;
    }
}
