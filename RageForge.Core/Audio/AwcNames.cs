/* RAGEFORGE - AWC Embedded Wave Names */

using System.Buffers.Binary;
using System.Text;
using RageForge.Core.Hashing;

namespace RageForge.Core.Audio;

public static class AwcNames
{
    public const byte TagName = 0x5C;

    public static Dictionary<uint, string> Embedded(ReadOnlySpan<byte> bank, AwcFile awc)
    {
        var result = new Dictionary<uint, string>();
        for (int i = 0; i < awc.Streams.Count && i < awc.Ids.Count; i++)
        {
            foreach (var c in awc.Streams[i])
            {
                if (c.Tag != TagName || c.Size <= 0 || (long)c.Offset + c.Size > bank.Length) continue;
                if (Find(bank.Slice(c.Offset, c.Size), awc.Ids[i]) is { } name)
                {
                    result[awc.Ids[i]] = name;
                    break;
                }
            }
        }
        return result;
    }

    public static string? Find(ReadOnlySpan<byte> chunk, uint id)
    {
        int start = 0;
        for (int i = 0; i < chunk.Length; i++)
        {
            byte c = chunk[i];
            if (char.IsAsciiLetterOrDigit((char)c) || c == (byte)'_') continue;
            if (c == 0 && i - start >= 3)
            {
                string s = Encoding.ASCII.GetString(chunk[start..i]);
                uint h = Joaat.Hash(s);
                if ((h & 0x1FFF_FFFF) == id && Contains(chunk, h)) return s;
            }
            start = i + 1;
        }
        return null;
    }

    private static bool Contains(ReadOnlySpan<byte> b, uint value)
    {
        Span<byte> w = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(w, value);
        return b.IndexOf(w) >= 0;
    }
}
