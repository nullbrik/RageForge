/* RAGEFORGE - LOD Lights */

using System.Buffers.Binary;
using System.Numerics;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.World;

public readonly record struct DistantLight(Vector3 Position, uint Colour, byte Extra, float Intensity, byte Type, byte Flags, uint Hash, float TimeMultiplier, float Random);

public readonly record struct LodLightShape(Vector3 Direction, float Falloff, float FalloffExponent, float ConeInner, float ConeOuter, Vector3? Tangent, uint ObjectId);

public sealed record LodLightFile(uint Name, uint Parent, uint Flags, DistantLight[] Distant, LodLightShape[] Shapes)
{
    public bool IsDistant => (Flags & 2) != 0;
}

public static class LodLights
{
    public const uint MapDataStruct = 0xd3593fa6;
    public const uint DistantMember = 0xb0199551;
    public const uint LodMember = 0x69c2c0fa;
    public const uint NameMember = 0xe6e17f14;
    public const uint ParentMember = 0xa99c4651;
    public const uint FlagsMember = 0x67d26872;
    public const uint VectorStruct = 0xe2cbcfd4;
    public const uint XMember = 0x9303a5e5;
    public const uint YMember = 0x80950108;
    public const uint ZMember = 0xb6606c9e;

    public const uint PositionColumn = 0x01166164;
    public const uint ColourColumn = 0x94720dec;
    public const uint IntensityColumn = 0xefcd993d;
    public const uint HashColumn = 0x3e818018;
    public const uint TimeMultiplierColumn = 0x699dd4d9;
    public const uint RandomColumn = 0xa13c79ef;
    public const uint TypeColumn = 0x1cbbbe30;
    public const uint FlagsColumn = 0x67d26872;
    public const uint DirectionColumn = 0x34df9828;
    public const uint FalloffColumn = 0xcc6806e8;
    public const uint ExponentColumn = 0x2bb342ba;
    public const uint ConeInnerColumn = 0x455c3938;
    public const uint ConeOuterColumn = 0xbc76acc0;
    public const uint TangentColumn = 0x8e6f0ba9;
    public const uint ObjectColumn = 0x0e852fda;

    private static readonly Dictionary<uint, int> DistantDefaults = new()
    {
        [PositionColumn] = 0x00, [ColourColumn] = 0x10, [IntensityColumn] = 0x20, [HashColumn] = 0x40, [TimeMultiplierColumn] = 0x50,
        [RandomColumn] = 0x70, [TypeColumn] = 0x90, [FlagsColumn] = 0xa0,
    };

    private static readonly Dictionary<uint, int> LodDefaults = new()
    {
        [DirectionColumn] = 0x00, [FalloffColumn] = 0x10, [ExponentColumn] = 0x20, [ConeInnerColumn] = 0x40, [ConeOuterColumn] = 0x50,
        [TangentColumn] = 0x60, [ObjectColumn] = 0x80,
    };

    public static Vector3 Octahedral(float u, float v)
    {
        float x = 2 * u - 1, y = 2 * v - 1, z = 1 - MathF.Abs(x) - MathF.Abs(y);
        if (z < 0) (x, y) = ((1 - MathF.Abs(y)) * MathF.CopySign(1, x), (1 - MathF.Abs(x)) * MathF.CopySign(1, y));
        var n = new Vector3(x, y, z);
        return n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ;
    }

