/* RAGEFORGE - World Height Map */

using System.Buffers.Binary;
using System.Numerics;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public sealed class HeightMap
{
    public const uint Magic = 0x5549484d;
    private const int HeaderSize = 0x2c;

    public required int Width { get; init; }
    public required int Height { get; init; }
    public required Vector3 Min { get; init; }
    public required Vector3 Max { get; init; }
    public required byte Fill { get; init; }
    public required byte[] Samples { get; init; }

    public float CellSize => (Max.X - Min.X) / Width;

    public int Land => Samples.Count(v => v != Fill);

    public byte Sample(int x, int y) => x < 0 || y < 0 || x >= Width || y >= Height ? Fill : Samples[y * Width + x];

    public float HeightAt(int x, int y) => Min.Z + Sample(x, y) * (Max.Z - Min.Z) / 255f;

    public static HeightMap? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic) return null;
        int width = BinaryPrimitives.ReadUInt16LittleEndian(data[6..]);
        int height = (int)BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
        if (width is 0 or > 16384 || height is 0 or > 16384) return null;
        var min = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(data[0x0c..]), BinaryPrimitives.ReadSingleLittleEndian(data[0x10..]), BinaryPrimitives.ReadSingleLittleEndian(data[0x14..]));
        var max = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(data[0x18..]), BinaryPrimitives.ReadSingleLittleEndian(data[0x1c..]), BinaryPrimitives.ReadSingleLittleEndian(data[0x20..]));
        long body = BinaryPrimitives.ReadUInt32LittleEndian(data[0x24..]);
        byte fill = data[0x28];
        int rows = HeaderSize;
        int start = rows + height * 8;
        if (start > data.Length || HeaderSize + body > data.Length) return null;
        var samples = new byte[width * height];
        Array.Fill(samples, fill);
        var source = data[start..(int)Math.Min(data.Length, HeaderSize + body)];
        for (int y = 0; y < height; y++)
        {
            int row = rows + y * 8;
            int first = BinaryPrimitives.ReadUInt16LittleEndian(data[row..]);
            int count = BinaryPrimitives.ReadUInt16LittleEndian(data[(row + 2)..]);
            int offset = BinaryPrimitives.ReadInt32LittleEndian(data[(row + 4)..]);
            for (int x = first; x < first + count && x < width; x++)
            {
                long at = (long)offset + x;
                if (at >= 0 && at < source.Length) samples[y * width + x] = source[(int)at];
            }
        }
        return new HeightMap { Width = width, Height = height, Min = min, Max = max, Fill = fill, Samples = samples };
    }

    public static HeightMap? Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        HeightMap? best = null;
        foreach (var e in index)
        {
            if (!e.Archive.Equals(Timecycles.CommonArchive, StringComparison.OrdinalIgnoreCase) || e.Size < HeaderSize) continue;
            byte[] data;
            try { data = e.ReadAll(Path.Combine(gameRoot, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { continue; }
            if (Parse(data) is { } map && (best is null || map.Land > best.Land))
                best = map;
        }
        return best;
    }

    public ushort[] Elevation16()
    {
        var result = new ushort[Width * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                result[(Height - 1 - y) * Width + x] = (ushort)(Sample(x, y) * 257);
        return result;
    }
}
