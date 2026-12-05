/* RAGEFORGE - GPU Texture */

using Vortice.Direct3D12;
using Vortice.DXGI;

namespace RageForge.Render.D3D12;

public sealed class GpuTexture(GraphicsDevice device, ID3D12Resource resource, int srv, long bytes, IDisposable? placement = null) : IDisposable
{
    public ID3D12Resource Resource { get; } = resource;
    public int Srv { get; } = srv;
    public long Bytes { get; } = bytes;

    public void Dispose()
    {
        device.Resources.Free(Srv);
        Resource.Dispose();
        placement?.Dispose();
    }
}

public static class TextureFormats
{
    public static Format ToDxgi(this TextureFormat format) => format switch
    {
        TextureFormat.Rgba8 => Format.R8G8B8A8_UNorm,
        TextureFormat.Bgra8 => Format.B8G8R8A8_UNorm,
        TextureFormat.Bc1 => Format.BC1_UNorm,
        TextureFormat.Bc2 => Format.BC2_UNorm,
        TextureFormat.Bc3 => Format.BC3_UNorm,
        TextureFormat.Bc4 => Format.BC4_UNorm,
        TextureFormat.Bc5 => Format.BC5_UNorm,
        TextureFormat.Bc6U => Format.BC6H_Uf16,
        TextureFormat.Bc6S => Format.BC6H_Sf16,
        TextureFormat.Bc7 => Format.BC7_UNorm,
        TextureFormat.R8 => Format.R8_UNorm,
        TextureFormat.Rg8 => Format.R8G8_UNorm,
        TextureFormat.R16F => Format.R16_Float,
        TextureFormat.Rgba16F => Format.R16G16B16A16_Float,
        TextureFormat.Rgba16 => Format.R16G16B16A16_UNorm,
        _ => Format.Unknown,
    };

    public static long LevelBytes(TextureFormat format, uint width, uint height, int level)
    {
        uint w = Math.Max(1u, width >> level), h = Math.Max(1u, height >> level);
        int unit = RenderTexture.BlockBytes(format);
        return RenderTexture.IsBlock(format)
            ? (long)((w + 3) / 4) * ((h + 3) / 4) * unit
            : (long)w * h * unit;
    }

    public static bool IsUsable(RenderTexture t)
    {
        if (t.Width == 0 || t.Height == 0 || t.Levels.Length == 0 || t.Format.ToDxgi() == Format.Unknown) return false;
        if (t.IsBlockCompressed && (t.Width % 4 != 0 || t.Height % 4 != 0)) return false;
        for (int level = 0; level < t.Levels.Length; level++)
            if (t.Levels[level].Length < LevelBytes(t.Format, t.Width, t.Height, level)) return false;
        return true;
    }

    public static int MipCount(uint width, uint height)
    {
        int n = 1;
        uint size = Math.Max(width, height);
        while (size > 1)
        {
            size >>= 1;
            n++;
        }
        return n;
    }
}
