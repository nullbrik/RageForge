/* RAGEFORGE - Archetype Details */

using System.Numerics;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.World;

public enum ArchetypeAssetType : byte
{
    Uninitialized,
    Fragment,
    Drawable,
    DrawableDictionary,
    Assetless,
}

public enum ArchetypeKind : byte
{
    Base,
    Time,
    Interior,
}

public readonly record struct ArchetypeDetail(
    uint Name,
    ArchetypeKind Kind,
    float LodDistance,
    float HdTextureDistance,
    Vector3 BoxMin,
    Vector3 BoxMax,
    Vector3 SphereCentre,
    float SphereRadius,
    uint Flags,
    uint Dictionary,
    uint PhysicsDictionary,
    ArchetypeAssetType AssetType,
    uint AssetName,
    uint EntityType,
    uint TimeFlags,
    ulong Asset64,
    ulong Dictionary64)
{
    public IEnumerable<int> Hours()
    {
        for (int h = 0; h < 24; h++)
            if ((TimeFlags >> h & 1) != 0) yield return h;
    }
}

public static class ArchetypeDetails
{
    public const uint BaseStruct = 0x82d6fc83;
    public const uint TimeStruct = 0x76b0c56c;
    public const uint InteriorStruct = 0x10506455;
    public const uint TimeFlagsMember = 0x8609d52c;
    public const uint Asset64Member = 0x8bfb6095;
    public const uint Dictionary64Member = 0x4101ba4d;

    public static List<ArchetypeDetail> Parse(RageResource r)
    {
        var result = new List<ArchetypeDetail>();
        var blocks = MapPlacement.Blocks(r);
        foreach (var (hash, kind) in new[] { (BaseStruct, ArchetypeKind.Base), (TimeStruct, ArchetypeKind.Time), (InteriorStruct, ArchetypeKind.Interior) })
        {
            if (!blocks.Exists(b => b.Hash == hash)) continue;
            var schema = PlacementSchema.Struct(r, hash);
            int size = schema?.Size ?? 0xb8;
            if (size < 0xb4) continue;
            int time = kind == ArchetypeKind.Time ? schema?.OffsetOf(TimeFlagsMember) ?? -1 : -1;
            int asset64 = schema?.OffsetOf(Asset64Member) ?? -1;
            int dictionary64 = schema?.OffsetOf(Dictionary64Member) ?? -1;
            foreach (var b in blocks)
            {
                if (b.Hash != hash || r.SysOff(b.Ptr) is not { } at || b.Size % size != 0 || at + (long)b.Size > r.Sys.Length) continue;
                for (int o = at; o + size <= at + b.Size; o += size)
                {
                    Vector3 V(int k) => new(r.F32(o + k), r.F32(o + k + 4), r.F32(o + k + 8));
                    result.Add(new ArchetypeDetail(r.U32(o + 0x74), kind, r.F32(o + 0x38), r.F32(o + 0x70), V(0x40), V(0x4c), V(0x58), r.F32(o + 0x64),
                        r.U32(o + 0x68), r.U32(o + 0x7c), r.U32(o + 0x80), r.U32(o + 0x84) is var t and <= 4 ? (ArchetypeAssetType)t : ArchetypeAssetType.Uninitialized,
                        r.U32(o + 0x88), r.U32(o + 0xb0), time >= 0 && time + 4 <= size ? r.U32(o + time) & 0xffffff : 0,
                        asset64 >= 0 && asset64 + 8 <= size ? r.U64(o + asset64) : 0, dictionary64 >= 0 && dictionary64 + 8 <= size ? r.U64(o + dictionary64) : 0));
                }
            }
        }
        return result;
    }
}
