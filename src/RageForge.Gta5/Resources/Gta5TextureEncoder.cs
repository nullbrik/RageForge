/* RAGEFORGE - GTA V Texture Encoder */

using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using RageForge.Core.Imaging;

namespace RageForge.Gta5.Resources;

public static class Gta5TextureEncoder
{
    public static bool CanEncode(TexelFormat format) => format is TexelFormat.Bc1 or TexelFormat.Bc2 or TexelFormat.Bc3
        or TexelFormat.Bc4 or TexelFormat.Bc5 or TexelFormat.Bc7 or TexelFormat.Bgra8 or TexelFormat.Rgba8 or TexelFormat.A8 or TexelFormat.R8;

    public static byte[] Encode(TexelFormat format, byte[] rgba, uint width, uint height, int levels)
    {
        if (!CanEncode(format))
            throw new NotSupportedException($"cannot encode {format} textures.");
        if (rgba.Length != width * height * 4)
            throw new ArgumentException("pixel buffer does not match the texture size.", nameof(rgba));

        var output = new MemoryStream();
        var level = rgba;
        uint w = width, h = height;
        for (int i = 0; i < levels; i++)
        {
            output.Write(EncodeLevel(format, level, w, h));
            if (i + 1 < levels)
                (level, w, h) = Downsample(level, w, h);
        }
        return output.ToArray();
    }

    private static byte[] EncodeLevel(TexelFormat format, byte[] rgba, uint w, uint h)
    {
        switch (format)
        {
            case TexelFormat.Rgba8:
                return rgba;
            case TexelFormat.Bgra8:
            {
                var bgra = new byte[rgba.Length];
                for (int i = 0; i < rgba.Length; i += 4)
                {
                    bgra[i] = rgba[i + 2];
                    bgra[i + 1] = rgba[i + 1];
                    bgra[i + 2] = rgba[i];
                    bgra[i + 3] = rgba[i + 3];
                }
                return bgra;
            }
            case TexelFormat.A8:
            case TexelFormat.R8:
            {
                var single = new byte[rgba.Length / 4];
                int channel = format == TexelFormat.A8 ? 3 : 0;
                for (int i = 0; i < single.Length; i++)
                    single[i] = rgba[i * 4 + channel];
                return single;
            }
        }

        var encoder = new BcEncoder();
        encoder.OutputOptions.GenerateMipMaps = false;
        encoder.OutputOptions.Quality = CompressionQuality.Balanced;
        encoder.OutputOptions.Format = format switch
        {
            TexelFormat.Bc1 => CompressionFormat.Bc1WithAlpha,
            TexelFormat.Bc2 => CompressionFormat.Bc2,
            TexelFormat.Bc3 => CompressionFormat.Bc3,
            TexelFormat.Bc4 => CompressionFormat.Bc4,
            TexelFormat.Bc5 => CompressionFormat.Bc5,
            _ => CompressionFormat.Bc7,
        };
        uint bw = Math.Max(4, (w + 3) / 4 * 4), bh = Math.Max(4, (h + 3) / 4 * 4);
        var padded = bw == w && bh == h ? rgba : Pad(rgba, w, h, bw, bh);
        var levels = encoder.EncodeToRawBytes(padded, (int)bw, (int)bh, PixelFormat.Rgba32);
        return levels[0];
    }

    private static byte[] Pad(byte[] rgba, uint w, uint h, uint bw, uint bh)
    {
        var padded = new byte[bw * bh * 4];
        for (uint y = 0; y < bh; y++)
            for (uint x = 0; x < bw; x++)
            {
                uint sx = Math.Min(x, w - 1), sy = Math.Min(y, h - 1);
                Array.Copy(rgba, (sy * w + sx) * 4, padded, (y * bw + x) * 4, 4);
            }
        return padded;
    }

    public static (byte[] Rgba, uint Width, uint Height) Downsample(byte[] rgba, uint w, uint h)
    {
        uint nw = Math.Max(w / 2, 1), nh = Math.Max(h / 2, 1);
        var result = new byte[nw * nh * 4];
        for (uint y = 0; y < nh; y++)
            for (uint x = 0; x < nw; x++)
                for (int c = 0; c < 4; c++)
                {
                    int sum = 0, n = 0;
                    for (uint dy = 0; dy < 2; dy++)
                        for (uint dx = 0; dx < 2; dx++)
                        {
                            uint sx = Math.Min(x * 2 + dx, w - 1), sy = Math.Min(y * 2 + dy, h - 1);
                            sum += rgba[(sy * w + sx) * 4 + c];
                            n++;
                        }
                    result[(y * nw + x) * 4 + c] = (byte)((sum + n / 2) / n);
                }
        return (result, nw, nh);
    }
}
