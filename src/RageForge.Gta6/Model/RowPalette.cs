/* RAGEFORGE - Row Palette */

namespace RageForge.Gta6.Model;

public sealed class RowPalette(byte[] rgba, int width, int height)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    public uint Colour(int row, byte column)
    {
        int y = Math.Clamp(row, 0, Height - 1);
        int x = Math.Clamp(column * Width / 256, 0, Width - 1);
        return BitConverter.ToUInt32(rgba, (y * Width + x) * 4);
    }
}
