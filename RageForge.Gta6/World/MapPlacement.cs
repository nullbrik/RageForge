/* RAGEFORGE - Map Placement */

using System.Numerics;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.World;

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

public readonly record struct MapEntity(
    uint Archetype,
    Vector3 Position,
    Quaternion Rotation,
    float ScaleXY,
    float ScaleZ,
    int Parent,
    float LodDistance,
    uint Flags,
    ulong Guid,
    float ChildLodDistance = 0,
    uint Tint = 0,
    LodLevel Level = LodLevel.Unknown)
{
    public bool HasLodLevel => Level is >= LodLevel.Hd and <= LodLevel.Slod4;

    public bool IsLod => Level is LodLevel.Lod or LodLevel.Slod1 or LodLevel.Slod2 or LodLevel.Slod3 or LodLevel.Slod4;

    public int LodParentIndex => (Parent & 0xffff) != 0xffff && (Parent >>> 16) == 0xffff ? Parent & 0xffff : -1;

    public int Depth => Level switch
    {
        LodLevel.Lod => 1,
        LodLevel.Slod1 => 2,
        LodLevel.Slod2 => 3,
        LodLevel.Slod3 => 4,
        LodLevel.Slod4 => 5,
        _ => 0,
    };
}

public readonly record struct MapRoom(uint Name);

public readonly record struct MapEntitySet(uint Name);

public readonly record struct InteriorInstance(uint Archetype, Vector3 Position, Quaternion Rotation);

public sealed record InteriorDef(uint Name, int[] Entities);

public sealed class MapPlacement
{
    public const uint EntitiesField = 0xce501483;
    public const uint RoomsField = 0x0b1811f1;
    public const uint EntitySetsField = 0xd6a799f9;
    public const uint PortalsField = 0x00000033;
    public const uint BlockField = 0xd3593fa6;
    public const uint ParentBlocksField = 0x0000004f;
    public const uint TintMember = 0x3c852527;
    public const uint LodLevelMember = 0x6c8f1715;
    public const int DefaultTintOffset = 0x70;
    public const int DefaultLodLevelOffset = 0x7e;

    public const uint InteriorInstanceField = 0x09cc28be;
    public const uint InteriorArchetypeField = 0x10506455;
    private const int InteriorInstanceSize = 592;
    private const int InteriorArchetypeSize = 544;

    private const int EntitySize = 0x90;
    private const int RoomSize = 0x70;
    private const int EntitySetSize = 0x28;
    private const int PortalSize = 0x40;

    public required IReadOnlyList<MapEntity> Entities { get; init; }
    public required IReadOnlyList<MapRoom> Rooms { get; init; }
    public required IReadOnlyList<MapEntitySet> EntitySets { get; init; }
    public required int PortalCount { get; init; }
    public required IReadOnlyDictionary<uint, (int Offset, int Size)> Fields { get; init; }
    public ulong Name { get; init; }
    public uint MapName { get; init; }
    public uint ParentMapName { get; init; }
    public IReadOnlyList<ulong> ParentBlocks { get; init; } = [];
    public IReadOnlyList<MapEntity> BatchInstances { get; set; } = [];
    public IReadOnlyList<InteriorInstance> InteriorInstances { get; init; } = [];
    public IReadOnlyList<InteriorDef> Interiors { get; init; } = [];

    public static List<(uint Hash, uint Size, ulong Ptr)> Blocks(RageResource r)
    {
        var result = new List<(uint, uint, ulong)>();
        if (r.SysOff(r.U64(0x38)) is not { } table) return result;
        int n = r.U16(0x4c);
        if (n == 0 || table + (long)n * 16 > r.Sys.Length) return result;
        for (int i = 0; i < n; i++)
            result.Add((r.U32(table + 16 * i), r.U32(table + 16 * i + 4), r.U64(table + 16 * i + 8)));
        return result;
    }

