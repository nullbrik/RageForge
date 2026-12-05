/* RAGEFORGE - Grass Command */

using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;
using RageForge.Gta6.Carve;

static partial class GeometryCommands
{
    public static GrassCatalog GrassCatalogFor(string root, IReadOnlyList<IndexEntry> index, bool rebuild)
    {
        string path = GrassCatalog.PathIn(GameIndexer.DefaultIndexDir);
        if (!rebuild && GrassCatalog.Load(path) is { } cached) return cached;
        var catalog = GrassCatalog.Build(index, root, new CountProgress(p => Progress("grass catalog", p)));
        Console.Error.WriteLine();
        Directory.CreateDirectory(GameIndexer.DefaultIndexDir);
        catalog.Save(path);
        return catalog;
    }

    public static int Grass(string root, IReadOnlyList<IndexEntry> index, string output, (Vector2 Centre, float Radius)? area, bool rebuild)
    {
        var catalog = GrassCatalogFor(root, index, rebuild);
        var names = ModelNames(index);
        var entries = index.Where(e => e.Kind == RageForge.Gta6.Carve.ResourceKind.Resource).GroupBy(e => (e.Archive, e.Offset)).ToDictionary(g => g.Key, g => g.First());
        var rows = area is { } a ? catalog.Near(a.Centre, a.Radius).ToList() : [.. catalog.Rows];
        var files = rows.Select(r => r.File).Distinct().Order().ToList();
        Directory.CreateDirectory(output);
        bool Inside(Vector3 p) => area is not { } q || Vector2.Distance(new Vector2(p.X, p.Y), q.Centre) <= q.Radius;
        long written = 0, batches = 0;
        var perArchetype = new Dictionary<uint, long>();
        var record = new byte[20];
        using (var bin = new BufferedStream(File.Create(Path.Combine(output, "grass.bin")), 1 << 20))
        using (var listStream = File.Create(Path.Combine(output, "batches.jsonl")))
        using (var list = new Utf8JsonWriter(listStream))
        {
            int done = 0;
            foreach (int f in files)
            {
                var (archive, offset) = catalog.Files[f];
                if (++done % 64 == 0) Console.Error.Write($"\rgrass {done:N0} / {files.Count:N0} files    ");
                if (!entries.TryGetValue((archive, offset), out var entry)) continue;
                List<GrassBatch> loaded;
                try { loaded = GrassBatches.Read(entry.Load(Path.Combine(root, archive), withGfx: true)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
                foreach (var b in loaded)
                {
                    long first = written;
                    foreach (var i in b.Instances)
                    {
                        if (!Inside(i.Position)) continue;
                        BinaryPrimitives.WriteSingleLittleEndian(record, i.Position.X);
                        BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(4), i.Position.Y);
                        BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(8), i.Position.Z);
                        record[12] = (byte)Math.Clamp(MathF.Round((i.Normal.X + 1f) * 127.5f), 0f, 255f);
                        record[13] = (byte)Math.Clamp(MathF.Round((i.Normal.Y + 1f) * 127.5f), 0f, 255f);
                        record[14] = i.R;
                        record[15] = i.G;
                        record[16] = i.B;
                        record[17] = i.Scale;
                        record[18] = i.Occlusion;
                        record[19] = i.Extra;
                        bin.Write(record);
                        written++;
                    }
                    long count = written - first;
                    if (count == 0) continue;
                    batches++;
                    perArchetype[b.Archetype] = perArchetype.GetValueOrDefault(b.Archetype) + count;
                    list.Reset();
                    list.WriteStartObject();
                    list.WriteString("kind", "grass");
                    list.WriteString("file", $"{archive}@{offset:x}");
                    WorldLayer.Hash(list, "archetype", b.Archetype);
                    if (names.TryGetValue(b.Archetype, out var name)) list.WriteString("name", name);
                    list.WriteNumber("first", first);
                    list.WriteNumber("count", count);
                    list.WriteNumber("stored", b.Count);
                    WorldLayer.Vector(list, "min", b.Min);
                    WorldLayer.Vector(list, "max", b.Max);
                    WorldLayer.Vector(list, "scale_range", b.ScaleRange);
                    WorldLayer.Number(list, "lod_distance", b.LodDistance);
                    list.WriteEndObject();
                    list.Flush();
                    listStream.WriteByte((byte)'\n');
                }
            }
            Console.Error.WriteLine();
        }
        using (var summaryFile = File.Create(Path.Combine(output, "grass.json"))) using (var summary = new Utf8JsonWriter(summaryFile, new JsonWriterOptions { Indented = true }))
        {
            summary.WriteStartObject();
            summary.WriteString("record", "20 bytes: f32 x, y, z (world, Z up); u8 normal x, y ((v / 127.5) - 1, z = +sqrt(1 - x^2 - y^2)); u8 r, g, b; u8 scale (0..255 across scale_range.x..y); u8 occlusion; u8 extra");
            summary.WriteNumber("catalog_files", catalog.Files.Count);
            summary.WriteNumber("catalog_batches", catalog.Rows.Count);
            summary.WriteNumber("catalog_instances", catalog.Instances);
            summary.WriteNumber("batches", batches);
            summary.WriteNumber("instances", written);
            if (area is { } q)
            {
                summary.WriteStartArray("area");
                summary.WriteNumberValue(q.Centre.X);
                summary.WriteNumberValue(q.Centre.Y);
                summary.WriteNumberValue(q.Radius);
                summary.WriteEndArray();
            }
            summary.WriteStartArray("archetypes");
            foreach (var (hash, count) in perArchetype.OrderByDescending(p => p.Value))
            {
                summary.WriteStartObject();
                WorldLayer.Hash(summary, "archetype", hash);
                if (names.TryGetValue(hash, out var name)) summary.WriteString("name", name);
                summary.WriteNumber("instances", count);
                summary.WriteEndObject();
            }
            summary.WriteEndArray();
            summary.WriteEndObject();
        }
        Console.WriteLine($"grass catalog: {catalog.Files.Count:N0} map files, {catalog.Rows.Count:N0} batches, {catalog.Instances:N0} instances, {catalog.Rows.Select(r => r.Archetype).Distinct().Count():N0} archetypes; "
            + $"written {batches:N0} batches, {written:N0} instances of {perArchetype.Count:N0} archetypes -> {output}");
        return 0;
    }
}
