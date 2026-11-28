/* RAGEFORGE - GTA V Name Hash */

namespace RageForge.Gta5.Crypto;

public static class Gta5Hash
{
    public static uint Compute(string text, ReadOnlySpan<byte> lut)
    {
        uint result = 0;
        foreach (char c in text)
        {
            uint t = 1025 * (lut[(byte)c] + result);
            result = (t >> 6) ^ t;
        }
        uint r9 = 9 * result;
        return 32769 * ((r9 >> 11) ^ r9);
    }
}
