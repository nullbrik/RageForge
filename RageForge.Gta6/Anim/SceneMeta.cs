/* RAGEFORGE - Scene Meta */

using System.Numerics;
using System.Text;
using RageForge.Gta6.Carve;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Anim;

public sealed class SceneMeta
{
    public const uint EntryKey = 0x6098a50e;
    public const uint EntryItem = 0x063fa3f2;
    public const uint SwissControl = 0xb8794c89;
    public const uint SwissSlots = 0x93c495af;

    public SceneMeta(RageResource r)
    {
        Resource = r;
        Reader = new MetaReader(r);
    }

    public RageResource Resource { get; }
    public MetaReader Reader { get; }
    public byte[] Sys => Resource.Sys;

    public static bool IsMeta(RageResource r) => r.Sys.Length >= 0x50 && r.Sys.AsSpan(0x10, 4).SequenceEqual("0DRP"u8);

    public static uint? RootHash(RageResource r)
    {
        if (!IsMeta(r) || r.SysOff(r.U64(0x38)) is not { } table) return null;
        int n = r.U16(0x4c);
        int root = (int)r.U32(0x20);
        int index = root >= 1 && root <= n ? root - 1 : 0;
        long at = table + 16L * index;
        return at + 4 <= r.Sys.Length ? r.U32((int)at) : null;
    }

    public (uint Hash, int Offset)? RootBlock()
    {
        int root = (int)Resource.U32(0x20);
        var blocks = Reader.Blocks;
        if (root < 1 || root > blocks.Count || Resource.SysOff(blocks[root - 1].Ptr) is not { } at) return null;
        return (blocks[root - 1].Hash, at);
    }

    public int? FirstBlock(uint hash)
    {
        foreach (var b in Reader.Blocks)
            if (b.Hash == hash && Resource.SysOff(b.Ptr) is { } at) return at;
        return null;
    }

    public IEnumerable<(int Offset, uint Size)> BlocksOf(uint hash)
    {
        foreach (var b in Reader.Blocks)
            if (b.Hash == hash && Resource.SysOff(b.Ptr) is { } at && at + (long)b.Size <= Sys.Length) yield return (at, b.Size);
    }

    public SchemaMember? Member(uint structName, uint member) =>
        Reader.Struct(structName) is { } def ? MetaReader.Member(def, member) : null;

    public int? Offset(uint structName, uint member) => Member(structName, member)?.Offset;

    public int Size(uint structName) => Reader.Struct(structName)?.Size ?? 0;

    public (uint Struct, int Offset)? Pointer(int at) => Reader.TypedTarget(Resource.U64(at));

    public float? F32(uint structName, int obj, uint member) => Offset(structName, member) is { } o ? Resource.F32(obj + o) : null;

    public uint? U32(uint structName, int obj, uint member) => Offset(structName, member) is { } o ? Resource.U32(obj + o) : null;

    public ulong? U64(uint structName, int obj, uint member) => Offset(structName, member) is { } o ? Resource.U64(obj + o) : null;

    public bool? Bool(uint structName, int obj, uint member) => Offset(structName, member) is { } o && obj + o < Sys.Length ? Sys[obj + o] != 0 : null;

    public Vector3? Vec3(uint structName, int obj, uint member) => Offset(structName, member) is { } o ? ReadVec3(obj + o) : null;

    public Vector3 ReadVec3(int at) => new(Resource.F32(at), Resource.F32(at + 4), Resource.F32(at + 8));

    public string? Text(uint structName, int obj, uint member)
    {
        if (Member(structName, member) is not { } m) return null;
        int p = obj + m.Offset;
        if (p + 16 <= Sys.Length && (Sys[p + 15] & 0x80) != 0)
        {
            int n = Sys[p + 15] & 0x7f;
            return n is > 0 and <= 15 ? Encoding.UTF8.GetString(Sys, p, n) : null;
        }
        if (Reader.Target(Resource.U64(p)) is not { } at) return null;
        int max = (m.Type & 0xff) == 0x44 ? Resource.U16(p + 8) : 4096;
        int end = at;
        while (end < Sys.Length && end - at < Math.Min(max, 4096) && Sys[end] != 0) end++;
        return end > at ? Encoding.UTF8.GetString(Sys, at, end - at) : null;
    }

