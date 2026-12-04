/* RAGEFORGE - Interior Layouts */

using System.Numerics;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.World;

public sealed record InteriorRoom(uint Name, Vector3 Min, Vector3 Max, uint Timecycle, uint SecondaryTimecycle, uint Flags, int Floor, int[] Entities);

public sealed record InteriorPortal(uint RoomFrom, uint RoomTo, uint Flags, uint Opacity, Vector3[] Corners, int[] Entities);

public sealed record InteriorEntitySet(uint Name, int[] Entities, uint[] Locations);

public sealed record InteriorLayout(uint Name, uint Flags, Vector3 Min, Vector3 Max, int[] Entities, IReadOnlyList<InteriorRoom> Rooms, IReadOnlyList<InteriorPortal> Portals, IReadOnlyList<InteriorEntitySet> EntitySets)
{
    public IEnumerable<int> SetEntities => EntitySets.SelectMany(s => s.Entities);
}

public static class InteriorLayouts
{
    public const uint ArchetypeStruct = MapPlacement.InteriorArchetypeField;
    public const uint RoomStruct = 0x0b1811f1;
    public const uint PortalStruct = 0x995072ca;
    public const uint EntitySetStruct = 0xd6a799f9;

    private const uint NameMember = 0xe6e17f14;
    private const uint MinMember = 0xd9ef8236;
    private const uint MaxMember = 0xe78aa618;
    private const uint EntitiesMember = 0xccab9307;
    private const uint AttachedMember = 0x8e05312c;

