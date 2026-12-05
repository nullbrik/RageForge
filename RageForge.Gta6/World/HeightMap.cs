/* RAGEFORGE - World Height Map */

using System.Buffers.Binary;
using System.Numerics;
using RageForge.Gta6.Carve;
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
        if (start > data.Length || HeaderSize + body > data.Length || HeaderSize + body < start) return null;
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

    public byte[] Hillshade() => HeightShading.Hillshade(Samples, Width, Height, Min, Max, Fill, CellSize, (Max.Y - Min.Y) / Height);
}

public sealed class DualHeightMap
{
    public const uint Magic = 0x484d4150;
    private const int HeaderSize = 0x2c;

    public required int Width { get; init; }
    public required int Height { get; init; }
    public required Vector3 Min { get; init; }
    public required Vector3 Max { get; init; }
    public required byte[] Upper { get; init; }
    public required byte[] Lower { get; init; }
    public int Stored { get; init; }
    public int Tiles { get; init; } = 1;
    public (int X, int Y) Grid { get; init; } = (1, 1);

    public Vector2 Cell => new((Max.X - Min.X) / Width, (Max.Y - Min.Y) / Height);

    public float Step => (Max.Z - Min.Z) / 255f;

    public float HeightOf(byte v) => Min.Z + v * Step;

    public byte SeaByte => Max.Z <= Min.Z ? (byte)0 : (byte)Math.Clamp(MathF.Ceiling(-Min.Z / (Max.Z - Min.Z) * 255f), 0f, 255f);

    public float? UpperAt(float x, float y) => At(Upper, x, y);

    public float? LowerAt(float x, float y) => At(Lower, x, y);

    private float? At(byte[] plane, float x, float y)
    {
        var cell = Cell;
        int c = (int)MathF.Floor((x - Min.X) / cell.X), r = (int)MathF.Floor((y - Min.Y) / cell.Y);
        return c < 0 || r < 0 || c >= Width || r >= Height ? null : HeightOf(plane[r * Width + c]);
    }