    public static LodLightFile? Parse(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        int mapIndex = blocks.FindIndex(b => b.Hash == MapDataStruct);
        if (mapIndex < 0 || r.SysOff(blocks[mapIndex].Ptr) is not { } map) return null;
        var schema = PlacementSchema.Structs(r);
        var mapSchema = schema.FirstOrDefault(s => s.Name == MapDataStruct);
        int Member(SchemaStruct? s, uint name, int fallback) => s?.OffsetOf(name) ?? fallback;
        SchemaStruct? Referenced(uint member) => mapSchema?.Members.FirstOrDefault(m => m.Name == member) is { } m ? schema.FirstOrDefault(s => s.Name == m.Reference) : null;

        (byte[] Page, int At)? Resolve(ulong v)
        {
            int index = (int)(v & 0xffff) - 1;
            long offset = (long)(v >> 20);
            if (index >= 0 && index < blocks.Count && offset < blocks[index].Size)
            {
                if (r.SysOff(blocks[index].Ptr) is { } s) return (r.Sys, s + (int)offset);
                if (r.GfxOff(blocks[index].Ptr) is { } g) return (r.Gfx, g + (int)offset);
            }
            if (r.SysOff(v) is { } direct) return (r.Sys, direct);
            if (r.GfxOff(v) is { } gfx) return (r.Gfx, gfx);
            return null;
        }
        (byte[] Page, int At, int Count)? Column(int soa, SchemaStruct? s, Dictionary<uint, int> defaults, uint name, int stride)
        {
            int field = soa + Member(s, name, defaults[name]);
            int count = r.U16(field + 8);
            if (count == 0 || Resolve(r.U64(field)) is not { } at || at.At < 0 || at.At + (long)count * stride > at.Page.Length) return null;
            return (at.Page, at.At, count);
        }
        var vector = schema.FirstOrDefault(s => s.Name == VectorStruct);
        int vectorSize = vector?.Size ?? 16;
        int vx = Member(vector, XMember, 0), vy = Member(vector, YMember, 4), vz = Member(vector, ZMember, 8);
        static float F(byte[] p, int o) => BinaryPrimitives.ReadSingleLittleEndian(p.AsSpan(o));
        static uint U(byte[] p, int o) => BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(o));
        static float H(byte[] p, int o) => (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(o)));

        var distant = new List<DistantLight>();
        var distantSchema = Referenced(DistantMember);
        int distantAt = map + Member(mapSchema, DistantMember, 0x290);
        if (Column(distantAt, distantSchema, DistantDefaults, PositionColumn, vectorSize) is { } positions)
        {
            var colour = Column(distantAt, distantSchema, DistantDefaults, ColourColumn, 4);
            var intensity = Column(distantAt, distantSchema, DistantDefaults, IntensityColumn, 4);
            var hash = Column(distantAt, distantSchema, DistantDefaults, HashColumn, 4);
            var time = Column(distantAt, distantSchema, DistantDefaults, TimeMultiplierColumn, 2);
            var random = Column(distantAt, distantSchema, DistantDefaults, RandomColumn, 2);
            var type = Column(distantAt, distantSchema, DistantDefaults, TypeColumn, 1);
            var flags = Column(distantAt, distantSchema, DistantDefaults, FlagsColumn, 1);
            for (int i = 0; i < positions.Count; i++)
            {
                int p = positions.At + i * vectorSize;
                uint c = colour is { } cc && i < cc.Count ? U(cc.Page, cc.At + 4 * i) : 0xffffff;
                distant.Add(new DistantLight(new Vector3(F(positions.Page, p + vx), F(positions.Page, p + vy), F(positions.Page, p + vz)),
                    (c & 0xff) << 16 | (c >> 8 & 0xff) << 8 | (c >> 16 & 0xff), (byte)(c >> 24),
                    intensity is { } ii && i < ii.Count ? F(ii.Page, ii.At + 4 * i) : 0,
                    type is { } tt && i < tt.Count ? tt.Page[tt.At + i] : (byte)0,
                    flags is { } ff && i < ff.Count ? ff.Page[ff.At + i] : (byte)0,
                    hash is { } hh && i < hh.Count ? U(hh.Page, hh.At + 4 * i) : 0,
                    time is { } tm && i < tm.Count ? H(tm.Page, tm.At + 2 * i) : 1,
                    random is { } rr && i < rr.Count ? H(rr.Page, rr.At + 2 * i) : 0));
            }
        }

        var shapes = new List<LodLightShape>();
        var lodSchema = Referenced(LodMember);
        int lodAt = map + Member(mapSchema, LodMember, 0x1f0);
        if (Column(lodAt, lodSchema, LodDefaults, DirectionColumn, vectorSize) is { } directions)
        {
            var falloff = Column(lodAt, lodSchema, LodDefaults, FalloffColumn, 4);
            var exponent = Column(lodAt, lodSchema, LodDefaults, ExponentColumn, 4);
            var inner = Column(lodAt, lodSchema, LodDefaults, ConeInnerColumn, 1);
            var outer = Column(lodAt, lodSchema, LodDefaults, ConeOuterColumn, 1);
            var tangent = Column(lodAt, lodSchema, LodDefaults, TangentColumn, 4);
            var objects = Column(lodAt, lodSchema, LodDefaults, ObjectColumn, 4);
            for (int i = 0; i < directions.Count; i++)
            {
                int d = directions.At + i * vectorSize;
                Vector3? t = null;
                if (tangent is { } tg && i < tg.Count && U(tg.Page, tg.At + 4 * i) is var packed && packed != 0x7fff7fff)
                    t = Octahedral(H(tg.Page, tg.At + 4 * i), H(tg.Page, tg.At + 4 * i + 2));
                shapes.Add(new LodLightShape(new Vector3(F(directions.Page, d + vx), F(directions.Page, d + vy), F(directions.Page, d + vz)),
                    falloff is { } fo && i < fo.Count ? F(fo.Page, fo.At + 4 * i) : 0,
                    exponent is { } ex && i < ex.Count ? F(ex.Page, ex.At + 4 * i) : 0,
                    inner is { } ci && i < ci.Count ? ci.Page[ci.At + i] * 180f / 255f : 0,
                    outer is { } co && i < co.Count ? co.Page[co.At + i] * 180f / 255f : 0,
                    t, objects is { } ob && i < ob.Count ? U(ob.Page, ob.At + 4 * i) : 0));
            }
        }
        if (distant.Count == 0 && shapes.Count == 0) return null;
        return new LodLightFile(r.U32(map + Member(mapSchema, NameMember, 0x08)), r.U32(map + Member(mapSchema, ParentMember, 0x68)),
            r.U32(map + Member(mapSchema, FlagsMember, 0x80)), [.. distant], [.. shapes]);
    }

    public static IEnumerable<(DistantLight Light, LodLightShape? Shape)> Pair(IReadOnlyList<LodLightFile> files)
    {
        var lodByParent = new Dictionary<uint, LodLightFile>();
        foreach (var f in files)
            if (!f.IsDistant && f.Shapes.Length > 0 && f.Parent != 0) lodByParent.TryAdd(f.Parent, f);
        foreach (var f in files)
        {
            if (!f.IsDistant) continue;
            var shapes = lodByParent.TryGetValue(f.Name, out var lod) && lod.Shapes.Length == f.Distant.Length ? lod.Shapes : null;
            for (int i = 0; i < f.Distant.Length; i++)
                yield return (f.Distant[i], shapes?[i]);
        }
    }
}
