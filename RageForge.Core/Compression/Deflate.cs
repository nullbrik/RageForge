/* RAGEFORGE - Deflate */

using System.IO.Compression;

namespace RageForge.Core.Compression;

public static class Deflate
{
    public static byte[] Inflate(byte[] compressed, int expectedSize = 0) => Inflate(compressed, 0, compressed.Length, expectedSize);

    public static byte[] Inflate(byte[] compressed, int offset, int count, int expectedSize = 0)
    {
        using var inflater = new DeflateStream(new MemoryStream(compressed, offset, count, writable: false), CompressionMode.Decompress);
        using var output = new MemoryStream();
        if (expectedSize > 0)
        {
            var buffer = GC.AllocateUninitializedArray<byte>(expectedSize);
            int read = inflater.ReadAtLeast(buffer, expectedSize, throwOnEndOfStream: false);
            if (read < expectedSize)
                return buffer[..read];
            int next = inflater.ReadByte();
            if (next < 0)
                return buffer;
            output.Write(buffer);
            output.WriteByte((byte)next);
        }
        inflater.CopyTo(output);
        return output.ToArray();
    }
}
