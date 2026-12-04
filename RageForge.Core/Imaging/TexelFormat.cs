/* RAGEFORGE - Texel Format */

namespace RageForge.Core.Imaging;

public enum TexelFormat
{
    Bc1,
    Bc2,
    Bc3,
    Bc4,
    Bc5,
    Bc6U,
    Bc6S,
    Bc7,
    Rgba8,
    Bgra8,
    R8,
    Rg8,
    R16F,
    Rgba16F,
    Rgba16,
    A8,
    Bgr5A1,
    B5G6R5,
    R16,
    R32F,
    Rg16F,
    Rgb10A2,
    R11G11B10F,
    Rgba32F,
    Unknown,
}

public static class TexelFormats
{
    public static uint BlockDim(this TexelFormat f) => f switch
    {
        TexelFormat.Bc1 or TexelFormat.Bc2 or TexelFormat.Bc3 or TexelFormat.Bc4 or TexelFormat.Bc5
            or TexelFormat.Bc6U or TexelFormat.Bc6S or TexelFormat.Bc7 => 4,
        _ => 1,
    };

    public static uint BytesPerElem(this TexelFormat f) => f switch
    {
        TexelFormat.Bc1 or TexelFormat.Bc4 => 8,
        TexelFormat.Bc2 or TexelFormat.Bc3 or TexelFormat.Bc5 or TexelFormat.Bc6U or TexelFormat.Bc6S or TexelFormat.Bc7 => 16,
        TexelFormat.Rgba8 or TexelFormat.Bgra8 or TexelFormat.R32F or TexelFormat.Rg16F or TexelFormat.Rgb10A2 or TexelFormat.R11G11B10F => 4,
        TexelFormat.Rg8 or TexelFormat.R16F or TexelFormat.R16 or TexelFormat.Bgr5A1 or TexelFormat.B5G6R5 => 2,
        TexelFormat.Rgba32F => 16,
        TexelFormat.Rgba16F or TexelFormat.Rgba16 => 8,
        TexelFormat.R8 or TexelFormat.A8 => 1,
        _ => 0,
    };

    public static int FloatChannels(this TexelFormat f) => f switch
    {
        TexelFormat.R16F or TexelFormat.R32F => 1,
        TexelFormat.Rg16F => 2,
        TexelFormat.R11G11B10F => 3,
        TexelFormat.Rgba16F or TexelFormat.Rgba32F => 4,
        _ => 0,
    };

    public static long LevelSize(this TexelFormat f, uint width, uint height)
    {
        uint bd = f.BlockDim();
        return (long)((Math.Max(width, 1) + bd - 1) / bd) * ((Math.Max(height, 1) + bd - 1) / bd) * f.BytesPerElem();
    }
}
