/* RAGEFORGE - RPF8 Banded Encryption */

namespace RageForge.Rdr2.Crypto;

public readonly record struct Rpf8BandLayout(long Head, long Block, long Stride);

public static class Rpf8Bands
{
    public const long TailLength = 0x400;
    public const long CompressedResourceChunk = 0x80000;
    public const long CompressedBinaryChunk = 0x2000;
    public const long PlainBinaryChunk = 0x1000;

    public static Rpf8BandLayout Unpack(byte config)
    {
        int headBits = config & 3;
        int lengthBits = (config >> 2) & 7;
        int strideBits = (config >> 5) & 7;
        long head = headBits == 0 ? 0 : 0x400L << (headBits * 2);
        long block = lengthBits == 0 ? 0 : 0x400L << lengthBits;
        long stride = lengthBits == 0 ? 0 : (strideBits + 1L) << 16;
        return new Rpf8BandLayout(head, block, stride);
    }

    public static long ChunkSize(bool resource, bool compressed, long outputSize) => resource
        ? (compressed ? CompressedResourceChunk : outputSize)
        : (compressed ? CompressedBinaryChunk : PlainBinaryChunk);

    public static List<(long Start, long End)> Ranges(byte config, long size, long chunkSize, long chunkShift = 0)
    {
        var layout = Unpack(config);
        var ranges = new List<(long, long)>();
        long cursor = 0;
        long tail = size - TailLength;

        bool Add(long start, long end)
        {
            start = Math.Max(start, cursor);
            end = Math.Min(end, size);
            if (start >= end)
                return false;
            ranges.Add((start, end));
            cursor = end;
            return true;
        }

        Add(0, layout.Head);
        if (layout.Head >= tail)
            return ranges;

        if (layout.Block != 0 || layout.Stride != 0)
        {
            if (layout.Stride == chunkSize && tail < layout.Stride && layout.Stride < size)
            {
                cursor = layout.Stride - chunkShift;
            }
            else
            {
                long first = cursor != 0 ? layout.Stride : 0;
                for (long block = first; block <= tail - layout.Block; block += layout.Stride)
                    if (!Add(block, block + layout.Block))
                        return ranges;
            }
        }
        Add(tail, size);
        return ranges;
    }

    public static void Decrypt(Rpf8BlockCipher cipher, Span<byte> data, byte config, long chunkSize, long chunkShift = 0)
    {
        var chain = cipher.InitialIv;
        foreach (var (start, end) in Ranges(config, data.Length, chunkSize, chunkShift))
            cipher.Decrypt(data[(int)start..(int)end], ref chain);
    }
}
