/* RAGEFORGE - RPF7 Resource Flags */

using System.Buffers.Binary;

namespace RageForge.Gta5.Rpf7;

public static class Rpf7ResourceFlags
{
    public const uint Rsc7Magic = 0x37435352;
    public const int HeaderSize = 16;

    public static int PageSize(uint flags)
    {
        uint count = ((flags >> 27) & 0x1)
              + (((flags >> 26) & 0x1) << 1)
              + (((flags >> 25) & 0x1) << 2)
              + (((flags >> 24) & 0x1) << 3)
              + (((flags >> 17) & 0x7F) << 4)
              + (((flags >> 11) & 0x3F) << 5)
              + (((flags >> 7) & 0xF) << 6)
              + (((flags >> 5) & 0x3) << 7)
              + (((flags >> 4) & 0x1) << 8);
        return (int)Math.Min((ulong)(0x200u << (int)(flags & 0xF)) * count, int.MaxValue);
    }

    public static int Version(uint systemFlags, uint graphicsFlags) =>
        (int)((((systemFlags >> 28) & 0xF) << 4) | ((graphicsFlags >> 28) & 0xF));

    public static uint LargeSize(ReadOnlySpan<byte> header) =>
        header[7] | (uint)header[14] << 8 | (uint)header[5] << 16 | (uint)header[2] << 24;

    public static void WriteHeader(Span<byte> destination, uint systemFlags, uint graphicsFlags)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination, Rsc7Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[4..], (uint)Version(systemFlags, graphicsFlags));
        BinaryPrimitives.WriteUInt32LittleEndian(destination[8..], systemFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[12..], graphicsFlags);
    }
}
