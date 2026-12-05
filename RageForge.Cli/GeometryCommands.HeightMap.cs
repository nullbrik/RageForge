/* RAGEFORGE - Height Map Command */

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static partial class GeometryCommands
{
    public static int LevelsHeightMap(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var tiles = DualHeightMap.LoadAll(index, root, "levels.rpf");
        var coarse = DualHeightMap.LoadAll(index, root, Timecycles.CommonArchive);
        if (tiles.Count == 0)
        {
            Console.Error.WriteLine("No dual-plane height tiles in levels.rpf.");
            return 1;
        }
        var groups = tiles.GroupBy(t => (MathF.Round(t.Cell.X, 3), MathF.Round(t.Cell.Y, 3))).OrderByDescending(g => g.Count()).ToList();
        if (DualHeightMap.Stitch([.. groups[0]]) is not { } map)
        {
            Console.Error.WriteLine("The height tiles do not stitch into one grid.");
            return 1;
        }
        Directory.CreateDirectory(output);
        File.WriteAllBytes(Path.Combine(output, "levels_upper16.png"), Gray16Png(map.Elevation16(upper: true), map.Width, map.Height));
        File.WriteAllBytes(Path.Combine(output, "levels_lower16.png"), Gray16Png(map.Elevation16(upper: false), map.Width, map.Height));
        File.WriteAllBytes(Path.Combine(output, "levels_upper_shaded.png"), PngWriter.Write(map.Hillshade(upper: true), (uint)map.Width, (uint)map.Height));
        File.WriteAllBytes(Path.Combine(output, "levels_lower_shaded.png"), PngWriter.Write(map.Hillshade(upper: false), (uint)map.Width, (uint)map.Height));
        for (int k = 0; k < coarse.Count; k++)
            File.WriteAllBytes(Path.Combine(output, $"common_{k}_upper16.png"), Gray16Png(coarse[k].Elevation16(upper: true), coarse[k].Width, coarse[k].Height));
        if (HeightMap.Load(index, root) is { } surface)
            File.WriteAllBytes(Path.Combine(output, "common_surface_shaded.png"), PngWriter.Write(surface.Hillshade(), (uint)surface.Width, (uint)surface.Height));
        int land = 0;
        byte sea = map.SeaByte;
        for (int i = 0; i < map.Lower.Length; i++)
            if (map.Lower[i] > sea) land++;
        using (var wFile = File.Create(Path.Combine(output, "levels_heightmap.json"))) using (var w = new Utf8JsonWriter(wFile, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteNumber("tiles", map.Tiles);
            w.WriteNumber("other_tiles", tiles.Count - map.Tiles);
            w.WriteStartArray("grid");
            w.WriteNumberValue(map.Grid.X);
            w.WriteNumberValue(map.Grid.Y);
            w.WriteEndArray();
            w.WriteNumber("width", map.Width);
            w.WriteNumber("height", map.Height);
            w.WriteNumber("cell_x", map.Cell.X);
            w.WriteNumber("cell_y", map.Cell.Y);
            WorldLayer.Vector(w, "min", map.Min);
            WorldLayer.Vector(w, "max", map.Max);
            w.WriteNumber("step_m", map.Step);
            w.WriteNumber("sea_value", sea);
            w.WriteNumber("stored_cells", map.Stored);
            w.WriteNumber("land_cells", land);
            w.WriteString("png16", "value * 257, 0..65535 spans min.z..max.z; north up; upper = highest surface (roofs, canopy, bridges), lower = ground and seabed");
            w.WriteStartArray("common");
            foreach (var c in coarse)
            {
                w.WriteStartObject();
                w.WriteNumber("width", c.Width);
                w.WriteNumber("height", c.Height);
                w.WriteNumber("cell_x", c.Cell.X);
                WorldLayer.Vector(w, "min", c.Min);
                WorldLayer.Vector(w, "max", c.Max);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        Console.WriteLine($"{map.Tiles:N0} tiles ({map.Grid.X} x {map.Grid.Y} grid) -> {map.Width} x {map.Height} samples, {map.Cell.X:F2} m each, X {map.Min.X}..{map.Max.X}, Y {map.Min.Y}..{map.Max.Y}, "
            + $"Z {map.Min.Z}..{map.Max.Z} (step {map.Step:F2} m), {land:N0} land cells; {coarse.Count} coarse map(s) in common.rpf -> {output}");
        return 0;
    }

    private static byte[] Gray16Png(ushort[] samples, int width, int height)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[1 + width * 2];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                    BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(1 + 2 * x), samples[y * width + x]);
                z.Write(row);
            }
        }
        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)height);
        header[8] = 16;
        header[9] = 0;
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        PngChunk(png, "IHDR"u8, header);
        PngChunk(png, "IDAT"u8, raw.ToArray());
        PngChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void PngChunk(Stream s, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(word, (uint)data.Length);
        s.Write(word);
        s.Write(type);
        s.Write(data);
        uint crc = 0xffffffff;
        foreach (byte b in type) crc = Crc(crc, b);
        foreach (byte b in data) crc = Crc(crc, b);
        BinaryPrimitives.WriteUInt32BigEndian(word, crc ^ 0xffffffff);
        s.Write(word);
    }

    private static uint Crc(uint crc, byte b)
    {
        crc ^= b;
        for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xedb88320 ^ (crc >> 1) : crc >> 1;
        return crc;
    }
}