    private static int? SysTarget(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, ulong v)
    {
        if (r.SysOff(v) is { } direct) return direct;
        int index = (int)(v & 0xffff) - 1;
        long offset = (long)(v >> 20);
        if (index < 0 || index >= blocks.Count || offset >= blocks[index].Size || r.SysOff(blocks[index].Ptr) is not { } at) return null;
        return at + (int)offset;
    }

    internal static IEnumerable<int> Records(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, uint hash, int size)
    {
        if (size <= 0) yield break;
        foreach (var b in blocks)
        {
            if (b.Hash != hash || r.SysOff(b.Ptr) is not { } at || b.Size % size != 0 || at + (long)b.Size > r.Sys.Length) continue;
            for (int o = at; o + size <= at + b.Size; o += size)
                yield return o;
        }
    }

    private static List<InteriorInstance> ReadInteriorInstances(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks)
    {
        int size = PlacementSchema.Struct(r, InteriorInstanceField)?.Size ?? InteriorInstanceSize;
        var result = new List<InteriorInstance>();
        foreach (int o in Records(r, blocks, InteriorInstanceField, size))
            result.Add(new InteriorInstance(r.U32(o + 0x44), new Vector3(r.F32(o + 0x38), r.F32(o + 0x3c), r.F32(o + 0x40)),
                new Quaternion(r.F32(o + 0x10), r.F32(o + 0x14), r.F32(o + 0x18), r.F32(o + 0x1c))));
        return result;
    }

    private static List<InteriorDef> ReadInteriors(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, Dictionary<int, int> entityAt)
    {
        int size = PlacementSchema.Struct(r, InteriorArchetypeField)?.Size ?? InteriorArchetypeSize;
        var result = new List<InteriorDef>();
        foreach (int o in Records(r, blocks, InteriorArchetypeField, size))
        {
            var list = new List<int>();
            int count = r.U16(o + 0xc8);
            if (SysTarget(r, blocks, r.U64(o + 0xc0)) is { } array && array + 8L * count <= r.Sys.Length)
                for (int k = 0; k < count; k++)
                    if (SysTarget(r, blocks, r.U64(array + 8 * k)) is { } at && entityAt.TryGetValue(at, out int index))
                        list.Add(index);
            result.Add(new InteriorDef(r.U32(o + 0x74), [.. list]));
        }
        return result;
    }

    public static MapEntity Place(in MapEntity local, in InteriorInstance at)
    {
        var world = Quaternion.Concatenate(Quaternion.Conjugate(local.Rotation), at.Rotation);
        return local with { Position = at.Position + Vector3.Transform(local.Position, at.Rotation), Rotation = Quaternion.Conjugate(world), Parent = -1 };
    }

    public bool IsInterior => Rooms.Count > 0;

