/* RAGEFORGE - Texture Source */

using RageForge.Core.Imaging;

namespace RageForge.Rage.Textures;

public sealed record TextureInfo(string? Name, ulong Hash, uint Width, uint Height, uint Depth, int MipLevels, TexelFormat Format, uint NativeFormat, string FormatName)
{
    public bool IsBlockCompressed => Format.BlockDim() == 4;
}

public sealed record TextureBlocks(TexelFormat Format, uint Width, uint Height, IReadOnlyList<byte[]> Levels)
{
    public long Bytes => Levels.Sum(l => (long)l.Length);

    public static TextureBlocks Create(TexelFormat format, uint width, uint height, IReadOnlyList<byte[]> levels)
    {
        if (format == TexelFormat.Unknown)
            throw new NotSupportedException("texture blocks need a known texel format.");
        for (int i = 0; i < levels.Count; i++)
        {
            long expected = format.LevelSize(Math.Max(width >> i, 1), Math.Max(height >> i, 1));
            if (levels[i].Length != expected)
                throw new InvalidDataException($"mip {i} holds {levels[i].Length} bytes, {format} {width >> i}x{height >> i} needs {expected}.");
        }
        return new TextureBlocks(format, width, height, levels);
    }
}

public interface ITextureSource
{
    IReadOnlyList<TextureInfo> Textures { get; }
    TextureInfo? Find(ulong hash);
    DecodedImage? Decode(TextureInfo texture, uint maxDimension = 0);
    TextureBlocks? ReadBlocks(TextureInfo texture, uint maxDimension = 0);
}

public static class TextureSources
{
    public static TextureInfo? FindByName(this ITextureSource source, string name) =>
        source.Textures.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
}
