/* RAGEFORGE - XMA2 RIFF Remux */

using System.Buffers.Binary;

namespace RageForge.Core.Audio;

public static class Xma2Riff
{
    public const int PacketSize = 0x800;
    public const int FrameSamples = 512;
    private const ushort FormatTag = 0x0166;
    private const int FormatSize = 52;

    public static int Frames(ReadOnlySpan<byte> data)
    {
        int frames = 0;
        for (int p = 0; p + PacketSize <= data.Length; p += PacketSize)
            frames += data[p] >> 2;
        return frames;
    }

    public static byte[]? Write(ReadOnlySpan<byte> data, int channels, int rate, uint samples)
    {
        channels = Math.Max(1, channels);
        if (data.IsEmpty || data.Length % PacketSize != 0 || channels > 2 || rate <= 0)
            return null;
        uint encoded = (uint)Frames(data) * FrameSamples;
        uint play = Math.Min(samples, encoded);
        uint n = (uint)data.Length;
        uint average = play > 0 ? (uint)((ulong)n * (uint)rate / play) : 0;
        var o = new byte[8 + 4 + 8 + FormatSize + 8 + data.Length];
        var s = o.AsSpan();
        "RIFF"u8.CopyTo(s);
        BinaryPrimitives.WriteUInt32LittleEndian(s[4..], (uint)(o.Length - 8));
        "WAVEfmt "u8.CopyTo(s[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(s[16..], FormatSize);
        var f = s[20..];
        BinaryPrimitives.WriteUInt16LittleEndian(f, FormatTag);
        BinaryPrimitives.WriteUInt16LittleEndian(f[2..], (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(f[4..], (uint)rate);
        BinaryPrimitives.WriteUInt32LittleEndian(f[8..], average);
        BinaryPrimitives.WriteUInt16LittleEndian(f[12..], (ushort)(2 * channels));
        BinaryPrimitives.WriteUInt16LittleEndian(f[14..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(f[16..], 34);
        BinaryPrimitives.WriteUInt16LittleEndian(f[18..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(f[20..], channels == 1 ? 0x4u : 0x3u);
        BinaryPrimitives.WriteUInt32LittleEndian(f[24..], encoded);
        BinaryPrimitives.WriteUInt32LittleEndian(f[28..], n);
        BinaryPrimitives.WriteUInt32LittleEndian(f[32..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(f[36..], play);
        BinaryPrimitives.WriteUInt32LittleEndian(f[40..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(f[44..], 0);
        f[48] = 0;
        f[49] = 4;
        BinaryPrimitives.WriteUInt16LittleEndian(f[50..], 1);
        var d = s[(20 + FormatSize)..];
        "data"u8.CopyTo(d);
        BinaryPrimitives.WriteUInt32LittleEndian(d[4..], n);
        data.CopyTo(d[8..]);
        return o;
    }
}
