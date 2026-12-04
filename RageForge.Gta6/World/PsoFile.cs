/* RAGEFORGE - PSO File */

using System.Buffers.Binary;

namespace RageForge.Gta6.World;

public sealed class PsoFile
{
    private static readonly uint Instances = BinaryPrimitives.ReadUInt32BigEndian("PSIN"u8);
    private static readonly uint Schema = BinaryPrimitives.ReadUInt32BigEndian("LSCH"u8);
    private const int StructEntrySize = 32;
    private const int MemberSize = 16;
    private const int BlockEntrySize = 16;

    public required byte[] Data { get; init; }
    public required IReadOnlyList<(uint Hash, int Size, int Offset)> Blocks { get; init; }
    public required IReadOnlyDictionary<uint, SchemaStruct> Structs { get; init; }

    public static bool IsPso(ReadOnlySpan<byte> data) => data.Length >= 8 && data[..4].SequenceEqual("PSIN"u8);

    public static PsoFile? Parse(byte[] data)
    {
        int? psin = null, psinLength = null, lsch = null, lschLength = null;
        for (int o = 0; o + 8 <= data.Length;)
        {
            uint magic = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(o));
            int size = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(o + 4));
            if (size < 8 || o + (long)size > data.Length) break;
            if (magic == Instances) (psin, psinLength) = (o, size);
            else if (magic == Schema) (lsch, lschLength) = (o + 8, size - 8);
            o += size;
        }
        if (psin is not { } pi || psinLength is not { } pl || lsch is not { } si || lschLength is not { } sl) return null;

        var structs = new Dictionary<uint, SchemaStruct>();
        var s = data.AsSpan(si, sl);
        var entries = new List<(uint Hash, int Size, int Members)>();
        int k = 0;
        while (k + StructEntrySize <= s.Length && IsFiller(s.Slice(k + 16, 8)))
        {
            entries.Add(((uint)BinaryPrimitives.ReadUInt64LittleEndian(s[k..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(s[(k + 24)..]), BinaryPrimitives.ReadUInt16LittleEndian(s[(k + 30)..])));
            k += StructEntrySize;
        }
        foreach (var (hash, size, count) in entries)
        {
            var members = new List<SchemaMember>(count);
            for (int i = 0; i < count && k + MemberSize <= s.Length; i++, k += MemberSize)
                members.Add(new SchemaMember(BinaryPrimitives.ReadUInt32LittleEndian(s[k..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(s[(k + 4)..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(s[(k + 8)..]), BinaryPrimitives.ReadUInt32LittleEndian(s[(k + 12)..])));
            structs.TryAdd(hash, new SchemaStruct(hash, size, members));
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
            blocks.Add((hash, size, t + size <= sys.Length ? pi + t : -1));
            t += size;
        }
        return new PsoFile { Data = data, Blocks = blocks, Structs = structs };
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
