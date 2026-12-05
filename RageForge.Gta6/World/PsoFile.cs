/* RAGEFORGE - PSO File */

using System.Buffers.Binary;

namespace RageForge.Gta6.World;

public sealed class PsoFile
{
    private static readonly uint Instances = BinaryPrimitives.ReadUInt32BigEndian("PSIN"u8);
    private static readonly uint Schema = BinaryPrimitives.ReadUInt32BigEndian("LSCH"u8);
    private static readonly uint EnumTables = BinaryPrimitives.ReadUInt32BigEndian("LENM"u8);
    private static readonly uint ResourceHeader = BinaryPrimitives.ReadUInt32BigEndian("LRSC"u8);
    private const int EnumHeaderSize = 24;
    private const int EnumValueSize = 16;
    private const int StructEntrySize = 32;
    private const int MemberSize = 16;
    private const int BlockEntrySize = 16;

    public required byte[] Data { get; init; }
    public required IReadOnlyList<(uint Hash, int Size, int Offset)> Blocks { get; init; }
    public required IReadOnlyDictionary<uint, SchemaStruct> Structs { get; init; }
    public IReadOnlyDictionary<uint, ulong> StructHashes64 { get; init; } = new Dictionary<uint, ulong>();
    public IReadOnlyDictionary<uint, PsoEnum> Enums { get; init; } = new Dictionary<uint, PsoEnum>();
    public int? RootBlock { get; init; }

    public static bool IsPso(ReadOnlySpan<byte> data) => data.Length >= 8 && data[..4].SequenceEqual("PSIN"u8);

