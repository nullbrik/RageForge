/* RAGEFORGE - RDR2 Map Types */

using RageForge.Rage.World;
using RageForge.Rdr2.Resources;

namespace RageForge.Rdr2.Maps;

public static class Rdr2MapTypes
{
    public const uint MapTypesType = 0xD98BB561;
    public const uint TimeArchetypeType = 0x76B0C56C;

    public const uint Archetypes = 0x018A3B1B;
    public const uint Name = 0xE6E17F14;
    public const uint LodDist = 0xBF74DFA7;
    public const uint Flags = 0x67D26872;
    public const uint BbMin = 0xD9EF8236;
    public const uint BbMax = 0xE78AA618;
    public const uint BsCentre = 0xD61872FF;
    public const uint BsRadius = 0x82E8C5DE;
    public const uint TextureDictionary = 0x75D215A1;
    public const uint DrawableDictionary = 0xFC1FB6FB;
    public const uint AssetType = 0x069004B2;
    public const uint AssetName = 0x9A77C7C5;
    public const uint TimeFlags = 0x8609D52C;

    public static List<Archetype> Read(Rsc8Resource r) => Read(Rsc8Meta.Read(r));

    public static List<Archetype> Read(Rsc8Meta meta) => ReadAll(meta).Archetypes;

    public static (List<Archetype> Archetypes, List<Rdr2Interior> Interiors) ReadAll(Rsc8Resource r) => ReadAll(Rsc8Meta.Read(r));

    public static (List<Archetype> Archetypes, List<Rdr2Interior> Interiors) ReadAll(Rsc8Meta meta)
    {
        if (meta.Root is not { } root || root.Type.Name != MapTypesType)
            throw new InvalidDataException("no CMapTypes root.");
        var archetypes = new List<Archetype>();
        var interiors = new List<Rdr2Interior>();
        foreach (var a in root.Objects(Archetypes))
        {
            archetypes.Add(ReadArchetype(a));
            if (a.Type.Name == Rdr2Interiors.ArchetypeType)
                interiors.Add(Rdr2Interiors.Read(a));
        }
        return (archetypes, interiors);
    }

    public static ArchetypeAsset AssetOf(int type) => type switch
    {
        1 => ArchetypeAsset.Fragment,
        2 => ArchetypeAsset.Drawable,
        3 => ArchetypeAsset.DrawableDictionary,
        4 => ArchetypeAsset.Assetless,
        _ => ArchetypeAsset.Unknown,
    };

    public static Archetype ReadArchetype(Rsc8MetaObject a) => new()
    {
        Name = a.U32(Name),
        LodDistance = a.F32(LodDist),
        Flags = a.U32(Flags),
        BoundsMin = a.Vec3(BbMin),
        BoundsMax = a.Vec3(BbMax),
        SphereCentre = a.Vec3(BsCentre),
        SphereRadius = a.F32(BsRadius),
        TextureDictionary = a.U32(TextureDictionary),
        DrawableDictionary = a.U32(DrawableDictionary),
        Asset = AssetOf(a.I32(AssetType)),
        AssetName = a.U32(AssetName),
        ActiveHours = a.Type.Name == TimeArchetypeType && a.Has(TimeFlags) ? a.U32(TimeFlags) : null,
    };
}
