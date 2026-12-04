/* RAGEFORGE - Render Texture */

namespace RageForge.Render;

public enum TextureFormat
{
    Rgba8,
    Bgra8,
    Bc1,
    Bc2,
    Bc3,
    Bc4,
    Bc5,
    Bc6U,
    Bc6S,
    Bc7,
    R8,
    Rg8,
    R16F,
    Rgba16F,
    Rgba16,
}

public sealed class RenderTexture
{
    public required TextureFormat Format { get; init; }
    public required uint Width { get; init; }
    public required uint Height { get; init; }
    public required byte[][] Levels { get; init; }
    public RenderTexture? Fallback { get; init; }
    public object? Key { get; init; }

    public bool IsBlockCompressed => IsBlock(Format);

    public static bool IsBlock(TextureFormat format) => format is TextureFormat.Bc1 or TextureFormat.Bc2 or TextureFormat.Bc3 or TextureFormat.Bc4
        or TextureFormat.Bc5 or TextureFormat.Bc6U or TextureFormat.Bc6S or TextureFormat.Bc7;

    public bool NeedsMips => Levels.Length == 1 && Math.Max(Width, Height) > 1;

    public long Bytes
    {
        get
        {
            long n = 0;
            foreach (var level in Levels)
                n += level.Length;
            return n;
        }
    }

    public static RenderTexture FromRgba(byte[] rgba, uint width, uint height, object? key = null) =>
        new() { Format = TextureFormat.Rgba8, Width = width, Height = height, Levels = [rgba], Key = key };

    public static int BlockBytes(TextureFormat format) => format switch
    {
        TextureFormat.Bc1 or TextureFormat.Bc4 => 8,
        TextureFormat.Bc2 or TextureFormat.Bc3 or TextureFormat.Bc5 or TextureFormat.Bc6U or TextureFormat.Bc6S or TextureFormat.Bc7 => 16,
        TextureFormat.Rgba8 or TextureFormat.Bgra8 => 4,
        TextureFormat.Rg8 or TextureFormat.R16F => 2,
        TextureFormat.Rgba16F or TextureFormat.Rgba16 => 8,
        TextureFormat.R8 => 1,
        _ => 0,
    };
}