    public static PsoFile? Parse(byte[] data)
    {
        int? psin = null, psinLength = null, lsch = null, lschLength = null, lenm = null, lenmLength = null, lrsc = null, lrscLength = null;
        for (int o = 0; o + 8 <= data.Length;)
        {
            uint magic = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(o));
            int size = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(o + 4));
            if (size < 8 || o + (long)size > data.Length) break;
            if (magic == Instances) (psin, psinLength) = (o, size);
            else if (magic == Schema) (lsch, lschLength) = (o + 8, size - 8);
            else if (magic == EnumTables) (lenm, lenmLength) = (o + 8, size - 8);
            else if (magic == ResourceHeader) (lrsc, lrscLength) = (o + 8, size - 8);
            o += size;
        }
        if (psin is not { } pi || psinLength is not { } pl || lsch is not { } si || lschLength is not { } sl) return null;

        var structs = new Dictionary<uint, SchemaStruct>();
        var hashes64 = new Dictionary<uint, ulong>();
        var s = data.AsSpan(si, sl);
        var entries = new List<(ulong Hash, int Size, int Members)>();
        int k = 0;
        while (k + StructEntrySize <= s.Length && IsFiller(s.Slice(k + 16, 8)))
        {
            entries.Add((BinaryPrimitives.ReadUInt64LittleEndian(s[k..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(s[(k + 24)..]), BinaryPrimitives.ReadUInt16LittleEndian(s[(k + 30)..])));
            k += StructEntrySize;
        }
        foreach (var (hash, size, count) in entries)
        {
            var members = new List<SchemaMember>(count);
            for (int i = 0; i < count && k + MemberSize <= s.Length; i++, k += MemberSize)
                members.Add(new SchemaMember(BinaryPrimitives.ReadUInt32LittleEndian(s[k..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(s[(k + 4)..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(s[(k + 8)..]), BinaryPrimitives.ReadUInt32LittleEndian(s[(k + 12)..])));
            structs.TryAdd((uint)hash, new SchemaStruct((uint)hash, size, members));
            hashes64.TryAdd((uint)hash, hash);
        }

        var sys = data.AsSpan(pi, pl);
        var table = new List<(uint Hash, int Size)>();
        int t = 8;
        while (t + BlockEntrySize <= sys.Length && IsFiller(sys.Slice(t + 8, 8)))
        {
            table.Add((BinaryPrimitives.ReadUInt32LittleEndian(sys[t..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(sys[(t + 4)..])));
            t += BlockEntrySize;
        }
        var blocks = new List<(uint, int, int)>(table.Count);
        foreach (var (hash, size) in table)
        {
            t = (t + 15) & ~15;
            if (size < 0)
            {
                blocks.Add((hash, size, -1));
                break;
            }
            blocks.Add((hash, size, t + (long)size <= sys.Length ? pi + t : -1));
            t += size;
        }
        var enums = lenm is { } ei && lenmLength is { } el ? ParseEnums(data.AsSpan(ei, el)) : new Dictionary<uint, PsoEnum>();
        int? root = null;
        if (lrsc is { } ri && lrscLength is { } rl && rl >= 0x14 && data.AsSpan(ri, 5).SequenceEqual("0DRPz"u8))
        {
            int b = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(ri + 0x10));
            if (b >= 1 && b <= blocks.Count) root = b;
        }
        return new PsoFile { Data = data, Blocks = blocks, Structs = structs, StructHashes64 = hashes64, Enums = enums, RootBlock = root };
    }

    public static Dictionary<uint, PsoEnum> ParseEnums(ReadOnlySpan<byte> e)
    {
        var headers = new List<(ulong Hash, int Count)>();
        int k = 0;
        while (k + EnumHeaderSize <= e.Length && IsFill(e.Slice(k + 8, 8), 0xee))
        {
            headers.Add((BinaryPrimitives.ReadUInt64LittleEndian(e[k..]), (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(e[(k + 16)..]), int.MaxValue)));
            k += EnumHeaderSize;
        }
        var result = new Dictionary<uint, PsoEnum>(headers.Count);
        foreach (var (hash, count) in headers)
        {
            var values = new List<PsoEnumValue>(Math.Min(count, Math.Max(0, (e.Length - k) / EnumValueSize)));
            for (int i = 0; i < count && k + EnumValueSize <= e.Length; i++, k += EnumValueSize)
                values.Add(new PsoEnumValue(BinaryPrimitives.ReadInt64LittleEndian(e[k..]), BinaryPrimitives.ReadUInt32LittleEndian(e[(k + 8)..])));
            result[(uint)hash] = new PsoEnum(hash, values);
        }
        return result;
    }

    private static bool IsFill(ReadOnlySpan<byte> bytes, byte fill)
    {
        foreach (byte b in bytes)
            if (b != fill) return false;
        return true;
    }

    private static bool IsFiller(ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
            if (b != 0xaa) return false;
        return true;
    }

    public int? Resolve(ulong reference)
    {
        int index = (int)(reference & 0xfffff) - 1;
        long offset = (long)(reference >> 20 & 0xfffff);
        if (index < 0 || index >= Blocks.Count || Blocks[index].Offset < 0 || offset >= Blocks[index].Size) return null;
        return Blocks[index].Offset + (int)offset;
    }

    public (uint Struct, int Offset)? Locate(ulong reference)
    {
        int index = (int)(reference & 0xfff) - 1;
        long offset = (long)(reference >> 20);
        if (index < 0 || index >= Blocks.Count || Blocks[index].Offset < 0 || offset >= Blocks[index].Size) return null;
        return (Blocks[index].Hash, Blocks[index].Offset + (int)offset);
    }

    public IEnumerable<int> Objects(uint hash)
    {
        if (!Structs.TryGetValue(hash, out var def) || def.Size <= 0) yield break;
        foreach (var (h, size, offset) in Blocks)
        {
            if (h != hash || offset < 0) continue;
            for (int o = offset; o + def.Size <= offset + size; o += def.Size)
                yield return o;
        }
    }

    public uint U32(int o) => o >= 0 && o + 4 <= Data.Length ? BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(o)) : 0;
    public ushort U16(int o) => o >= 0 && o + 2 <= Data.Length ? BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(o)) : (ushort)0;
    public ulong U64(int o) => o >= 0 && o + 8 <= Data.Length ? BinaryPrimitives.ReadUInt64LittleEndian(Data.AsSpan(o)) : 0;
    public float F32(int o) => BitConverter.UInt32BitsToSingle(U32(o));
}

public readonly record struct PsoEnumValue(long Value, uint Name);

public sealed record PsoEnum(ulong Hash64, IReadOnlyList<PsoEnumValue> Values)
{
    public uint Hash => (uint)Hash64;
}