    public static List<InteriorLayout> Read(RageResource r)
    {
        var result = new List<InteriorLayout>();
        var blocks = MapPlacement.Blocks(r);
        if (!blocks.Any(b => b.Hash == ArchetypeStruct)) return result;
        var entityAt = new Dictionary<int, int>();
        foreach (int o in Objects(r, blocks, MapPlacement.EntitiesField, 0x90))
            entityAt[o] = entityAt.Count;

        var arch = PlacementSchema.Struct(r, ArchetypeStruct);
        var room = PlacementSchema.Struct(r, RoomStruct);
        var portal = PlacementSchema.Struct(r, PortalStruct);
        var set = PlacementSchema.Struct(r, EntitySetStruct);
        int archSize = arch?.Size ?? 544;
        int aName = arch?.OffsetOf(NameMember) ?? 0x74, aMin = arch?.OffsetOf(MinMember) ?? 0x40, aMax = arch?.OffsetOf(MaxMember) ?? 0x4c;
        int aEntities = arch?.OffsetOf(EntitiesMember) ?? 0xc0, aSets = arch?.OffsetOf(0x45bcb930) ?? 0xf0;
        int? aRooms = arch?.OffsetOf(0xcd20d7a8), aPortals = arch?.OffsetOf(0x89f7e992), aFlags = arch?.OffsetOf(0xd607de68);

        Vector3 V3(int o) => new(r.F32(o), r.F32(o + 4), r.F32(o + 8));
        (int Base, int Count)? Span(int at)
        {
            int count = Math.Min((int)r.U16(at + 8), 100_000);
            return count > 0 && Resolve(r, blocks, r.U64(at)) is { } b ? (b, count) : null;
        }
        uint[] U32s(int at) => Span(at) is { } s && s.Base + 4L * s.Count <= r.Sys.Length ? [.. Enumerable.Range(0, s.Count).Select(i => r.U32(s.Base + 4 * i))] : [];
        int[] Pointers(int at)
        {
            if (Span(at) is not { } s || s.Base + 8L * s.Count > r.Sys.Length) return [];
            var list = new List<int>(s.Count);
            for (int i = 0; i < s.Count; i++)
                if (Resolve(r, blocks, r.U64(s.Base + 8 * i)) is { } e && entityAt.TryGetValue(e, out int index)) list.Add(index);
            return [.. list];
        }

        foreach (int o in Objects(r, blocks, ArchetypeStruct, archSize))
        {
            var entities = Pointers(o + aEntities);
            int[] Attached(uint[] local) => [.. local.Where(i => i < entities.Length).Select(i => entities[i])];
            var rooms = new List<InteriorRoom>();
            if (aRooms is { } ro && room is { Size: > 0 } && Span(o + ro) is { } rs)
                for (int k = 0; k < Math.Min(rs.Count, 4096); k++)
                {
                    int b = rs.Base + k * room.Size;
                    if (b + room.Size > r.Sys.Length) break;
                    rooms.Add(new InteriorRoom(At(room, NameMember, b, r.U32), At(room, MinMember, b, V3), At(room, MaxMember, b, V3),
                        At(room, 0xa261e0a9, b, r.U32), At(room, 0xc208509c, b, r.U32), At(room, 0x67d26872, b, r.U32), (int)At(room, 0x8264e631, b, r.U32),
                        room.OffsetOf(AttachedMember) is { } att ? Attached(U32s(b + att)) : []));
                }
            var portals = new List<InteriorPortal>();
            if (aPortals is { } po && portal is { Size: > 0 } && Span(o + po) is { } ps)
                for (int k = 0; k < Math.Min(ps.Count, 8192); k++)
                {
                    int b = ps.Base + k * portal.Size;
                    if (b + portal.Size > r.Sys.Length) break;
                    Vector3[] corners = portal.OffsetOf(0x4f42aeb3) is { } c && Span(b + c) is { } cs && cs.Base + 16L * cs.Count <= r.Sys.Length
                        ? [.. Enumerable.Range(0, Math.Min(cs.Count, 64)).Select(i => V3(cs.Base + 16 * i))] : [];
                    portals.Add(new InteriorPortal(At(portal, 0xf470d2fd, b, r.U32), At(portal, 0x9b649621, b, r.U32), At(portal, 0x67d26872, b, r.U32),
                        At(portal, 0xd9394f28, b, r.U32), corners, portal.OffsetOf(AttachedMember) is { } att ? Attached(U32s(b + att)) : []));
                }
            var sets = new List<InteriorEntitySet>();
            int setSize = set?.Size ?? 0x28;
            if (Span(o + aSets) is { } ss)
                for (int k = 0; k < Math.Min(ss.Count, 1000); k++)
                {
                    int b = ss.Base + k * setSize;
                    if (b + setSize > r.Sys.Length) break;
                    sets.Add(new InteriorEntitySet(r.U32(b + (set?.OffsetOf(NameMember) ?? 0)), Pointers(b + (set?.OffsetOf(EntitiesMember) ?? 0x18)),
                        set?.OffsetOf(0xddfc2211) is { } loc ? U32s(b + loc) : []));
                }
            result.Add(new InteriorLayout(r.U32(o + aName), aFlags is { } f ? r.U32(o + f) : 0, V3(o + aMin), V3(o + aMax), entities, rooms, portals, sets));
        }
        return result;
    }

    private static T At<T>(SchemaStruct s, uint member, int at, Func<int, T> read) where T : struct =>
        s.OffsetOf(member) is { } o ? read(at + o) : default;

    private static int? Resolve(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, ulong v)
    {
        int index = (int)(v & 0xffff) - 1;
        long offset = (long)(v >> 20);
        if (index >= 0 && index < blocks.Count && offset < blocks[index].Size && r.SysOff(blocks[index].Ptr) is { } at) return at + (int)offset;
        return r.SysOff(v);
    }

    private static IEnumerable<int> Objects(RageResource r, List<(uint Hash, uint Size, ulong Ptr)> blocks, uint hash, int size)
    {
        foreach (var b in blocks)
        {
            if (b.Hash != hash || r.SysOff(b.Ptr) is not { } at || size <= 0 || b.Size % size != 0 || at + (long)b.Size > r.Sys.Length) continue;
            for (int o = at; o + size <= at + b.Size; o += size)
                yield return o;
        }
    }
}
