/* RAGEFORGE - TTPF Texture Format */

using RageForge.Core.Imaging;

namespace RageForge.Gta6.Ttpf;

public enum TtpfFormat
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
    R16,
    R32F,
    Rg16F,
    Rgb10A2,
    R11G11B10F,
    Rgba32F,
    Unknown,
}

public static class TtpfFormats
{
    public static TexelFormat ToTexel(this TtpfFormat f) => f switch
    {
        TtpfFormat.Bc1 => TexelFormat.Bc1,
        TtpfFormat.Bc2 => TexelFormat.Bc2,
        TtpfFormat.Bc3 => TexelFormat.Bc3,
        TtpfFormat.Bc4 => TexelFormat.Bc4,
        TtpfFormat.Bc5 => TexelFormat.Bc5,
        TtpfFormat.Bc6U => TexelFormat.Bc6U,
        TtpfFormat.Bc6S => TexelFormat.Bc6S,
        TtpfFormat.Bc7 => TexelFormat.Bc7,
        TtpfFormat.Rgba8 => TexelFormat.Rgba8,
        TtpfFormat.Bgra8 => TexelFormat.Bgra8,
        TtpfFormat.R8 => TexelFormat.R8,
        TtpfFormat.Rg8 => TexelFormat.Rg8,
        TtpfFormat.R16F => TexelFormat.R16F,
        TtpfFormat.Rgba16F => TexelFormat.Rgba16F,
        TtpfFormat.Rgba16 => TexelFormat.Rgba16,
        TtpfFormat.A8 => TexelFormat.A8,
        TtpfFormat.R16 => TexelFormat.R16,
        TtpfFormat.R32F => TexelFormat.R32F,
        TtpfFormat.Rg16F => TexelFormat.Rg16F,
        TtpfFormat.Rgb10A2 => TexelFormat.Rgb10A2,
        TtpfFormat.R11G11B10F => TexelFormat.R11G11B10F,
        TtpfFormat.Rgba32F => TexelFormat.Rgba32F,
        _ => TexelFormat.Unknown,
    };

    public static TtpfFormat FromDxgi(uint f) => f switch
    {
        >= 70 and <= 72 => TtpfFormat.Bc1,
        >= 73 and <= 75 => TtpfFormat.Bc2,
        >= 76 and <= 78 => TtpfFormat.Bc3,
        >= 79 and <= 81 => TtpfFormat.Bc4,
        >= 82 and <= 84 => TtpfFormat.Bc5,
        94 or 95 => TtpfFormat.Bc6U,
        96 => TtpfFormat.Bc6S,
        >= 97 and <= 99 => TtpfFormat.Bc7,
        >= 27 and <= 32 => TtpfFormat.Rgba8,
        87 or 88 or 90 or 91 => TtpfFormat.Bgra8,
        >= 60 and <= 64 => TtpfFormat.R8,
        65 => TtpfFormat.A8,
        >= 48 and <= 52 => TtpfFormat.Rg8,
        54 => TtpfFormat.R16F,
        53 or 56 or 57 => TtpfFormat.R16,
        10 => TtpfFormat.Rgba16F,
        11 => TtpfFormat.Rgba16,
        >= 39 and <= 41 => TtpfFormat.R32F,
        33 or 34 => TtpfFormat.Rg16F,
        >= 23 and <= 25 => TtpfFormat.Rgb10A2,
        26 => TtpfFormat.R11G11B10F,
        2 => TtpfFormat.Rgba32F,
        _ => TtpfFormat.Unknown,
    };

    public static uint BlockDim(this TtpfFormat f) => f == TtpfFormat.Unknown ? 1 : f.ToTexel().BlockDim();

    public static uint BytesPerElem(this TtpfFormat f) => f.ToTexel().BytesPerElem();

    public static bool IsFloat(this TtpfFormat f) => f.ToTexel().FloatChannels() > 0;

    public static string DxgiName(uint f) => f switch
    {
        2 => "R32G32B32A32_FLOAT",
        10 => "R16G16B16A16_FLOAT",
        11 => "R16G16B16A16_UNORM",
        24 => "R10G10B10A2_UNORM",
        26 => "R11G11B10_FLOAT",
        28 => "R8G8B8A8_UNORM",
        29 => "R8G8B8A8_UNORM_SRGB",
        34 => "R16G16_FLOAT",
        41 => "R32_FLOAT",
        49 => "R8G8_UNORM",
        54 => "R16_FLOAT",
        56 => "R16_UNORM",
        61 => "R8_UNORM",
        65 => "A8_UNORM",
        71 => "BC1_UNORM",
        72 => "BC1_UNORM_SRGB",
        74 => "BC2_UNORM",
        75 => "BC2_UNORM_SRGB",
        77 => "BC3_UNORM",
        78 => "BC3_UNORM_SRGB",
        80 => "BC4_UNORM",
        81 => "BC4_SNORM",
        83 => "BC5_UNORM",
        84 => "BC5_SNORM",
        87 => "B8G8R8A8_UNORM",
        91 => "B8G8R8A8_UNORM_SRGB",
        95 => "BC6H_UF16",
        96 => "BC6H_SF16",
        98 => "BC7_UNORM",
        99 => "BC7_UNORM_SRGB",
        _ => $"DXGI_{f}",
    };
}
