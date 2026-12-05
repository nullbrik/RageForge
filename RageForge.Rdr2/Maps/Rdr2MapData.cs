/* RAGEFORGE - RDR2 Map Data */

using System.Numerics;
using RageForge.Rage.World;
using RageForge.Rdr2.Resources;

namespace RageForge.Rdr2.Maps;

public static class Rdr2MapData
{
    public const uint MapDataType = 0xD3593FA6;
    public const uint EntityType = 0xCE501483;
    public const uint InteriorInstanceType = 0x09CC28BE;
    public const uint LodInParentMapFlag = 8;
    public const uint ScriptedFlag = 1;

    public const uint Name = 0xE6E17F14;
    public const uint Parent = 0xA99C4651;
    public const uint Flags = 0x67D26872;
    public const uint ContentFlags = 0x6A675035;
    public const uint StreamingExtentsMin = 0xDD22821F;
    public const uint StreamingExtentsMax = 0xA22EA335;
    public const uint EntitiesExtentsMin = 0x1C75BCF1;
    public const uint EntitiesExtentsMax = 0x6D074437;
    public const uint Entities = 0xCCAB9307;

    public const uint ArchetypeName = 0xA023A02C;
    public const uint Id = 0x1B60404D;
    public const uint Position = 0x01166164;
    public const uint Rotation = 0x77DD4010;
    public const uint ScaleXY = 0x9CA32637;
    public const uint ScaleZ = 0x10FB7C42;
    public const uint ParentIndex = 0xD89231BD;
    public const uint LodDist = 0xBF74DFA7;
    public const uint ChildLodDist = 0xCA974BCD;
    public const uint LodLevel = 0x6C8F1715;
    public const uint NumChildren = 0xA687AC89;
    public const uint TintValue = 0x3C852527;
    public const uint DefaultEntitySets = 0x53DF8649;

    public static MapPlacements Read(Rsc8Resource r) => Read(Rsc8Meta.Read(r));

    public static MapPlacements Read(Rsc8Meta meta)
    {
        if (meta.Root is not { } root || root.Type.Name != MapDataType)
            throw new InvalidDataException("no CMapData root.");
        var placements = new List<Placement>();
        var interiors = new List<InteriorPlacement>();
        int skipped = 0;
        foreach (var e in root.Objects(Entities))
        {
            if (e.Type.Name == InteriorInstanceType)
            {
                interiors.Add(new InteriorPlacement(placements.Count, e.U32s(DefaultEntitySets)));
                placements.Add(ReadInteriorInstance(e));
                continue;
            }
            if (e.Type.Name != EntityType)
            {
                skipped++;
                continue;
            }
            placements.Add(ReadEntity(e));
        }
        return new MapPlacements(root.U32(Name), root.U32(Parent), placements)
        {
            Flags = root.U32(Flags),
            ContentFlags = root.U32(ContentFlags),
            StreamingMin = root.Vec3(StreamingExtentsMin),
            StreamingMax = root.Vec3(StreamingExtentsMax),
            EntitiesMin = root.Vec3(EntitiesExtentsMin),
            EntitiesMax = root.Vec3(EntitiesExtentsMax),
            SkippedEntities = skipped,
            Interiors = interiors,
        };
    }

    public static Placement ReadEntity(Rsc8MetaObject e)
    {
        var q = e.Vec4(Rotation);
        var rotation = new Quaternion(q.X, q.Y, q.Z, q.W);
        uint level = e.U32(LodLevel, uint.MaxValue);
        return new Placement
        {
            Archetype = e.U32(ArchetypeName),
            Flags = e.U32(Flags),
            Guid = e.U64(Id),
            Position = e.Vec3(Position),
            Orientation = rotation.LengthSquared() < 1e-8f ? Quaternion.Identity : Quaternion.Conjugate(Quaternion.Normalize(rotation)),
            Scale = new Vector3(e.F32(ScaleXY, 1f), e.F32(ScaleXY, 1f), e.F32(ScaleZ, 1f)),
            LodParent = e.I32(ParentIndex, -1),
            LodDistance = e.F32(LodDist),
            ChildLodDistance = e.F32(ChildLodDist),
            Level = level <= 6 ? (RageForge.Rage.World.LodLevel)level : RageForge.Rage.World.LodLevel.Unknown,
            ChildCount = (int)e.U32(NumChildren),
            Tint = e.U32(TintValue),
        };
    }

    public static Placement ReadInteriorInstance(Rsc8MetaObject e)
    {
        var q = e.Vec4(Rotation);
        var rotation = new Quaternion(q.X, q.Y, q.Z, q.W);
        return ReadEntity(e) with { Orientation = rotation.LengthSquared() < 1e-8f ? Quaternion.Identity : Quaternion.Normalize(rotation) };
    }

    public static bool IsLodInParentMap(Placement p) => (p.Flags & LodInParentMapFlag) != 0;

    public static bool IsScripted(MapPlacements map) => (map.Flags & ScriptedFlag) != 0;
}
