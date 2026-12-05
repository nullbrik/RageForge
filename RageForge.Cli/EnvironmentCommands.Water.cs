/* RAGEFORGE - Water Grid Commands */

using System.Text.Json;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static partial class EnvironmentCommands
{
    private static void WriteFloats(string path, GridImage im)
    {
        var bytes = new byte[im.Pixels.Length * 4];
        Buffer.BlockCopy(im.Pixels, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(path, bytes);
    }

    private static void WritePreview(string path, GridImage im, Func<float[], int, (byte, byte, byte)> colour)
    {
        var rgba = new byte[im.Width * im.Height * 4];
        var px = new float[im.Channels];
        for (int i = 0; i < im.Width * im.Height; i++)
        {
            Array.Copy(im.Pixels, i * im.Channels, px, 0, im.Channels);
            var (r, g, b) = colour(px, i);
            rgba[4 * i] = r;
            rgba[4 * i + 1] = g;
            rgba[4 * i + 2] = b;
            rgba[4 * i + 3] = 255;
        }
        File.WriteAllBytes(path, PngWriter.Write(rgba, (uint)im.Width, (uint)im.Height));
    }

    private static byte Byte(float v) => (byte)Math.Clamp(MathF.Round(v), 0, 255);

    private static (byte, byte, byte) Preview(WaterGridKind kind, float[] q)
    {
        float[] p = q.Length >= 4 ? q : [.. q, .. Enumerable.Repeat(q.Length > 0 ? q[^1] : 0f, 4 - q.Length)];
        return Colour(kind, p);
    }

    private static (byte, byte, byte) Colour(WaterGridKind kind, float[] p) => kind switch
    {
        WaterGridKind.Height => WaterGrids.HeightMetres(p[0]) is var m && m <= 0.05f ? ((byte)20, (byte)40, Byte(120 + m)) : (Byte(60 + m * 0.6f), Byte(90 + m * 0.5f), Byte(40 + m * 0.4f)),
        WaterGridKind.Shore => (Byte(p[2]), Byte(p[1]), Byte(p[3])),
        _ => (Byte(MathF.Log(1 + 1000 * MathF.Max(p[0], 0)) * 60), Byte(MathF.Log(1 + 1000 * MathF.Max(p[1], 0)) * 60), Byte(MathF.Log(1 + 1000 * MathF.Max(p[2], 0)) * 60)),
    };

    private static void WriteGrid(Utf8JsonWriter w, WaterGrid g)
    {
        w.WriteStartObject();
        w.WriteString("source", g.Source);
        w.WriteString("client", g.Client);
        w.WriteString("tile_prefix", g.Prefix);
        w.WriteString("tile_texture", g.Suffix);
        w.WriteString("fallback_texture", g.Fallback);
        Vec(w, "origin_centre", g.Origin);
        w.WriteNumber("width", g.Width);
        w.WriteNumber("height", g.Height);
        w.WriteNumber("cell", g.Tile);
        w.WriteNumber("cols", g.Cols);
        w.WriteNumber("rows", g.Rows);
        w.WriteNumber("stream_radius", g.StreamRadius);
        w.WriteNumber("z_inflation", g.ZInflation);
        Vec(w, "world_min", g.Min);
        Vec(w, "world_max", g.Max);
        w.WriteString("cell_index", "row * cols + column, row 0 = north edge (max y), column 0 = west edge (min x)");
        w.WriteStartArray("sector_overrides");
        foreach (var o in g.Overrides)
        {
            w.WriteStartObject();
            w.WriteString("name", o.Name);
            w.WriteString("fallback", o.Fallback);
            w.WriteString("suffix", o.Suffix);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    public static int WaterGridData(string root, IReadOnlyList<IndexEntry> index, string output, bool tiles)
    {
        var progress = new Progress<string>(s => Console.Error.WriteLine("  " + s));
        var water = WaterGrids.Load(index, root, progress: progress);
        if (water.Grids.Count == 0)
        {
            Console.Error.WriteLine("No GridAtlasInfo documents in common.rpf.");
            return 1;
        }
        var parts = new List<string>();
        using (var wFile = File.Create(Path.Combine(output, "water_grids.json"))) using (var w = Json(wFile))
        {
            w.WriteStartObject();
            w.WriteStartArray("grids");
            foreach (var g in water.Grids) WriteGrid(w, g);
            w.WriteEndArray();
            w.WriteStartObject("values");
            w.WriteString("height", $"metres = (v - {WaterGrids.HeightZero}) * {WaterGrids.HeightRange}, v = R16 / 65535");
            w.WriteString("fog", "scattering (waterfog) and extinction (waterfog2) per metre, x 1000 = timecycle water_clip_* units");
            w.WriteString("shore", "B: wave group in the top 2 bits, distance across the band below (group 3: bit 5 = type 4); G, A: band direction (v - 128) / 127; R: along-shore coordinate; empty = (0, 128, 0, 128)");
            w.WriteEndObject();
            w.WriteStartArray("layers");
            foreach (var l in water.Layers)
            {
                string name = l.Kind.ToString();
                var (mosaic, source) = l.Mosaic();
                WriteFloats(Path.Combine(output, $"{name}.f32"), mosaic);
                WritePreview(Path.Combine(output, $"{name}.png"), mosaic, (p, _) => Preview(l.Kind, p));
                File.WriteAllBytes(Path.Combine(output, $"{name}_source.u8"), source);
                int placed = l.Tiles.Count(t => t.Placement is not null);
                int unique = l.Tiles.Count(t => t.Placement is { } p && p.Cost < p.RunnerUp);
                w.WriteStartObject();
                w.WriteString("layer", name);
                w.WriteString("client", l.Grid.Client);
                w.WriteNumber("tiles", l.Tiles.Count);
                w.WriteNumber("readable", l.Tiles.Count(t => t.Small is not null));
                w.WriteNumber("placed", placed);
                w.WriteNumber("best_match_unique", unique);
                w.WriteNumber("tiles_with_a_continuous_neighbour", l.Tiles.Count(t => t.SeamContinuous > 0));
                w.WriteStartObject("seams");
                w.WriteNumber("east_west_pairs", l.EastWest.Pairs);
                w.WriteNumber("east_west_continuous", l.EastWest.Continuous);
                w.WriteNumber("north_south_pairs", l.NorthSouth.Pairs);
                w.WriteNumber("north_south_continuous", l.NorthSouth.Continuous);
                w.WriteEndObject();
                if (l.FallbackTexture is { } fb)
                {
                    w.WriteStartObject("fallback");
                    w.WriteString("entry", fb.Entry.Display);
                    w.WriteNumber("dxgi", fb.Dxgi);
                    w.WriteNumber("width", fb.Width);
                    w.WriteNumber("height", fb.Height);
                    w.WriteEndObject();
                }
                w.WriteStartObject("mosaic");
                w.WriteString("file", $"{name}.f32");
                w.WriteNumber("width", mosaic.Width);
                w.WriteNumber("height", mosaic.Height);
                w.WriteNumber("channels", mosaic.Channels);
                w.WriteNumber("pixels_per_cell", l.CellPixels);
                w.WriteString("source", $"{name}_source.u8: per cell, 2 = tile, 1 = fallback, 0 = none");
                w.WriteEndObject();
                w.WriteEndObject();
                parts.Add($"{name} {placed}/{l.Tiles.Count} placed, seams {l.EastWest.Continuous + l.NorthSouth.Continuous}/{l.EastWest.Pairs + l.NorthSouth.Pairs}");
                using var records = new StreamWriter(Path.Combine(output, $"{name}_tiles.jsonl"));
                for (int i = 0; i < l.Tiles.Count; i++)
                {
                    var t = l.Tiles[i];
                    using var ms = new MemoryStream();
                    using (var r = new Utf8JsonWriter(ms))
                    {
                        r.WriteStartObject();
                        r.WriteNumber("stored_index", i);
                        r.WriteString("entry", t.Texture.Entry.Display);
                        r.WriteString("offset", t.Texture.Entry.Offset.ToString("x"));
                        r.WriteNumber("dxgi", t.Texture.Dxgi);
                        r.WriteNumber("width", t.Texture.Width);
                        r.WriteNumber("height", t.Texture.Height);
                        if (t.Placement is { } p)
                        {
                            var (c, row) = l.Grid.ColRow(p.Cell);
                            var (min, max) = l.Grid.CellBox(p.Cell);
                            r.WriteNumber("cell", p.Cell);
                            r.WriteNumber("col", c);
                            r.WriteNumber("row", row);
                            Vec(r, "world_min", min);
                            Vec(r, "world_max", max);
                            r.WriteNumber("match_cost", p.Cost);
                            if (float.IsFinite(p.RunnerUp)) r.WriteNumber("next_best_cost", p.RunnerUp);
                        }
                        r.WriteNumber("seam_neighbours", t.SeamNeighbours);
                        r.WriteNumber("seam_continuous", t.SeamContinuous);
                        if (t.Mean is { } mean) Numbers(r, "mean", mean);
                        if (t.Error is { } e) r.WriteString("error", e);
                        r.WriteEndObject();
                    }
                    records.WriteLine(System.Text.Encoding.UTF8.GetString(ms.ToArray()));
                }
            }
            w.WriteEndArray();
            w.WriteStartArray("ocean_maps");
            foreach (var (name, meaning) in WaterGrids.OceanMaps)
            {
                if (!water.Maps.TryGetValue(name, out var m)) continue;
                WriteFloats(Path.Combine(output, $"{name}.f32"), m.Image);
                if (name == "mean_sea_level")
                    WritePreview(Path.Combine(output, $"{name}.png"), m.Image, (p, _) => WaterGrids.MeanSeaLevelMetres(p[0]) is { } z ? (Byte(40 + z * 4), Byte(90 + z * 4), (byte)200) : ((byte)70, (byte)60, (byte)40));
                else
                    WritePreview(Path.Combine(output, $"{name}.png"), m.Image, (p, _) => p.Length >= 3 ? (Byte(p[0]), Byte(p[1]), Byte(p[2])) : (Byte(p[0]), Byte(p[0]), Byte(p[0])));
                w.WriteStartObject();
                w.WriteString("name", name);
                w.WriteString("meaning", meaning);
                w.WriteString("entry", m.Texture.Entry.Display);
                w.WriteNumber("dxgi", m.Texture.Dxgi);
                w.WriteNumber("width", m.Image.Width);
                w.WriteNumber("height", m.Image.Height);
                w.WriteNumber("channels", m.Image.Channels);
                Numbers(w, "mean", m.Image.Mean());
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        if (tiles && water.Layer(WaterGridKind.Height) is { } height)
        {
            string folder = Path.Combine(output, "height_tiles");
            Directory.CreateDirectory(folder);
            Parallel.ForEach(height.Tiles.Where(t => t.Placement is not null), t =>
            {
                try { WriteFloats(Path.Combine(folder, $"cell_{t.Placement!.Value.Cell}.f32"), t.Texture.Load(root)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException) { }
            });
        }
        Console.WriteLine($"{water.Grids.Count} grids; {string.Join("; ", parts)}; ocean maps {string.Join(", ", water.Maps.Keys)} -> {output}");
        return 0;
    }
}
