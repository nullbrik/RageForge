/* RAGEFORGE - Meta Document */

using System.Buffers.Binary;

namespace RageForge.Rage.Meta;

public readonly record struct MetaMember(uint Name, int Offset, uint Type, uint Reference);

public sealed record MetaStruct(uint Name, int Size, IReadOnlyList<MetaMember> Members)
{
    public int? OffsetOf(uint member)
    {
        foreach (var m in Members)
            if (m.Name == member)
                return m.Offset;
        return null;
    }
}

public readonly record struct MetaBlock(uint Struct, ReadOnlyMemory<byte> Data);

public readonly record struct MetaRef(int Block, int Offset);

public interface IMetaDocument
{
    IReadOnlyList<MetaBlock> Blocks { get; }
    MetaStruct? Struct(uint name);
    MetaRef? Resolve(ulong reference);
}

public interface IMetaXmlReader
{
    bool Accepts(ReadOnlySpan<byte> data);
    string ToXml(ReadOnlySpan<byte> data);
}

public static class MetaDocuments
{
    public static ReadOnlySpan<byte> Span(this IMetaDocument document, MetaRef at, int length)
    {
        if (at.Block < 0 || at.Block >= document.Blocks.Count)
            throw new InvalidDataException($"meta block {at.Block} does not exist.");
        var data = document.Blocks[at.Block].Data.Span;
        if (at.Offset < 0 || length < 0 || (long)at.Offset + length > data.Length)
            throw new InvalidDataException($"meta item at block {at.Block}+0x{at.Offset:x} overruns its block.");
        return data.Slice(at.Offset, length);
    }

    public static uint U32(this IMetaDocument document, MetaRef at, int field) =>
        BinaryPrimitives.ReadUInt32LittleEndian(document.Span(at, field + 4)[field..]);

    public static float F32(this IMetaDocument document, MetaRef at, int field) =>
        BinaryPrimitives.ReadSingleLittleEndian(document.Span(at, field + 4)[field..]);

    public static IEnumerable<MetaRef> Objects(this IMetaDocument document, uint structName, int? size = null)
    {
        int stride = size ?? document.Struct(structName)?.Size ?? 0;
        if (stride <= 0)
            yield break;
        for (int b = 0; b < document.Blocks.Count; b++)
        {
            var block = document.Blocks[b];
            if (block.Struct != structName)
                continue;
            for (int o = 0; o + stride <= block.Data.Length; o += stride)
                yield return new MetaRef(b, o);
        }
    }
}