    public Vector4 Bounds()
    {
        if (Entities.Count == 0) return Vector4.Zero;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var e in Entities)
        {
            if (!float.IsFinite(e.Position.X) || !float.IsFinite(e.Position.Y) || !float.IsFinite(e.Position.Z)) continue;
            min = Vector3.Min(min, e.Position);
            max = Vector3.Max(max, e.Position);
        }
        if (min.X > max.X) return Vector4.Zero;
        var c = (min + max) * 0.5f;
        return new Vector4(c, MathF.Max(1f, (max - min).Length() * 0.5f));
    }

    public static IReadOnlyDictionary<uint, (int Offset, int Size)>? ReadFields(RageResource r)
    {
        if (r.SysOff(r.U64(0x38)) is not { } table) return null;
        int n = r.U16(0x4c);
        if (n == 0 || table + (long)n * 16 > r.Sys.Length) return null;
        var fields = new Dictionary<uint, (int, int)>();
        for (int i = 0; i < n; i++)
        {
            int row = table + 16 * i;
            uint hash = r.U32(row);
            int size = (int)Math.Min(r.U32(row + 4), int.MaxValue);
            if (r.SysOff(r.U64(row + 8)) is not { } off || size <= 0 || off + (long)size > r.Sys.Length) continue;
            fields.TryAdd(hash, (off, size));
        }
        return fields;
    }

    public static bool Probe(RageResource r) =>
        ReadFields(r) is { } f && f.TryGetValue(EntitiesField, out var e) && e.Size % EntitySize == 0;

    public static MapPlacement? Parse(RageResource r)
    {
        if (ReadFields(r) is not { } fields || !fields.TryGetValue(EntitiesField, out var ent) || ent.Size % EntitySize != 0)
            return null;
        var blocks = Blocks(r);

        var schema = PlacementSchema.Struct(r, EntitiesField);
        int tintAt = schema?.OffsetOf(TintMember) is { } t && t + 4 <= EntitySize ? t : DefaultTintOffset;
        int levelAt = schema?.OffsetOf(LodLevelMember) is { } l && l < EntitySize ? l : DefaultLodLevelOffset;
        var entities = new List<MapEntity>(ent.Size / EntitySize);
        var entityAt = new Dictionary<int, int>();
        foreach (int b in Records(r, blocks, EntitiesField, EntitySize))
        {
            entityAt[b] = entities.Count;
            var rot = new Quaternion(r.F32(b + 0x10), r.F32(b + 0x14), r.F32(b + 0x18), r.F32(b + 0x1c));
            entities.Add(new MapEntity(
                Archetype: r.U32(b + 0x44),
                Position: new Vector3(r.F32(b + 0x38), r.F32(b + 0x3c), r.F32(b + 0x40)),
                Rotation: rot,
                ScaleXY: r.F32(b + 0x54),
                ScaleZ: r.F32(b + 0x58),
                Parent: (int)r.U32(b + 0x5c),
                LodDistance: r.F32(b + 0x60),
                Flags: r.U32(b + 0x48),
                Guid: r.U64(b + 0x08),
                ChildLodDistance: r.F32(b + 0x64),
                Tint: r.U32(b + tintAt),
                Level: r.Sys[b + levelAt] is var level && level <= (byte)LodLevel.Slod4 ? (LodLevel)level : LodLevel.Unknown));
        }

        var rooms = new List<MapRoom>();
        if (fields.TryGetValue(RoomsField, out var rf) && rf.Size % RoomSize == 0)
            for (int b = rf.Offset; b + RoomSize <= rf.Offset + rf.Size; b += RoomSize)
                rooms.Add(new MapRoom(r.U32(b)));

        var sets = new List<MapEntitySet>();
        if (fields.TryGetValue(EntitySetsField, out var sf) && sf.Size % EntitySetSize == 0)
            for (int b = sf.Offset; b + EntitySetSize <= sf.Offset + sf.Size; b += EntitySetSize)
                sets.Add(new MapEntitySet(r.U32(b)));

        int portals = fields.TryGetValue(PortalsField, out var pf) && pf.Size % PortalSize == 0 ? pf.Size / PortalSize : 0;

        ulong name = 0;
        uint mapName = 0, parentMapName = 0;
        var parents = new List<ulong>();
        if (fields.TryGetValue(BlockField, out var block) && block.Size >= 0x20)
        {
            name = r.U64(block.Offset + 0x10);
            mapName = r.U32(block.Offset + 0x08);
            if (block.Size >= 0x6c) parentMapName = r.U32(block.Offset + 0x68);
            int count = (int)r.U32(block.Offset + 0x18);
            if (count > 0 && fields.TryGetValue(ParentBlocksField, out var parentField) && parentField.Size == 8 * count)
                for (int k = 0; k < count; k++)
                    parents.Add(r.U64(parentField.Offset + 8 * k));
        }

        return new MapPlacement
        {
            Entities = entities, Rooms = rooms, EntitySets = sets, PortalCount = portals, Fields = fields, Name = name, ParentBlocks = parents, MapName = mapName, ParentMapName = parentMapName,
            InteriorInstances = ReadInteriorInstances(r, blocks),
            Interiors = fields.ContainsKey(InteriorArchetypeField) ? ReadInteriors(r, blocks, entityAt) : [],
        };
    }

    public const uint PropBatchField = 0xba049770;
    public const int PropBatchSize = 368;
    public const int PropInstanceSize = 64;

    public bool HasPropBatches => Fields.ContainsKey(PropBatchField);

    public static List<MapEntity> PropInstances(RageResource r)
    {
        var result = new List<MapEntity>();
        if (r.SysOff(r.U64(0x38)) is not { } table) return result;
        int n = r.U16(0x4c);
        if (n == 0 || table + (long)n * 16 > r.Sys.Length) return result;
        var blocks = new (uint Hash, uint Size, ulong Ptr)[n];
        for (int i = 0; i < n; i++)
            blocks[i] = (r.U32(table + 16 * i), r.U32(table + 16 * i + 4), r.U64(table + 16 * i + 8));
        foreach (var block in blocks)
        {
            if (block.Hash != PropBatchField || r.SysOff(block.Ptr) is not { } at || at + (long)block.Size > r.Sys.Length) continue;
            for (int o = at; o + PropBatchSize <= at + block.Size; o += PropBatchSize)
            {
                ulong reference = r.U64(o + 0x90);
                int count = r.U16(o + 0x98);
                int index = (int)(reference & 0xffff) - 1;
                long offset = (long)(reference >> 20);
                if (index < 0 || index >= n || offset + (long)count * PropInstanceSize > blocks[index].Size) continue;
                byte[] page;
                int start;
                if (r.SysOff(blocks[index].Ptr) is { } s) (page, start) = (r.Sys, s);
                else if (r.GfxOff(blocks[index].Ptr) is { } g) (page, start) = (r.Gfx, g);
                else continue;
                start += (int)offset;
                if (start + (long)count * PropInstanceSize > page.Length) continue;
                uint archetype = r.U32(o + 0x44);
                float lod = r.F32(o + 0x60);
                for (int k = 0; k < count; k++)
                    if (Instance(page, start + PropInstanceSize * k, archetype, lod) is { } e) result.Add(e);
            }
        }
        return result;
    }

    private static MapEntity? Instance(byte[] page, int q, uint archetype, float lod)
    {
        float F(int o) => System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(page.AsSpan(q + o));
        var columns = new Vector3[3];
        for (int c = 0; c < 3; c++) columns[c] = new Vector3(F(4 * c), F(16 + 4 * c), F(32 + 4 * c));
        var scale = new Vector3(columns[0].Length(), columns[1].Length(), columns[2].Length());
        if (!float.IsFinite(scale.X + scale.Y + scale.Z) || scale.X <= 0 || scale.Y <= 0 || scale.Z <= 0) return null;
        var rowVector = new Matrix4x4(
            columns[0].X / scale.X, columns[0].Y / scale.X, columns[0].Z / scale.X, 0,
            columns[1].X / scale.Y, columns[1].Y / scale.Y, columns[1].Z / scale.Y, 0,
            columns[2].X / scale.Z, columns[2].Y / scale.Z, columns[2].Z / scale.Z, 0,
            0, 0, 0, 1);
        var rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rowVector));
        return new MapEntity(archetype, new Vector3(F(12), F(28), F(44)), rotation, (scale.X + scale.Y) * 0.5f, scale.Z,
            -1, lod, 0, 0, Level: LodLevel.Lod);
    }

    public static (int Block, int Entity)? ResolveLodParent(in MapEntity child, IReadOnlyList<MapPlacement?> parentBlocks)
    {
        int index = child.LodParentIndex;
        if (index < 0) return null;
        (int Block, int Entity)? best = null;
        float bestDistance = float.MaxValue;
        var at = new Vector2(child.Position.X, child.Position.Y);
        for (int k = 0; k < parentBlocks.Count; k++)
        {
            if (parentBlocks[k] is not { } mp || index >= mp.Entities.Count) continue;
            var parent = mp.Entities[index];
            if (!parent.IsLod || child.HasLodLevel && parent.Depth <= child.Depth) continue;
            float d = Vector2.Distance(at, new Vector2(parent.Position.X, parent.Position.Y));
            if (d < bestDistance)
            {
                bestDistance = d;
                best = (k, index);
            }
        }
        return best;
    }
}
