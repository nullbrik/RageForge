/* RAGEFORGE - Meta Reader */

using RageForge.Gta6.Carve;

namespace RageForge.Gta6.World;

public sealed class MetaReader
{
    private readonly Dictionary<uint, SchemaStruct> _structs;

    public MetaReader(RageResource r)
    {
        Resource = r;
        Blocks = MapPlacement.Blocks(r);
        _structs = PlacementSchema.Structs(r).GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First());
    }

    public RageResource Resource { get; }

    public List<(uint Hash, uint Size, ulong Ptr)> Blocks { get; }

    public SchemaStruct? Struct(uint name) => _structs.GetValueOrDefault(name);

    public bool Has(uint name) => Blocks.Exists(b => b.Hash == name);

    public IEnumerable<int> Objects(uint name) => Objects(name, name);

    public IEnumerable<int> Objects(uint name, uint block)
    {
        if (Struct(name) is not { Size: > 0 } def) yield break;
        foreach (var b in Blocks)
        {
            if (b.Hash != block || Resource.SysOff(b.Ptr) is not { } at || b.Size % def.Size != 0 || at + (long)b.Size > Resource.Sys.Length) continue;
            for (int o = at; o + def.Size <= at + b.Size; o += def.Size)
                yield return o;
        }
    }

    public int? Target(ulong v)
    {
        if (Resource.SysOff(v) is { } direct) return direct;
        int index = (int)(v & 0xffff) - 1;
        long offset = (long)(v >> 20);
        if (index < 0 || index >= Blocks.Count || offset >= Blocks[index].Size || Resource.SysOff(Blocks[index].Ptr) is not { } at) return null;
        return at + (int)offset;
    }

    public (uint Struct, int Offset)? TypedTarget(ulong v)
    {
        int index = (int)(v & 0xffff) - 1;
        long offset = (long)(v >> 20);
        if (index >= 0 && index < Blocks.Count && offset < Blocks[index].Size && Resource.SysOff(Blocks[index].Ptr) is { } at) return (Blocks[index].Hash, at + (int)offset);
        return Resource.SysOff(v) is { } direct ? (0u, direct) : null;
    }

    public IEnumerable<SchemaStruct> Structs => _structs.Values;

    public (uint Struct, int Offset)? RootBlock()
    {
        var referenced = _structs.Values.SelectMany(s => s.Members).Select(m => m.Reference).ToHashSet();
        (uint, int)? fallback = null;
        foreach (var b in Blocks)
        {
            if (!_structs.ContainsKey(b.Hash) || Resource.SysOff(b.Ptr) is not { } at) continue;
            fallback ??= (b.Hash, at);
            if (!referenced.Contains(b.Hash)) return (b.Hash, at);
        }
        return fallback;
    }

    public int Count(uint name) => Struct(name) is { Size: > 0 } def
        ? Blocks.Where(b => b.Hash == name && Resource.SysOff(b.Ptr) is not null).Sum(b => (int)Math.Min(b.Size / (uint)def.Size, int.MaxValue))
        : 0;

    public static SchemaMember? Member(SchemaStruct def, uint name)
    {
        foreach (var m in def.Members)
            if (m.Name == name) return m;
        return null;
    }

    public uint? U32(uint structName, int obj, uint member) =>
        Struct(structName) is { } def && Member(def, member) is { } m ? Resource.U32(obj + m.Offset) : null;

    public ulong? U64(uint structName, int obj, uint member) =>
        Struct(structName) is { } def && Member(def, member) is { } m ? Resource.U64(obj + m.Offset) : null;

    public IEnumerable<(int Offset, SchemaStruct Entry)> Map(uint structName, int obj, uint member)
    {
        if (Struct(structName) is not { } def || Member(def, member) is not { } m || (m.Type & 0xff) != 0x71) yield break;
        int p = obj + m.Offset;
        int count = Resource.U16(p + 16);
        if (count is <= 0 or > 100_000 || TypedTarget(Resource.U64(p + 8)) is not var (entryName, at) || Struct(entryName) is not { Size: > 0 } entry) yield break;
        for (int k = 0; k < count && at + (long)(k + 1) * entry.Size <= Resource.Sys.Length; k++)
            yield return (at + k * entry.Size, entry);
    }

    public IEnumerable<uint> U32Array(SchemaStruct def, int obj, uint member)
    {
        if (Member(def, member) is not { } m || (m.Type & 0xff) != 0x5c) yield break;
        int p = obj + m.Offset;
        int count = (int)Resource.U32(p);
        if (count is <= 0 or > 100_000 || Target(Resource.U64(p + 8)) is not { } at || at + 4L * count > Resource.Sys.Length) yield break;
        for (int k = 0; k < count; k++) yield return Resource.U32(at + 4 * k);
    }

    public IEnumerable<(int Offset, SchemaMember Element)> Array(uint structName, int obj, uint member)
    {
        if (Struct(structName) is not { } def || Member(def, member) is not { } m) yield break;
        int index = (int)(m.Type >> 16);
        if (index < 0 || index >= def.Members.Count) yield break;
        var element = def.Members[index];
        int size = ElementSize(element);
        if (size <= 0) yield break;
        int p = obj + m.Offset;
        (ulong pointer, int count) = (m.Type & 0xff) switch
        {
            0x5c => (Resource.U64(p + 8), (int)Resource.U32(p)),
            0x52 => (Resource.U64(p), (int)Resource.U16(p + 8)),
            _ => (0UL, 0),
        };
        if (count <= 0 || count > 100_000 || Target(pointer) is not { } at || at + (long)count * size > Resource.Sys.Length) yield break;
        for (int k = 0; k < count; k++)
            yield return (at + k * size, element);
    }

    private int ElementSize(SchemaMember element) => (element.Type & 0xff) switch
    {
        0x01 or 0x10 or 0x11 or 0x60 => 1,
        0x12 or 0x13 or 0x20 or 0x61 => 2,
        0x14 or 0x15 or 0x4a or 0x21 or 0x62 => 4,
        0x08 or 0x4f or 0x07 or 0x4d or 0x16 or 0x17 or 0x30 or 0x42 => 8,
        0x32 => 12,
        0x31 or 0x33 or 0x34 or 0x44 or 0x52 => 16,
        0x05 => Struct(element.Reference)?.Size ?? 0,
        _ => 0,
    };
}
