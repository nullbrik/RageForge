/* RAGEFORGE - GTA V Texture Formats */

using RageForge.Core.Imaging;

namespace RageForge.Gta5.Resources;

public static class Gta5TextureFormats
{
    public const uint A8R8G8B8 = 21;
    public const uint X8R8G8B8 = 22;
    public const uint R5G6B5 = 23;
    public const uint A1R5G5B5 = 25;
    public const uint A8 = 28;
    public const uint A8B8G8R8 = 32;
    public const uint L8 = 50;
    public const uint Dxt1 = 0x31545844;
    public const uint Dxt3 = 0x33545844;
    public const uint Dxt5 = 0x35545844;
    public const uint Ati1 = 0x31495441;
    public const uint Ati2 = 0x32495441;
    public const uint Bc7 = 0x20374342;

    public static TexelFormat ToTexel(uint d3d) => d3d switch
    {
        Dxt1 => TexelFormat.Bc1,
        Dxt3 => TexelFormat.Bc2,
        Dxt5 => TexelFormat.Bc3,
        Ati1 => TexelFormat.Bc4,
        Ati2 => TexelFormat.Bc5,
        Bc7 => TexelFormat.Bc7,
        A8R8G8B8 or X8R8G8B8 => TexelFormat.Bgra8,
        A8B8G8R8 => TexelFormat.Rgba8,
        R5G6B5 => TexelFormat.B5G6R5,
        A1R5G5B5 => TexelFormat.Bgr5A1,
        A8 => TexelFormat.A8,
        L8 => TexelFormat.R8,
        _ => TexelFormat.Unknown,
    };

    public static string Name(uint d3d) => d3d switch
    {
        Dxt1 => "DXT1",
        Dxt3 => "DXT3",
        Dxt5 => "DXT5",
        Ati1 => "ATI1",
        Ati2 => "ATI2",
        Bc7 => "BC7",
        A8R8G8B8 => "A8R8G8B8",
        X8R8G8B8 => "X8R8G8B8",
        A8B8G8R8 => "A8B8G8R8",
        R5G6B5 => "R5G6B5",
        A1R5G5B5 => "A1R5G5B5",
        A8 => "A8",
        L8 => "L8",
        _ => $"D3DFMT_{d3d}",
    };
}
