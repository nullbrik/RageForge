/* RAGEFORGE - MurmurHash3 */

using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace RageForge.Core.Hashing;

public static class Murmur3
{
    private const ulong C1 = 0x87c37b91114253d5;
    private const ulong C2 = 0x4cf5ad432745937f;

    public static ulong NameId(string name) => Hash128(Encoding.ASCII.GetBytes(name.ToLowerInvariant())).Low;

    public static (ulong Low, ulong High) Hash128(ReadOnlySpan<byte> data, ulong seed = 0)
    {
        ulong h1 = seed, h2 = seed;
        int blocks = data.Length / 16;
        for (int i = 0; i < blocks; i++)
        {
            ulong k1 = BinaryPrimitives.ReadUInt64LittleEndian(data[(16 * i)..]);
            ulong k2 = BinaryPrimitives.ReadUInt64LittleEndian(data[(16 * i + 8)..]);
            h1 ^= BitOperations.RotateLeft(k1 * C1, 31) * C2;
            h1 = BitOperations.RotateLeft(h1, 27) + h2;
            h1 = h1 * 5 + 0x52dce729;
            h2 ^= BitOperations.RotateLeft(k2 * C2, 33) * C1;
            h2 = BitOperations.RotateLeft(h2, 31) + h1;
            h2 = h2 * 5 + 0x38495ab5;
        }
        var tail = data[(16 * blocks)..];
        ulong t1 = 0, t2 = 0;
        for (int i = tail.Length - 1; i >= 8; i--) t2 = t2 << 8 | tail[i];
        for (int i = Math.Min(tail.Length, 8) - 1; i >= 0; i--) t1 = t1 << 8 | tail[i];
        if (tail.Length > 8) h2 ^= BitOperations.RotateLeft(t2 * C2, 33) * C1;
        if (tail.Length > 0) h1 ^= BitOperations.RotateLeft(t1 * C1, 31) * C2;
        h1 ^= (ulong)data.Length;
        h2 ^= (ulong)data.Length;
        h1 += h2;
        h2 += h1;
        h1 = Mix(h1);
        h2 = Mix(h2);
        h1 += h2;
        h2 += h1;
        return (h1, h2);
    }

    private static ulong Mix(ulong k)
    {
        k ^= k >> 33;
        k *= 0xff51afd7ed558ccd;
        k ^= k >> 33;
        k *= 0xc4ceb9fe1a85ec53;
        return k ^ (k >> 33);
    }
}
