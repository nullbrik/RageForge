/* RAGEFORGE - RDR2 Texture Formats */

using RageForge.Core.Imaging;

namespace RageForge.Rdr2.Resources;

public static class Rdr2TextureFormats
{
    public static TexelFormat Texel(byte dxgi) => dxgi switch
    {
        0x46 or 0x47 or 0x48 => TexelFormat.Bc1,
        0x49 or 0x4A or 0x4B => TexelFormat.Bc2,
        0x4C or 0x4D or 0x4E => TexelFormat.Bc3,
        0x4F or 0x50 or 0x51 => TexelFormat.Bc4,
        0x52 or 0x53 or 0x54 => TexelFormat.Bc5,
        0x5E or 0x5F => TexelFormat.Bc6U,
        0x60 => TexelFormat.Bc6S,
        0x61 or 0x62 or 0x63 => TexelFormat.Bc7,
        0x1B or 0x1C or 0x1D or 0x1E or 0x1F or 0x20 => TexelFormat.Rgba8,
        0x57 or 0x5A or 0x5B => TexelFormat.Bgra8,
        0x3C or 0x3D or 0x3E or 0x3F or 0x40 => TexelFormat.R8,
        0x41 => TexelFormat.A8,
        0x30 or 0x31 or 0x32 or 0x33 or 0x34 => TexelFormat.Rg8,
        0x36 => TexelFormat.R16F,
        0x0A => TexelFormat.Rgba16F,
        0x0B or 0x0C => TexelFormat.Rgba16,
        0x55 => TexelFormat.B5G6R5,
        0x56 => TexelFormat.Bgr5A1,
        _ => TexelFormat.Unknown,
    };

    public static bool IsBlockCompressed(byte dxgi) => dxgi is >= 0x46 and <= 0x54 or >= 0x5E and <= 0x63;

    public static int BlockBytes(byte dxgi) => dxgi is >= 0x46 and <= 0x48 or >= 0x4F and <= 0x51 ? 8 : 16;

    public static int BitsPerPixel(byte dxgi) => dxgi switch
    {
        >= 0x01 and <= 0x04 => 128,
        >= 0x05 and <= 0x08 => 96,
        >= 0x09 and <= 0x14 => 64,
        >= 0x15 and <= 0x2B => 32,
        >= 0x30 and <= 0x3B => 16,
        >= 0x3C and <= 0x41 => 8,
        0x43 or 0x57 or 0x5A or 0x5B => 32,
        0x55 or 0x56 or 0x73 => 16,
        _ => 0,
    };

    public static bool IsKnown(byte dxgi) => IsBlockCompressed(dxgi) || BitsPerPixel(dxgi) > 0;

    public static bool IsSrgb(byte dxgi) => dxgi is 0x1D or 0x48 or 0x4B or 0x4E or 0x5B or 0x63;

    public static long LevelSize(byte dxgi, uint width, uint height)
    {
        width = Math.Max(width, 1);
        height = Math.Max(height, 1);
        if (IsBlockCompressed(dxgi))
            return (long)((width + 3) / 4) * ((height + 3) / 4) * BlockBytes(dxgi);
        return ((long)width * BitsPerPixel(dxgi) + 7) / 8 * height;
    }

    public static string Name(byte dxgi) => dxgi switch
    {
        0x47 => "BC1", 0x48 => "BC1 sRGB",
        0x4A => "BC2", 0x4B => "BC2 sRGB",
        0x4D => "BC3", 0x4E => "BC3 sRGB",
        0x50 => "BC4", 0x51 => "BC4 signed",
        0x53 => "BC5", 0x54 => "BC5 signed",
        0x5F => "BC6H", 0x60 => "BC6H signed",
        0x62 => "BC7", 0x63 => "BC7 sRGB",
        0x1C => "RGBA8", 0x1D => "RGBA8 sRGB",
        0x57 => "BGRA8", 0x5B => "BGRA8 sRGB",
        0x3D => "R8", 0x41 => "A8", 0x31 => "RG8",
        0x0A => "RGBA16F", 0x0B => "RGBA16", 0x36 => "R16F",
        0x18 => "RGB10A2", 0x1A => "R11G11B10F",
        0x55 => "B5G6R5", 0x56 => "B5G5R5A1",
        _ => $"DXGI 0x{dxgi:X2}",
    };
}
