/* RAGEFORGE - GTA V NG Cipher */

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace RageForge.Gta5.Crypto;

public static class NgCipher
{
    public const int Rounds = 17;
    public const int KeyWords = Rounds * 4;
    public const int TableWords = Rounds * 16 * 256;
    private const int RoundWords = 16 * 256;

    public static unsafe void DecryptInPlace(Span<byte> data, ReadOnlySpan<uint> key, ReadOnlySpan<uint> tables)
    {
        if (key.Length != KeyWords)
            throw new ArgumentException($"NG key must have {KeyWords} words.", nameof(key));
        if (tables.Length != TableWords)
            throw new ArgumentException($"NG tables must have {TableWords} words.", nameof(tables));

        int blocks = data.Length / 16;
        fixed (byte* d = data)
        fixed (uint* k = key)
        fixed (uint* t = tables)
        {
            for (int blk = 0; blk < blocks; blk++)
            {
                byte* p = d + blk * 16;
                uint s0 = BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(p, 4));
                uint s1 = BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(p + 4, 4));
                uint s2 = BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(p + 8, 4));
                uint s3 = BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(p + 12, 4));

                RoundA(t, k, ref s0, ref s1, ref s2, ref s3);
                RoundA(t + RoundWords, k + 4, ref s0, ref s1, ref s2, ref s3);
                for (int r = 2; r < Rounds - 1; r++)
                    RoundB(t + r * RoundWords, k + r * 4, ref s0, ref s1, ref s2, ref s3);
                RoundA(t + (Rounds - 1) * RoundWords, k + (Rounds - 1) * 4, ref s0, ref s1, ref s2, ref s3);

                BinaryPrimitives.WriteUInt32LittleEndian(new Span<byte>(p, 4), s0);
                BinaryPrimitives.WriteUInt32LittleEndian(new Span<byte>(p + 4, 4), s1);
                BinaryPrimitives.WriteUInt32LittleEndian(new Span<byte>(p + 8, 4), s2);
                BinaryPrimitives.WriteUInt32LittleEndian(new Span<byte>(p + 12, 4), s3);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe uint L(uint* t, int i, uint word, int shift) => t[i * 256 + ((word >> shift) & 0xFF)];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe void RoundA(uint* t, uint* k, ref uint s0, ref uint s1, ref uint s2, ref uint s3)
    {
        uint n0 = k[0] ^ L(t, 0, s0, 0) ^ L(t, 1, s0, 8) ^ L(t, 2, s0, 16) ^ L(t, 3, s0, 24);
        uint n1 = k[1] ^ L(t, 4, s1, 0) ^ L(t, 5, s1, 8) ^ L(t, 6, s1, 16) ^ L(t, 7, s1, 24);
        uint n2 = k[2] ^ L(t, 8, s2, 0) ^ L(t, 9, s2, 8) ^ L(t, 10, s2, 16) ^ L(t, 11, s2, 24);
        uint n3 = k[3] ^ L(t, 12, s3, 0) ^ L(t, 13, s3, 8) ^ L(t, 14, s3, 16) ^ L(t, 15, s3, 24);
        s0 = n0; s1 = n1; s2 = n2; s3 = n3;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe void RoundB(uint* t, uint* k, ref uint s0, ref uint s1, ref uint s2, ref uint s3)
    {
        uint n0 = k[0] ^ L(t, 0, s0, 0) ^ L(t, 7, s1, 24) ^ L(t, 10, s2, 16) ^ L(t, 13, s3, 8);
        uint n1 = k[1] ^ L(t, 1, s0, 8) ^ L(t, 4, s1, 0) ^ L(t, 11, s2, 24) ^ L(t, 14, s3, 16);
        uint n2 = k[2] ^ L(t, 2, s0, 16) ^ L(t, 5, s1, 8) ^ L(t, 8, s2, 0) ^ L(t, 15, s3, 24);
        uint n3 = k[3] ^ L(t, 3, s0, 24) ^ L(t, 6, s1, 16) ^ L(t, 9, s2, 8) ^ L(t, 12, s3, 0);
        s0 = n0; s1 = n1; s2 = n2; s3 = n3;
    }
}