    public IEnumerable<(uint Key, uint Struct, int Offset)> MapEntries()
    {
        var entries = new Dictionary<uint, (int Key, uint ItemType, int Item, uint Reference)>();
        foreach (var def in Reader.Structs)
            if (MetaReader.Member(def, EntryKey) is { } k && (k.Type & 0xff) == 0x4a && MetaReader.Member(def, EntryItem) is { } i && (i.Type & 0xff) is 0x05 or 0x07)
                entries[def.Name] = (k.Offset, i.Type & 0xff, i.Offset, i.Reference);
        var found = new SortedSet<(uint, uint, int)>();
        void Take(int o, (int Key, uint ItemType, int Item, uint Reference) e)
        {
            uint key = Resource.U32(o + e.Key);
            if (key == 0) return;
            if (e.ItemType == 0x05) found.Add((key, e.Reference, o + e.Item));
            else if (Pointer(o + e.Item) is var (h, p)) found.Add((key, h != 0 ? h : e.Reference, p));
        }
        foreach (var (name, e) in entries)
            foreach (int o in Reader.Objects(name))
                Take(o, e);
        foreach (var def in Reader.Structs)
            foreach (var a in def.Members.Where(x => (x.Type & 0xff) == 0x50))
            {
                int index = (int)(a.Type >> 16);
                if (index < 0 || index >= def.Members.Count) continue;
                var element = def.Members[index];
                int size = Size(element.Reference);
                if ((element.Type & 0xff) != 0x05 || !entries.TryGetValue(element.Reference, out var e) || size <= 0) continue;
                foreach (int o in Reader.Objects(def.Name))
                    for (int k = 0; k < a.Reference && k < 4096; k++)
                        Take(o + a.Offset + k * size, e);
            }
        return found;
    }

    public List<(uint Key, uint Struct, int Offset)> SwissMap(int at)
    {
        var result = new List<(uint, uint, int)>();
        if (at + 16 > Sys.Length) return result;
        int groups = Math.Clamp((int)Resource.U32(at), 1, 4096);
        if (Pointer(at + 8) is not var (groupName, groupBase) || Reader.Struct(groupName) is not { Size: > 0 } group) return result;
        if (MetaReader.Member(group, SwissControl) is not { } control || MetaReader.Member(group, SwissSlots) is not { } slots) return result;
        int elementIndex = (int)(slots.Type >> 16);
        if (elementIndex < 0 || elementIndex >= group.Members.Count || Reader.Struct(group.Members[elementIndex].Reference) is not { Size: > 0 } slot) return result;
        int keyAt = MetaReader.Member(slot, EntryKey)?.Offset ?? 0;
        int itemAt = MetaReader.Member(slot, EntryItem)?.Offset ?? 8;
        int perGroup = (int)Math.Min(slots.Reference, 64);
        for (int g = 0; g < groups; g++)
        {
            int go = groupBase + g * group.Size;
            if (go + group.Size > Sys.Length) break;
            for (int s = 0; s < perGroup; s++)
            {
                if (Sys[go + control.Offset + s] >= 0x80) continue;
                int so = go + slots.Offset + s * slot.Size;
                if (so + itemAt + 8 > Sys.Length) continue;
                if (Pointer(so + itemAt) is var (h, p)) result.Add((Resource.U32(so + keyAt), h, p));
            }
        }
        return result;
    }

    public int SwissCount(int at)
    {
        if (at + 16 > Sys.Length) return 0;
        int count = (int)Resource.U32(at + 4);
        if (count is > 0 and < 100_000) return count;
        int groups = Math.Clamp((int)Resource.U32(at), 1, 4096);
        if (Pointer(at + 8) is not var (groupName, groupBase) || Reader.Struct(groupName) is not { Size: > 0 } group || MetaReader.Member(group, SwissControl) is not { } control) return 0;
        int total = 0, perGroup = (int)Math.Min(control.Reference, 64);
        for (int g = 0; g < groups; g++)
        {
            int go = groupBase + g * group.Size;
            if (go + group.Size > Sys.Length) break;
            for (int s = 0; s < perGroup; s++)
                if (Sys[go + control.Offset + s] < 0x80) total++;
        }
        return total;
    }

    public (int Count, int Offset)? PointerArray(uint listStruct, int list)
    {
        if (Reader.Struct(listStruct) is not { } def) return null;
        var m = def.Members.FirstOrDefault(x => (x.Type & 0xff) is 0x5c or 0x52);
        if ((m.Type & 0xff) is not (0x5c or 0x52)) return null;
        int p = list + m.Offset;
        (int count, ulong pointer) = (m.Type & 0xff) == 0x5c ? ((int)Resource.U32(p), Resource.U64(p + 8)) : (Resource.U16(p + 8), Resource.U64(p));
        if (count is <= 0 or > 100_000 || Reader.TypedTarget(pointer) is not var (_, at)) return null;
        return (count, at);
    }

    public string Hex(uint h) => h.ToString("x8");
}
