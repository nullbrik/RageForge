/* RAGEFORGE - GTA VI Meta Adapter */

using RageForge.Gta6.Names;
using RageForge.Gta6.Text;
using RageForge.Gta6.World;
using RageForge.Rage.Meta;
using RageForge.Rage.Names;

namespace RageForge.Gta6.Adapters;

public sealed class Gta6ResourceMeta : IMetaDocument
{
    private readonly int[] _starts;

    public Gta6ResourceMeta(MetaReader reader)
    {
        Inner = reader;
        var sys = reader.Resource.Sys;
        var blocks = new List<MetaBlock>(reader.Blocks.Count);
        _starts = new int[reader.Blocks.Count];
        for (int i = 0; i < reader.Blocks.Count; i++)
        {
            var (hash, size, ptr) = reader.Blocks[i];
            bool valid = reader.Resource.SysOff(ptr) is { } at && at + (long)size <= sys.Length;
            _starts[i] = valid ? reader.Resource.SysOff(ptr)!.Value : -1;
            blocks.Add(new MetaBlock(hash, valid ? sys.AsMemory(_starts[i], (int)size) : ReadOnlyMemory<byte>.Empty));
        }
        Blocks = blocks;
    }

    public MetaReader Inner { get; }
    public IReadOnlyList<MetaBlock> Blocks { get; }

    public MetaStruct? Struct(uint name) => Inner.Struct(name) is { } s ? Gta6MetaAdapter.ToStruct(s) : null;

    public MetaRef? Resolve(ulong reference) =>
        Inner.TypedTarget(reference) is { } target ? Gta6MetaAdapter.Locate(Blocks, _starts, target.Struct, target.Offset) : null;
}

public sealed class Gta6PsoDocument : IMetaDocument
{
    private readonly int[] _starts;

    public Gta6PsoDocument(PsoFile pso)
    {
        Inner = pso;
        _starts = pso.Blocks.Select(b => b.Offset >= 0 && b.Offset + (long)b.Size <= pso.Data.Length ? b.Offset : -1).ToArray();
        Blocks = pso.Blocks.Select((b, i) => new MetaBlock(b.Hash, _starts[i] >= 0 ? pso.Data.AsMemory(b.Offset, b.Size) : ReadOnlyMemory<byte>.Empty)).ToList();
    }

    public PsoFile Inner { get; }
    public IReadOnlyList<MetaBlock> Blocks { get; }

    public MetaStruct? Struct(uint name) => Inner.Structs.TryGetValue(name, out var s) ? Gta6MetaAdapter.ToStruct(s) : null;

    public MetaRef? Resolve(ulong reference) =>
        Inner.Locate(reference) is { } target ? Gta6MetaAdapter.Locate(Blocks, _starts, target.Struct, target.Offset) : null;
}

public sealed class Gta6RbfReader : IMetaXmlReader
{
    public bool Accepts(ReadOnlySpan<byte> data) => RbfDocument.Is(data);

    public string ToXml(ReadOnlySpan<byte> data) => RbfDocument.ToXml(data);
}

public sealed class Gta6Names(NameDictionary dictionary) : INameDictionary
{
    public NameDictionary Inner { get; } = dictionary;

    public string? Lookup(uint hash) => Inner.Lookup(hash);
}

public static class Gta6MetaAdapter
{
    public static MetaStruct ToStruct(SchemaStruct s) =>
        new(s.Name, s.Size, s.Members.Select(m => new MetaMember(m.Name, m.Offset, m.Type, m.Reference)).ToList());

    internal static MetaRef? Locate(IReadOnlyList<MetaBlock> blocks, int[] starts, uint structName, int offset)
    {
        for (int b = 0; b < blocks.Count; b++)
            if (starts[b] >= 0 && (structName == 0 || blocks[b].Struct == structName) && offset >= starts[b] && offset < starts[b] + blocks[b].Data.Length)
                return new MetaRef(b, offset - starts[b]);
        return null;
    }
}
