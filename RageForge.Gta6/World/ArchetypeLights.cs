/* RAGEFORGE - Archetype Lights */

using System.Numerics;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.World;

public enum LightKind : byte
{
    Point = 1,
    Spot = 2,
    Capsule = 4,
}

public readonly record struct ArchetypeLight(
    Vector3 Position,
    Vector3 Direction,
    uint Colour,
    float Intensity,
    float Range,
    float FalloffExponent,
    float ConeInner,
    float ConeOuter,
    LightKind Kind,
    uint Hours,
    Vector3 ExtensionOffset = default)
{
    public bool IsOnAt(int hour) => Hours == 0 || (Hours & (1u << (hour % 24))) != 0;
}

public static class ArchetypeLights
{
    public const uint ArchetypeStruct = 0x82d6fc83;
    public const uint ExtensionStruct = 0x27922c43;
    public const uint LightStruct = 0xf54b227b;
    public const uint IntensityMember = 0xefcd993d;
    public const uint RangeMember = 0xcc6806e8;
    public const uint FalloffExponentMember = 0x2bb342ba;
    public const uint TypeMember = 0x1cbbbe30;
    public const uint ConeInnerMember = 0x455c3938;
    public const uint ConeOuterMember = 0xf8d9e344;

    private const int ArchetypeSize = 0xb8;
    private const int ExtensionSize = 0x50;
    private const int LightSize = 672;

    public static Dictionary<uint, ArchetypeLight[]> Parse(RageResource r)
    {
        var result = new Dictionary<uint, ArchetypeLight[]>();
        var blocks = MapPlacement.Blocks(r);
        if (!blocks.Exists(b => b.Hash == LightStruct)) return result;
        var light = PlacementSchema.Struct(r, LightStruct);
        int lightSize = light?.Size ?? LightSize;
        int intensityAt = light?.OffsetOf(IntensityMember) ?? -1;
        int rangeAt = light?.OffsetOf(RangeMember) ?? -1;
        int exponentAt = light?.OffsetOf(FalloffExponentMember) ?? -1;
        int typeAt = light?.OffsetOf(TypeMember) ?? -1;
        int innerAt = light?.OffsetOf(ConeInnerMember) ?? -1;
        int outerAt = light?.OffsetOf(ConeOuterMember) ?? -1;
        int archetypeSize = PlacementSchema.Struct(r, ArchetypeStruct)?.Size ?? ArchetypeSize;

        float F(int o, int at) => at >= 0 && at + 4 <= lightSize ? r.F32(o + at) : 0f;

        foreach (int a in Objects(r, blocks, ArchetypeStruct, archetypeSize))
        {
            var list = new List<ArchetypeLight>();
            foreach (int ext in Array(r, blocks, a + 0x90, 8))
            {
                if (Target(r, blocks, r.U64(ext)) is not { } e || BlockOf(r, blocks, e) != ExtensionStruct) continue;
                var offset = new Vector3(r.F32(e + 0x10), r.F32(e + 0x14), r.F32(e + 0x18));
                foreach (int l in Array(r, blocks, e + 0x20, lightSize))
                {
                    uint rgb = (uint)r.Sys[l + 0x288] << 16 | (uint)r.Sys[l + 0x289] << 8 | r.Sys[l + 0x28a];
                    float range = F(l, rangeAt);
                    float intensity = F(l, intensityAt);
                    if (range <= 0 || intensity <= 0 || !float.IsFinite(range + intensity)) continue;
                    int type = typeAt >= 0 ? r.Sys[l + typeAt] : 1;
                    var kind = type switch { 2 => LightKind.Spot, 4 => LightKind.Capsule, _ => LightKind.Point };
                    list.Add(new ArchetypeLight(
                        offset + new Vector3(r.F32(l + 0x120), r.F32(l + 0x124), r.F32(l + 0x128)),
                        new Vector3(r.F32(l + 0x1a0), r.F32(l + 0x1a4), r.F32(l + 0x1a8)),
                        rgb, intensity, range, F(l, exponentAt), F(l, innerAt), F(l, outerAt), kind,
                        r.U32(l + 0x144) & 0xFFFFFF, offset));
                }
            }
            if (list.Count > 0) result.TryAdd(r.U32(a + 0x74), [.. list]);
        }
        return result;
    }

    private static IEnumerable<int> Objects(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, uint hash, int size)
    {
        foreach (var b in blocks)
        {
            if (b.Hash != hash || r.SysOff(b.Ptr) is not { } at || b.Size % size != 0 || at + (long)b.Size > r.Sys.Length) continue;
            for (int o = at; o + size <= at + b.Size; o += size)
                yield return o;
        }
    }

    private static IEnumerable<int> Array(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, int field, int stride)
    {
        int count = r.U16(field + 8);
        if (count == 0 || Target(r, blocks, r.U64(field)) is not { } at || at + (long)count * stride > r.Sys.Length) yield break;
        for (int k = 0; k < count; k++)
            yield return at + k * stride;
    }

    private static int? Target(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, ulong v)
    {
        if (r.SysOff(v) is { } direct) return direct;
        int index = (int)(v & 0xffff) - 1;
        long offset = (long)(v >> 20);
        if (index < 0 || index >= blocks.Count || offset >= blocks[index].Size || r.SysOff(blocks[index].Ptr) is not { } at) return null;
        return at + (int)offset;
    }

    private static uint BlockOf(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, int at)
    {
        foreach (var b in blocks)
            if (r.SysOff(b.Ptr) is { } start && at >= start && at < start + b.Size)
                return b.Hash;
        return 0;
    }
}
