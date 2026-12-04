/* RAGEFORGE - GTA V Map Types */

using System.Numerics;
using RageForge.Gta5.Resources;
using static RageForge.Gta5.Maps.Gta5MapData;

namespace RageForge.Gta5.Maps;

public enum Gta5AssetType
{
    Uninitialized = 0,
    Fragment = 1,
    Drawable = 2,
    DrawableDictionary = 3,
    Assetless = 4,
}

public enum Gta5ArchetypeKind
{
    Base,
    Time,
    Interior,
}

public sealed record Gta5EntitySet(uint Name, IReadOnlyList<Gta5MapEntity> Entities);

public sealed record Gta5Archetype
{
    public required uint Name { get; init; }
    public Gta5ArchetypeKind Kind { get; init; }
    public float LodDistance { get; init; }
    public uint Flags { get; init; }
    public Vector3 BoundsMin { get; init; }
    public Vector3 BoundsMax { get; init; }
    public Vector3 SphereCentre { get; init; }
    public float SphereRadius { get; init; }
    public uint TextureDictionary { get; init; }
    public uint DrawableDictionary { get; init; }
    public Gta5AssetType AssetType { get; init; }
    public uint AssetName { get; init; }
    public IReadOnlyList<Gta5MapEntity> Entities { get; init; } = [];
    public IReadOnlyList<Gta5EntitySet> EntitySets { get; init; } = [];
    public uint TimeFlags { get; init; }

    public bool IsShadowProxy => (Flags & ShadowProxyFlag) != 0;

    public bool IsActiveAt(int hour) => Kind != Gta5ArchetypeKind.Time || ((TimeFlags >> (((hour % 24) + 24) % 24)) & 1) != 0;

    private const uint ShadowProxyFlag = 2048;
}

public sealed record Gta5MapTypes
{
    public const uint MapTypesType = 3649811809;
    public const uint BaseArchetypeType = 2195127427;
    public const uint TimeArchetypeType = 1991296364;
    public const uint InteriorArchetypeType = 273704021;
    public const uint EntitySetType = 3601308153;
    public const int BaseSize = 144;
    public const int TimeSize = 160;
    public const int LegacySize = 128;

    public required uint Name { get; init; }
    public required IReadOnlyList<Gta5Archetype> Archetypes { get; init; }
    public IReadOnlyList<uint> Dependencies { get; init; } = [];

    public static Gta5MapTypes Read(Rsc7Resource r)
    {
        if (r.Version != Gta5MapData.Version)
            throw new NotSupportedException($"map types version {r.Version} not supported (expected {Gta5MapData.Version}).");
        return Read(Gta5Meta.Read(r));
    }

    public static Gta5MapTypes Read(Gta5Meta meta)
    {
        if (meta.Find(MapTypesType) is not { } root)
            throw new InvalidDataException("no CMapTypes block.");
        var s = meta.Span(root, 0x50);
        var archetypes = new List<Gta5Archetype>();
        foreach (var at in meta.Pointers(s[0x18..]))
        {
            uint type = meta.BlockName(at);
            if (type == BaseArchetypeType && IsLegacyBlock(meta, at))
                archetypes.Add(ReadLegacy(meta.Span(at, LegacySize)));
            else if (type == BaseArchetypeType)
                archetypes.Add(ReadBase(meta.Span(at, BaseSize)));
            else if (type == TimeArchetypeType)
            {
                var a = meta.Span(at, TimeSize);
                archetypes.Add(ReadBase(a) with { Kind = Gta5ArchetypeKind.Time, TimeFlags = U32(a, 0x90) });
            }
            else if (type == InteriorArchetypeType)
                archetypes.Add(ReadInterior(meta, at));
        }
        return new Gta5MapTypes
        {
            Name = U32(s, 0x28),
            Archetypes = archetypes,
            Dependencies = meta.Hashes(s[0x30..]),
        };
    }

    private static Gta5Archetype ReadBase(ReadOnlySpan<byte> a) => new()
    {
        LodDistance = F32(a, 0x08),
        Flags = U32(a, 0x0C),
        BoundsMin = Vec3(a, 0x20),
        BoundsMax = Vec3(a, 0x30),
        SphereCentre = Vec3(a, 0x40),
        SphereRadius = F32(a, 0x50),
        Name = U32(a, 0x58),
        TextureDictionary = U32(a, 0x5C),
        DrawableDictionary = U32(a, 0x64),
        AssetType = (Gta5AssetType)U32(a, 0x6C),
        AssetName = U32(a, 0x70),
    };

    private static bool IsLegacyBlock(Gta5Meta meta, Gta5MetaRef at)
    {
        int length = meta.Blocks[at.Block].Data.Length;
        return length % BaseSize != 0 && length % LegacySize == 0;
    }

    private static Gta5Archetype ReadLegacy(ReadOnlySpan<byte> a)
    {
        var archetype = ReadBase([.. a, .. new byte[BaseSize - LegacySize]]);
        return archetype with { AssetType = Gta5AssetType.Uninitialized, AssetName = archetype.Name };
    }

    private static Gta5Archetype ReadInterior(Gta5Meta meta, Gta5MetaRef at)
    {
        var a = meta.Span(at, 0xF0);
        var sets = new List<Gta5EntitySet>();
        foreach (var set in meta.Structures(a[0xC8..], EntitySetType, 48))
        {
            var d = meta.Span(set, 48);
            sets.Add(new Gta5EntitySet(U32(d, 0x08), Entities(meta, d[0x20..])));
        }
        return ReadBase(a) with
        {
            Kind = Gta5ArchetypeKind.Interior,
            Entities = Entities(meta, a[0x98..]),
            EntitySets = sets,
        };
    }

    private static List<Gta5MapEntity> Entities(Gta5Meta meta, ReadOnlySpan<byte> field)
    {
        var list = new List<Gta5MapEntity>();
        foreach (var at in meta.Pointers(field))
            if (meta.BlockName(at) == EntityType)
                list.Add(ReadEntity(meta.Span(at, EntitySize)));
        return list;
    }
}
