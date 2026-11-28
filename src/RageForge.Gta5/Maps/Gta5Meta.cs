/* RAGEFORGE - GTA V Meta */

using System.Buffers.Binary;
using RageForge.Gta5.Resources;

namespace RageForge.Gta5.Maps;

public sealed record Gta5MetaBlock(uint Name, byte[] Data);

public readonly record struct Gta5MetaRef(int Block, int Offset);

public sealed class Gta5Meta
{
    public const uint Magic = 0x50524430;
    public const uint PointerType = 0x7;
    public const uint HashType = 0x4A;
    private const int MaxBlocks = 0x1000;

    private Gta5Meta(IReadOnlyList<Gta5MetaBlock> blocks, int rootBlock)
    {
        Blocks = blocks;
        RootBlock = rootBlock;
    }

    public IReadOnlyList<Gta5MetaBlock> Blocks { get; }
    public int RootBlock { get; }

    public static Gta5Meta Read(Rsc7Resource r)
    {
        ulong root = Rsc7Resource.SystemBase;
        if (r.U32(root + 0x10) != Magic)
            throw new InvalidDataException("not a meta resource.");
        int rootBlock = (int)r.U32(root + 0x1C);
        ulong list = r.U64(root + 0x30);
        int count = r.U16(root + 0x4C);
        if (count > MaxBlocks)
            throw new InvalidDataException($"meta claims {count} data blocks.");
        var blocks = new Gta5MetaBlock[count];
        for (int i = 0; i < count; i++)
        {
            ulong entry = list + (ulong)i * 16;
            uint name = r.U32(entry);
            int length = (int)r.U32(entry + 4);
            ulong data = r.U64(entry + 8);
            blocks[i] = new Gta5MetaBlock(name, length > 0 && data != 0 ? r.Span(data, length).ToArray() : []);
        }
        return new Gta5Meta(blocks, rootBlock);
    }

    public Gta5MetaRef? Find(uint name)
    {
        for (int i = 0; i < Blocks.Count; i++)
            if (Blocks[i].Name == name && Blocks[i].Data.Length > 0)
                return new Gta5MetaRef(i, 0);
        return null;
    }

    public ReadOnlySpan<byte> Span(Gta5MetaRef at, int length)
    {
        var data = Blocks[at.Block].Data;
        if (at.Offset < 0 || at.Offset + length > data.Length)
            throw new InvalidDataException($"meta item at block {at.Block}+0x{at.Offset:x} overruns its block.");
        return data.AsSpan(at.Offset, length);
    }

    public uint BlockName(Gta5MetaRef at) => Blocks[at.Block].Name;

    public static (int Block, int Offset, int Count) Array(ReadOnlySpan<byte> field)
    {
        ulong pointer = BinaryPrimitives.ReadUInt64LittleEndian(field);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(field[8..]);
        return ((int)(pointer & 0xFFF) - 1, (int)((pointer >> 12) & 0xFFFFF), count);
    }

    public List<Gta5MetaRef> Pointers(ReadOnlySpan<byte> field)
    {
        var (block, offset, count) = Array(field);
        var result = new List<Gta5MetaRef>(count);
        if (count == 0 || block < 0 || block >= Blocks.Count || Blocks[block].Name != PointerType)
            return result;
        var data = Blocks[block].Data;
        for (int i = 0; i < count; i++)
        {
            int at = offset + i * 8;
            if (at + 8 > data.Length) break;
            ulong p = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(at));
            int target = (int)(p & 0xFFF) - 1;
            if (target >= 0 && target < Blocks.Count)
                result.Add(new Gta5MetaRef(target, (int)((p >> 12) & 0xFFFFF)));
        }
        return result;
    }

    public List<Gta5MetaRef> Structures(ReadOnlySpan<byte> field, uint name, int size)
    {
        var (block, offset, count) = Array(field);
        var result = new List<Gta5MetaRef>(count);
        if (count == 0 || block < 0 || block >= Blocks.Count || Blocks[block].Name != name)
            return result;
        int index = offset / size;
        while (result.Count < count && block < Blocks.Count && Blocks[block].Name == name)
        {
            int available = Blocks[block].Data.Length / size;
            for (; index < available && result.Count < count; index++)
                result.Add(new Gta5MetaRef(block, index * size));
            block++;
            index = 0;
        }
        return result;
    }

    public List<Gta5MetaRef> Items(ReadOnlySpan<byte> field, int size)
    {
        var (block, offset, count) = Array(field);
        var result = new List<Gta5MetaRef>(count);
        if (count == 0 || block < 0 || block >= Blocks.Count)
            return result;
        uint name = Blocks[block].Name;
        int index = offset / size;
        while (result.Count < count && block < Blocks.Count && Blocks[block].Name == name)
        {
            int available = Blocks[block].Data.Length / size;
            for (; index < available && result.Count < count; index++)
                result.Add(new Gta5MetaRef(block, index * size));
            block++;
            index = 0;
        }
        return result;
    }

    public uint[] Hashes(ReadOnlySpan<byte> field)
    {
        var refs = Structures(field, HashType, 4);
        var hashes = new uint[refs.Count];
        for (int i = 0; i < refs.Count; i++)
            hashes[i] = BinaryPrimitives.ReadUInt32LittleEndian(Span(refs[i], 4));
        return hashes;
    }
}
