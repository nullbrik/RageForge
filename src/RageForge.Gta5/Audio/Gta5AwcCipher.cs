/* RAGEFORGE - GTA V AWC Cipher */

using System.Buffers.Binary;

namespace RageForge.Gta5.Audio;

public static class Gta5AwcCipher
{
    private const uint Delta = 0x9E3779B9;
    private const uint KeyMix = 0x7B3A207F;

    public static void Decrypt(Span<byte> data, ReadOnlySpan<uint> key)
    {
        int n = data.Length / 4;
        if (n < 2) return;
        var v = new uint[n];
        for (int i = 0; i < n; i++)
            v[i] = BinaryPrimitives.ReadUInt32LittleEndian(data[(i * 4)..]);

        uint sum = (uint)(Delta * (6 + 52 / n));
        uint y = v[0];
        while (sum != 0)
        {
            uint e = (sum >> 2) & 3;
            for (int p = n - 1; p >= 0; p--)
            {
                uint z = v[(p > 0 ? p : n) - 1];
                y = v[p] -= Mx(sum, y, z, p, e, key);
            }
            sum -= Delta;
        }

        for (int i = 0; i < n; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(data[(i * 4)..], v[i]);
    }

    public static void Encrypt(Span<byte> data, ReadOnlySpan<uint> key)
    {
        int n = data.Length / 4;
        if (n < 2) return;
        var v = new uint[n];
        for (int i = 0; i < n; i++)
            v[i] = BinaryPrimitives.ReadUInt32LittleEndian(data[(i * 4)..]);

        int rounds = 6 + 52 / n;
        uint sum = 0, z = v[n - 1];
        while (rounds-- > 0)
        {
            sum += Delta;
            uint e = (sum >> 2) & 3;
            for (int p = 0; p < n; p++)
            {
                uint y = v[(p + 1) % n];
                z = v[p] += Mx(sum, y, z, p, e, key);
            }
        }

        for (int i = 0; i < n; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(data[(i * 4)..], v[i]);
    }

    private static uint Mx(uint sum, uint y, uint z, int p, uint e, ReadOnlySpan<uint> key) =>
        (((z >> 5) ^ (y << 2)) + ((y >> 3) ^ (z << 4))) ^ ((sum ^ y) + (key[(int)((p & 3) ^ e)] ^ z ^ KeyMix));
}
