/* RAGEFORGE - RPF8 Cipher Tables */

using System.Buffers.Binary;

namespace RageForge.Rdr2.Crypto;

public sealed class Rpf8TableSet
{
    public const int Rounds = 17;
    public const int LookupSize = 4096;
    public const int RoundMaskWords = 16;
    public const int RoundBytes = LookupSize * 8 + 16 * (RoundMaskWords * 8 + 4);
    public const int InitBytes = 16 * 256 * 8;
    public const int EndMaskBytes = 16 * 8 * 8;
    public const int EndTableBytes = 16 * 256;
    public const int Size = InitBytes + Rounds * RoundBytes + EndMaskBytes + EndTableBytes + 16;

    private const ulong Splat = 0x0101010101010101UL;

    private Rpf8TableSet(ulong[] init, ulong[] lookup, ulong[] masks, uint[] xor, ulong[] endMasks, byte[] endTables, byte[] endXor)
    {
        Init = init;
        Lookup = lookup;
        Masks = masks;
        Xor = xor;
        EndMasks = endMasks;
        EndTables = endTables;
        EndXor = endXor;
        Contrib = BuildRoundContrib(masks);
        Half = BuildHalves();
        EndContrib = BuildEndContrib(endMasks);
    }

    public ulong[] Init { get; }
    public ulong[] Lookup { get; }
    public ulong[] Masks { get; }
    public uint[] Xor { get; }
    public ulong[] EndMasks { get; }
    public byte[] EndTables { get; }
    public byte[] EndXor { get; }

    internal ushort[] Contrib { get; }
    internal byte[] Half { get; }
    internal byte[] EndContrib { get; }

    public static int Selector(int round) => round < 2 || round >= 16 ? 0xFF00 : 0x39C6;

    public static byte ParityByte(ulong value)
    {
        value ^= value >> 4;
        value ^= value >> 2;
        value ^= value >> 1;
        value &= Splat;
        return (byte)((value * 0x0102040810204080UL) >> 56);
    }

    public static Rpf8TableSet Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < Size)
            throw new InvalidDataException($"RPF8 cipher tables are {data.Length} bytes, expected {Size}.");
        int pos = 0;

        var init = new ulong[16 * 256];
        for (int i = 0; i < init.Length; i++)
            init[i] = Next(data, ref pos);

        var lookup = new ulong[Rounds * LookupSize];
        var masks = new ulong[Rounds * 16 * RoundMaskWords];
        var xor = new uint[Rounds * 16];
        for (int r = 0; r < Rounds; r++)
        {
            for (int i = 0; i < LookupSize; i++)
                lookup[r * LookupSize + i] = Next(data, ref pos);
            for (int i = 0; i < 16; i++)
            {
                for (int m = 0; m < RoundMaskWords; m++)
                    masks[(r * 16 + i) * RoundMaskWords + m] = Next(data, ref pos);
                uint x = BinaryPrimitives.ReadUInt32LittleEndian(data[pos..]);
                pos += 4;
                if (x >= LookupSize)
                    throw new InvalidDataException($"RPF8 cipher round {r} has an out of range xor value 0x{x:X}.");
                xor[r * 16 + i] = x;
            }
        }

        var endMasks = new ulong[16 * 8];
        for (int i = 0; i < endMasks.Length; i++)
            endMasks[i] = Next(data, ref pos);
        var endTables = data.Slice(pos, EndTableBytes).ToArray();
        pos += EndTableBytes;
        var endXor = data.Slice(pos, 16).ToArray();
        return new Rpf8TableSet(init, lookup, masks, xor, endMasks, endTables, endXor);
    }

    private static ulong Next(ReadOnlySpan<byte> data, ref int pos)
    {
        ulong value = BinaryPrimitives.ReadUInt64LittleEndian(data[pos..]);
        pos += 8;
        return value;
    }

    private static ushort[] BuildRoundContrib(ulong[] masks)
    {
        var contrib = new ushort[Rounds * 16 * 8 * 256];
        for (int r = 0; r < Rounds; r++)
            for (int io = 0; io < 16; io++)
            {
                int maskBase = (r * 16 + io) * RoundMaskWords;
                for (int j = 0; j < 8; j++)
                {
                    int k = 7 - j;
                    ulong upper = masks[maskBase + k];
                    ulong lower = masks[maskBase + 8 + k];
                    int at = ((r * 16 + io) * 8 + j) * 256;
                    for (int b = 0; b < 256; b++)
                    {
                        ulong splat = Splat * (ulong)b;
                        contrib[at + b] = (ushort)(ParityByte(lower & splat) | (ParityByte(upper & splat) & 0xF) << 8);
                    }
                }
            }
        return contrib;
    }

    private static byte[] BuildHalves()
    {
        var half = new byte[Rounds * 16];
        for (int r = 0; r < Rounds; r++)
        {
            int sel = Selector(r);
            for (int io = 0; io < 16; io++)
                half[r * 16 + io] = (byte)((sel >> io) & 1);
        }
        return half;
    }

    private static byte[] BuildEndContrib(ulong[] endMasks)
    {
        var contrib = new byte[16 * 8 * 256];
        for (int i = 0; i < 16; i++)
            for (int j = 0; j < 8; j++)
            {
                ulong mask = endMasks[i * 8 + 7 - j];
                for (int b = 0; b < 256; b++)
                    contrib[(i * 8 + j) * 256 + b] = ParityByte(mask & Splat * (ulong)b);
            }
        return contrib;
    }
}