    public static DualHeightMap? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic) return null;
        int width = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0c..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0e..]);
        if (width is 0 or > 16384 || height is 0 or > 16384) return null;
        var min = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(data[0x10..]), BinaryPrimitives.ReadSingleLittleEndian(data[0x14..]), BinaryPrimitives.ReadSingleLittleEndian(data[0x18..]));
        var max = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(data[0x1c..]), BinaryPrimitives.ReadSingleLittleEndian(data[0x20..]), BinaryPrimitives.ReadSingleLittleEndian(data[0x24..]));
        long size = BinaryPrimitives.ReadUInt32LittleEndian(data[0x28..]);
        long rows = (long)height * 8;
        if (size < rows || HeaderSize + size > data.Length || (size - rows) % 2 != 0) return null;
        int plane = (int)((size - rows) / 2);
        var samples = data.Slice(HeaderSize + (int)rows, 2 * plane);
        var upper = new byte[width * height];
        var lower = new byte[width * height];
        int stored = 0;
        for (int y = 0; y < height; y++)
        {
            int row = HeaderSize + y * 8;
            int first = BinaryPrimitives.ReadUInt16LittleEndian(data[row..]);
            int count = BinaryPrimitives.ReadUInt16LittleEndian(data[(row + 2)..]);
            long start = (long)BinaryPrimitives.ReadInt32LittleEndian(data[(row + 4)..]) + first;
            if (count == 0) continue;
            if (first + count > width || start < 0 || start + count > plane) return null;
            samples.Slice((int)start, count).CopyTo(upper.AsSpan(y * width + first));
            samples.Slice(plane + (int)start, count).CopyTo(lower.AsSpan(y * width + first));
            stored += count;
        }
        return new DualHeightMap { Width = width, Height = height, Min = min, Max = max, Upper = upper, Lower = lower, Stored = stored };
    }

    public static DualHeightMap? Stitch(IReadOnlyList<DualHeightMap> tiles)
    {
        if (tiles.Count == 0) return null;
        var first = tiles[0];
        var cell = first.Cell;
        if (cell.X <= 0 || cell.Y <= 0) return null;
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var t in tiles)
        {
            if (MathF.Abs(t.Cell.X - cell.X) > 1e-3f || MathF.Abs(t.Cell.Y - cell.Y) > 1e-3f) return null;
            if (MathF.Abs(t.Min.Z - first.Min.Z) > 1e-3f || MathF.Abs(t.Max.Z - first.Max.Z) > 1e-3f) return null;
            min = Vector2.Min(min, new Vector2(t.Min.X, t.Min.Y));
            max = Vector2.Max(max, new Vector2(t.Max.X, t.Max.Y));
        }
        int width = (int)MathF.Round((max.X - min.X) / cell.X), height = (int)MathF.Round((max.Y - min.Y) / cell.Y);
        if (width is <= 0 or > 32768 || height is <= 0 or > 32768) return null;
        var upper = new byte[width * height];
        var lower = new byte[width * height];
        int stored = 0;
        foreach (var t in tiles)
        {
            int ox = (int)MathF.Round((t.Min.X - min.X) / cell.X), oy = (int)MathF.Round((t.Min.Y - min.Y) / cell.Y);
            if (ox < 0 || oy < 0 || ox + t.Width > width || oy + t.Height > height) return null;
            for (int r = 0; r < t.Height; r++)
            {
                t.Upper.AsSpan(r * t.Width, t.Width).CopyTo(upper.AsSpan((oy + r) * width + ox));
                t.Lower.AsSpan(r * t.Width, t.Width).CopyTo(lower.AsSpan((oy + r) * width + ox));
            }
            stored += t.Stored;
        }
        float tw = first.Max.X - first.Min.X, th = first.Max.Y - first.Min.Y;
        return new DualHeightMap
        {
            Width = width, Height = height, Min = new Vector3(min, first.Min.Z), Max = new Vector3(max, first.Max.Z), Upper = upper, Lower = lower, Stored = stored, Tiles = tiles.Count,
            Grid = ((int)Math.Max(1, MathF.Round((max.X - min.X) / tw)), (int)Math.Max(1, MathF.Round((max.Y - min.Y) / th))),
        };
    }

    public static List<DualHeightMap> LoadAll(IEnumerable<IndexEntry> index, string gameRoot, string archive)
    {
        var found = new System.Collections.Concurrent.ConcurrentBag<(ulong Offset, DualHeightMap Map)>();
        var entries = index.Where(e => e.Kind == ResourceKind.Bin && e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && e.Size >= HeaderSize
            && (e.Sub.Equals("484d4150", StringComparison.OrdinalIgnoreCase) || e.Sub.Length == 0)).ToList();
        Parallel.ForEach(entries, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, e =>
        {
            try
            {
                if (Parse(e.ReadAll(Path.Combine(gameRoot, e.Archive))) is { } map) found.Add((e.Offset, map));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
            {
            }
        });
        return [.. found.OrderBy(f => f.Offset).Select(f => f.Map)];
    }

    public ushort[] Elevation16(bool upper)
    {
        var plane = upper ? Upper : Lower;
        var result = new ushort[Width * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                result[(Height - 1 - y) * Width + x] = (ushort)(plane[y * Width + x] * 257);
        return result;
    }

    public byte[] Hillshade(bool upper) => HeightShading.Hillshade(upper ? Upper : Lower, Width, Height, Min, Max, SeaByte, Cell.X, Cell.Y);
}

public static class HeightShading
{
    public static byte[] Hillshade(byte[] samples, int width, int height, Vector3 min, Vector3 max, byte sea, float cellX, float cellY)
    {
        float step = (max.Z - min.Z) / 255f;
        float Z(int c, int r) => min.Z + samples[r * width + c] * step;
        var light = Vector3.Normalize(new Vector3(-1f, 1f, 1.4f));
        var rgba = new byte[width * height * 4];
        for (int r = 0; r < height; r++)
            for (int c = 0; c < width; c++)
            {
                byte v = samples[r * width + c];
                float dx = (Z(Math.Min(c + 1, width - 1), r) - Z(Math.Max(c - 1, 0), r)) / (2f * cellX);
                float dy = (Z(c, Math.Min(r + 1, height - 1)) - Z(c, Math.Max(r - 1, 0))) / (2f * cellY);
                var n = Vector3.Normalize(new Vector3(-2f * dx, -2f * dy, 1f));
                float shade = Math.Clamp(Vector3.Dot(n, light), 0f, 1f);
                Vector3 colour;
                float k;
                if (v <= sea)
                {
                    colour = new Vector3(40, 70, 110);
                    k = 1f;
                }
                else
                {
                    float t = MathF.Sqrt(Math.Clamp((min.Z + v * step) / 300f, 0f, 1f));
                    colour = new Vector3(110 + 110 * t, 140 + 60 * t, 90 + 100 * t);
                    k = 0.35f + 0.85f * shade;
                }
                int o = ((height - 1 - r) * width + c) * 4;
                rgba[o] = (byte)Math.Clamp(colour.X * k, 0f, 255f);
                rgba[o + 1] = (byte)Math.Clamp(colour.Y * k, 0f, 255f);
                rgba[o + 2] = (byte)Math.Clamp(colour.Z * k, 0f, 255f);
                rgba[o + 3] = 255;
            }
        return rgba;
    }
}
