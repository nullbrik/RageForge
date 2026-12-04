/* RAGEFORGE - Meta Commands */

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RageForge.Core.Imaging;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Export;
using RageForge.Gta6.Index;
using RageForge.Gta6.Meta;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;

static partial class MetaCommands
{
    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public static int? Run(string[] args) => args switch
    {
        ["meta", var root, var archive, var output, ..] => Meta(root, archive, output, args[4..]),
        ["pso", var root, var archive, var output, ..] => Pso(root, archive, output, args[4..]),
        ["pso-file", var file] => PsoFile(file),
        ["find-u32", var root, var archive, var values, ..] => FindU32(root, archive, values, args[4..]),
        ["inspect", var root, var id] => Inspect(root, id),
        ["extract-category", var root, var category, var output, ..] => ExtractCategory(root, category, output, args[4..]),
        ["raw-decode", var input, var dxgi, var width, var height, var output] => RawDecode(input, dxgi, width, height, output),
        _ => RunMore(args),
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Meta, PSO, UI and scripts:");
        Console.WriteLine("  rageforge meta <gameRoot> <archive> <outDir> [--dump] [--instances] [filters]   Schema index of 0x7a meta resources (+ JSON dumps)");
        Console.WriteLine("  rageforge pso <gameRoot> <archive> <outDir> [filters]          PSO files (little- and big-endian) to JSON, with enums");
        Console.WriteLine("  rageforge pso-file <file.pso>                                  One PSO file on disk to JSON (stdout)");
        Console.WriteLine("  rageforge find-u32 <gameRoot> <archive> <values.txt> [filters] Find u32 values inside meta struct instances");
        Console.WriteLine("  rageforge inspect <gameRoot> <archive@hexoffset|name>          Describe one entry as JSON without writing files");
        Console.WriteLine("  rageforge extract-category <gameRoot> <category> <outDir> [--name regex] [--limit n] [--dry-run]");
        Console.WriteLine("                                                                 Extract a category (textures, map, vehicles, meta or an index category), resumable");
        Console.WriteLine("  rageforge raw-decode <in.bin> <dxgi> <width> <height> <out.png> Decode a linear texel dump to PNG");
        Console.WriteLine("  rageforge shader-presets <gameRoot> <outDir> [archive]         SPS1 shader preset tables (default common)");
        Console.WriteLine("  rageforge scaleform <gameRoot> [archive] [--name regex] [--summary] [--out dir]   UI movies: AS3 classes, symbols, exports");
        Console.WriteLine("  rageforge fonts <gameRoot> [archive] [--name regex] [--out dir] UI movie fonts (DefineFont3) to .ttf and typeface.json");
        Console.WriteLine("  rageforge font-metrics <gameRoot> <outDir> [archive] [--atlas] Bitmap/SDF font metrics to .fnt (+ glyph atlases)");
        Console.WriteLine("  rageforge ui-flow <gameRoot> <outDir> [archive] [--srt]        UI flow blocks, screens, views, feedback, movie subtitles");
        Console.WriteLine("  rageforge script-docs <gameRoot> <outDir> [archive]            Script data documents (PSO) to XML (default script)");
        Console.WriteLine("  rageforge script-code <gameRoot> <outDir> [archive...]         Compiled script headers: ids, modules, types, sizes");
        Console.WriteLine("  rageforge bench <gameRoot> [--parts index,search,textures,models] [--mb n] [--count n] [--models n]");
        Console.WriteLine("  Filters: --name <regex> --exclude <regex> --id <hex,..> --min-size <bytes> --limit <n> --ndjson");
    }

    private static string? Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static bool Flag(string[] args, string name) => args.Contains(name);

    private static int? IntOption(string[] args, string name) =>
        Option(args, name) is { } v && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : null;

    private static List<IndexEntry> Load(string root)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var all = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (all.Count == 0) Console.Error.WriteLine($"No index for '{root}'. Run 'rageforge index {root}' first.");
        return all;
    }

    public static bool ArchiveMatches(string archive, string wanted)
    {
        string a = archive.Replace('\\', '/');
        string w = wanted.Replace('\\', '/');
        return a.Equals(w, StringComparison.OrdinalIgnoreCase) || a.Equals(w + ".rpf", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileNameWithoutExtension(a).Equals(w, StringComparison.OrdinalIgnoreCase) && !w.Contains('/');
    }

    private static string Stem(string archive) => GltfWriter.SafeName(archive.Replace('\\', '/').Replace(".rpf", "", StringComparison.OrdinalIgnoreCase).Replace('/', '_'));

    public static string Id(IndexEntry e) => $"{e.Archive.Replace('\\', '/')}@{e.Offset:x}";

    private static IEnumerable<IndexEntry> Filter(IEnumerable<IndexEntry> rows, string[] args)
    {
        if (Option(args, "--name") is { } name)
        {
            var rx = new Regex(name, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            rows = rows.Where(e => rx.IsMatch(e.Name) || rx.IsMatch(Id(e)));
        }
        if (Option(args, "--exclude") is { } exclude)
        {
            var rx = new Regex(exclude, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            rows = rows.Where(e => !rx.IsMatch(e.Name));
        }
        if (Option(args, "--id") is { } ids)
        {
            var set = ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => s[(s.LastIndexOf('@') + 1)..].ToLowerInvariant().TrimStart('0')).ToHashSet();
            rows = rows.Where(e => set.Contains(e.Offset.ToString("x", CultureInfo.InvariantCulture).TrimStart('0')));
        }
        if (Option(args, "--min-size") is { } min && ulong.TryParse(min, out ulong minSize))
            rows = rows.Where(e => e.Size >= minSize);
        if (IntOption(args, "--limit") is { } limit)
            rows = rows.Take(limit);
        return rows;
    }

    private static void Write(string path, JsonNode node, bool pretty = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, node.ToJsonString(pretty ? Pretty : Compact));
    }

    private static void Progress(int done, int total)
    {
        if (done % 64 == 0 || done == total) Console.Error.Write($"\r  {done:N0} / {total:N0}   ");
    }

    private static int Meta(string root, string archive, string output, string[] args)
    {
        var all = Load(root);
        var sel = Filter(all.Where(e => ArchiveMatches(e.Archive, archive) && e.Kind == ResourceKind.Resource && e.Sub == "7a"), args).ToList();
        if (sel.Count == 0) { Console.Error.WriteLine($"No 0x7a meta resource in '{archive}'."); return 1; }
        bool instances = Flag(args, "--instances");
        bool dump = instances || Flag(args, "--dump");
        string dir = Path.Combine(output, "meta", Stem(sel[0].Archive));
        Directory.CreateDirectory(dir);
        var sw = Stopwatch.StartNew();
        var lines = new ConcurrentBag<(string Id, string Line)>();
        int done = 0, failed = 0;
        string path = Path.Combine(root, sel[0].Archive);
        Parallel.ForEach(sel, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, e =>
        {
            try
            {
                var r = e.Load(path, withGfx: dump);
                if (!PsoDocument.IsMeta(r)) { Interlocked.Increment(ref failed); return; }
                var meta = new MetaReader(r);
                var structs = new JsonArray([.. meta.Structs.OrderBy(s => s.Name).Select(s => (JsonNode)new JsonArray(MetaJson.Hex(s.Name), meta.Count(s.Name)))]);
                var line = new JsonObject
                {
                    ["id"] = Id(e),
                    ["name"] = e.Name,
                    ["size"] = e.Size,
                    ["root"] = meta.RootBlock() is var (h, _) ? MetaJson.Hex(h) : "",
                    ["structs"] = structs,
                };
                lines.Add((Id(e), line.ToJsonString(Compact)));
                if (dump)
                {
                    var doc = PsoDocument.MetaDump(meta, instances);
                    doc["id"] = Id(e);
                    Write(Path.Combine(dir, $"{e.Offset:x}.json"), doc);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
                Interlocked.Increment(ref failed);
            }
            Progress(Interlocked.Increment(ref done), sel.Count);
        });
        Console.Error.WriteLine();
        File.WriteAllLines(Path.Combine(dir, "index.jsonl"), lines.OrderBy(l => l.Id, StringComparer.Ordinal).Select(l => l.Line));
        Console.WriteLine($"{sel[0].Archive}: {sel.Count:N0} meta resources scanned, {lines.Count:N0} decoded, {failed:N0} failed, {sw.Elapsed.TotalSeconds:F1} s -> {Path.GetFullPath(dir)}");
        return 0;
    }

    private static int Pso(string root, string archive, string output, string[] args)
    {
        var all = Load(root);
        var sel = Filter(all.Where(e => ArchiveMatches(e.Archive, archive) && e.Kind == ResourceKind.Pso), args).ToList();
        if (sel.Count == 0) { Console.Error.WriteLine($"No PSO file in '{archive}'."); return 1; }
        string dir = Path.Combine(output, "pso", Stem(sel[0].Archive));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(root, sel[0].Archive);
        var sw = Stopwatch.StartNew();
        int done = 0, little = 0, big = 0, failed = 0, enums = 0;
        var index = new ConcurrentBag<(string Id, string Line)>();
        Parallel.ForEach(sel, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, e =>
        {
            try
            {
                var data = e.ReadAll(path);
                if (PsoDocument.ToJson(data) is { } doc)
                {
                    bool le = doc["format"]?.GetValue<string>() == "little-endian";
                    Interlocked.Increment(ref le ? ref little : ref big);
                    int enumCount = doc["enums"] is JsonObject eo ? eo.Count : 0;
                    Interlocked.Add(ref enums, enumCount);
                    doc["id"] = Id(e);
                    Write(Path.Combine(dir, $"{e.Offset:x}.json"), doc);
                    var objects = doc["objects"] as JsonObject;
                    index.Add((Id(e), new JsonObject
                    {
                        ["id"] = Id(e),
                        ["name"] = e.Name,
                        ["format"] = le ? "little-endian" : "big-endian",
                        ["root"] = doc["root"]?["_struct"]?.DeepClone(),
                        ["structs"] = new JsonArray([.. (objects ?? []).Select(o => (JsonNode)o.Key)]),
                        ["enums"] = enumCount,
                    }.ToJsonString(Compact)));
                }
                else
                {
                    Interlocked.Increment(ref failed);
                    var sections = LegacyPso.Sections(data);
                    index.Add((Id(e), new JsonObject { ["id"] = Id(e), ["name"] = e.Name, ["error"] = "not decoded", ["sections"] = string.Join(",", sections.Keys) }.ToJsonString(Compact)));
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
            {
                Interlocked.Increment(ref failed);
                index.Add((Id(e), new JsonObject { ["id"] = Id(e), ["name"] = e.Name, ["error"] = ex.Message }.ToJsonString(Compact)));
            }
            Progress(Interlocked.Increment(ref done), sel.Count);
        });
        Console.Error.WriteLine();
        File.WriteAllLines(Path.Combine(dir, "index.jsonl"), index.OrderBy(l => l.Id, StringComparer.Ordinal).Select(l => l.Line));
        Console.WriteLine($"{sel[0].Archive}: {sel.Count:N0} PSO files, {little:N0} little-endian, {big:N0} big-endian, {failed:N0} failed, {enums:N0} enum tables, {sw.Elapsed.TotalSeconds:F1} s -> {Path.GetFullPath(dir)}");
        return 0;
    }

    private static int PsoFile(string file)
    {
        if (!File.Exists(file)) { Console.Error.WriteLine($"File not found: {file}"); return 1; }
        if (PsoDocument.ToJson(File.ReadAllBytes(file)) is not { } doc) { Console.Error.WriteLine("Not a PSO file."); return 1; }
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine(doc.ToJsonString(Pretty));
        return 0;
    }

    private static int FindU32(string root, string archive, string valuesFile, string[] args)
    {
        var want = File.ReadAllLines(valuesFile)
            .Select(l => l.Trim().Replace("0x", "", StringComparison.OrdinalIgnoreCase))
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => uint.TryParse(l, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v) ? v : (uint?)null)
            .OfType<uint>().ToHashSet();
        var all = Load(root);
        var sel = Filter(all.Where(e => ArchiveMatches(e.Archive, archive) && e.Kind == ResourceKind.Resource && e.Sub == "7a"), args).ToList();
        if (sel.Count == 0) { Console.Error.WriteLine($"No 0x7a meta resource in '{archive}'."); return 1; }
        string path = Path.Combine(root, sel[0].Archive);
        var hits = new ConcurrentBag<(string Id, uint Struct, int Offset, uint Value)>();
        Parallel.ForEach(sel, e =>
        {
            try
            {
                var r = e.Load(path, withGfx: false);
                if (!PsoDocument.IsMeta(r)) return;
                var meta = new MetaReader(r);
                foreach (var (hash, size, ptr) in meta.Blocks)
                {
                    if (r.SysOff(ptr) is not { } at) continue;
                    int structSize = Math.Max(4, meta.Struct(hash)?.Size ?? 4);
                    for (long k = 0; k + 4 <= size && at + k + 4 <= r.Sys.Length; k += 4)
                    {
                        uint v = r.U32(at + (int)k);
                        if (want.Contains(v)) hits.Add((Id(e), hash, (int)(k % structSize), v));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException) { }
        });
        var by = new JsonObject();
        foreach (var g in hits.GroupBy(h => $"{h.Struct:x8}+{h.Offset:x}").OrderByDescending(g => g.Count()))
            by[g.Key] = new JsonObject { ["count"] = g.Count(), ["examples"] = new JsonArray([.. g.Take(5).Select(h => (JsonNode)$"{h.Id}:{h.Value:x8}")]) };
        var result = new JsonObject { ["hits"] = hits.Count, ["distinct_values"] = hits.Select(h => h.Value).Distinct().Count(), ["by_struct_offset"] = by };
        Console.WriteLine(result.ToJsonString(Pretty));
        return 0;
    }

    private static IndexEntry? Resolve(List<IndexEntry> all, string id)
    {
        int at = id.LastIndexOf('@');
        if (at > 0 && ulong.TryParse(id[(at + 1)..].Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong off))
        {
            string archive = id[..at];
            return all.FirstOrDefault(e => e.Offset == off && ArchiveMatches(e.Archive, archive));
        }
        return all.FirstOrDefault(e => e.Display.Equals(id, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(e => e.Name.Equals(id, StringComparison.OrdinalIgnoreCase) && Categorizer.IsModel(e.Category))
            ?? all.FirstOrDefault(e => e.Name.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    public static JsonObject EntryJson(IndexEntry e)
    {
        var node = new JsonObject
        {
            ["id"] = Id(e),
            ["name"] = e.Name,
            ["display"] = e.Display,
            ["kind"] = e.Kind.ToString(),
            ["sub"] = e.Sub,
            ["tag"] = e.Tag,
            ["category"] = e.Category.ToString(),
            ["size"] = e.Size,
            ["streams"] = e.Streams.Length,
            ["raw"] = e.IsRaw,
        };
        if (e.HasBounds) node["bounds"] = new JsonArray(e.Bounds.X, e.Bounds.Y, e.Bounds.Z, e.Bounds.W);
        if (e.Children is { Length: > 0 } c) node["children"] = c.Length;
        if (e.Archetypes is { Length: > 0 } a) node["archetypes"] = a.Length;
        if (e.Toc is { } toc) node["toc"] = toc.ToString();
        return node;
    }

    private static int Inspect(string root, string id)
    {
        var all = Load(root);
        if (Resolve(all, id) is not { } e) { Console.Error.WriteLine($"'{id}' is not in the index."); return 1; }
        string path = Path.Combine(root, e.Archive);
        var node = EntryJson(e);
        try
        {
            if (e.Kind is ResourceKind.Resource or ResourceKind.RageObj)
            {
                var r = e.Load(path, withGfx: true);
                node["system_bytes"] = r.Sys.Length;
                node["graphics_bytes"] = r.Gfx.Length;
                if (PsoDocument.IsMeta(r))
                {
                    var meta = new MetaReader(r);
                    node["meta"] = new JsonObject
                    {
                        ["root"] = meta.RootBlock() is var (h, _) ? MetaJson.Hex(h) : null,
                        ["blocks"] = meta.Blocks.Count,
                        ["schema"] = PsoDocument.MetaSchema(meta),
                    };
                }
                else if (e.Tag == "td")
                {
                    node["textures"] = new JsonArray([.. TextureDictionary.Read(r).Values.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(t => (JsonNode)new JsonObject { ["name"] = t.Name, ["width"] = t.Width, ["height"] = t.Height, ["format"] = TtpfFormats.DxgiName(t.Dxgi) })]);
                }
                else if (Categorizer.IsModel(e.Category))
                {
                    var meshes = Drawable.ExtractMeshes(r, TextureCatalog.Build(root));
                    node["model"] = new JsonObject
                    {
                        ["meshes"] = meshes.Count,
                        ["vertices"] = meshes.Sum(m => (long)m.Positions.Count),
                        ["triangles"] = meshes.Sum(m => (long)m.Indices.Count / 3),
                        ["textures"] = new JsonArray([.. meshes.Select(m => m.TextureName ?? (m.TextureHash is { } th ? th.ToString("x16") : null)).Where(n => n is not null).Distinct().Select(n => (JsonNode)n!)]),
                    };
                }
                node["head_hex"] = Convert.ToHexString(r.Sys.AsSpan(0, Math.Min(64, r.Sys.Length))).ToLowerInvariant();
            }
            else
            {
                var data = e.ReadAll(path);
                node["head_hex"] = Convert.ToHexString(data.AsSpan(0, Math.Min(64, data.Length))).ToLowerInvariant();
                if (e.Kind == ResourceKind.Pso && PsoDocument.ToJson(data) is { } pso)
                    node["pso"] = new JsonObject
                    {
                        ["format"] = pso["format"]?.DeepClone(),
                        ["root"] = pso["root"]?["_struct"]?.DeepClone(),
                        ["structs"] = new JsonArray([.. (pso["objects"] as JsonObject ?? []).Select(o => (JsonNode)$"{o.Key} x{(o.Value as JsonArray)?.Count ?? 0}")]),
                        ["enums"] = (pso["enums"] as JsonObject)?.Count ?? 0,
                    };
                else if (e.Kind == ResourceKind.Gfx && RageForge.Gta6.Ui.ScaleformMovie.Parse(data) is { } movie)
                    node["movie"] = movie.Summary();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            node["error"] = ex.Message;
        }
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine(new JsonObject { ["ok"] = true, ["entry"] = node }.ToJsonString(Pretty));
        return 0;
    }

    private static readonly Regex NonVehicle = new("^(w_|wpn_|weapon_|prop_|p_|ped_|hei_|v_)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IEnumerable<IndexEntry>? Category(IEnumerable<IndexEntry> all, string category) => category.ToLowerInvariant() switch
    {
        "textures" => all.Where(e => e.Category == AssetCategory.TextureDicts),
        "map" => all.Where(e => e.Category is AssetCategory.World or AssetCategory.MapPlacements or AssetCategory.Interiors),
        "vehicles" => all.Where(e => e.Category is AssetCategory.Vehicles or AssetCategory.AirSea && !NonVehicle.IsMatch(e.Name)),
        "meta" => all.Where(e => e.Kind is ResourceKind.Xml or ResourceKind.Pso or ResourceKind.Rbf or ResourceKind.Text || e.Kind == ResourceKind.Resource && e.Sub == "7a" && !Categorizer.IsModel(e.Category)),
        _ => Enum.TryParse<AssetCategory>(category, true, out var c) ? all.Where(e => e.Category == c) : null,
    };

    private static int ExtractCategory(string root, string category, string output, string[] args)
    {
        var all = Load(root);
        if (Category(all, category) is not { } rows)
        {
            Console.Error.WriteLine($"Unknown category '{category}' (textures, map, vehicles, meta, {string.Join(", ", Enum.GetNames<AssetCategory>())}).");
            return 1;
        }
        var sel = Filter(rows, args).ToList();
        if (Flag(args, "--dry-run"))
        {
            Console.WriteLine($"{sel.Count:N0} entries, {sel.Sum(e => (double)e.Size) / (1 << 20):F1} MB");
            foreach (var g in sel.GroupBy(e => e.Archive)) Console.WriteLine($"  {g.Key,-50} {g.Count(),8:N0}");
            return 0;
        }
        Directory.CreateDirectory(output);
        string manifest = Path.Combine(output, "manifest.jsonl");
        var done = File.Exists(manifest)
            ? File.ReadLines(manifest).Select(l => JsonNode.Parse(l)).Where(n => n?["status"]?.GetValue<string>() == "ok").Select(n => n!["id"]!.GetValue<string>()).ToHashSet()
            : [];
        var todo = sel.Where(e => !done.Contains(Id(e))).ToList();
        var used = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var lines = new ConcurrentQueue<string>();
        int ok = 0, failed = 0, count = 0;
        var sw = Stopwatch.StartNew();
        Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(8, Environment.ProcessorCount) }, e =>
        {
            string folder = Path.Combine(output, Stem(e.Archive));
            string name = Gta6ModelExporter.FileName(e);
            string target = Path.Combine(folder, name);
            if (!used.TryAdd(target, 0))
                target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)}_{e.Offset:x}{Path.GetExtension(name)}");
            var line = new JsonObject { ["id"] = Id(e), ["name"] = e.Name, ["file"] = Path.GetRelativePath(output, target) };
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(target, e.ReadAll(Path.Combine(root, e.Archive)));
                line["status"] = "ok";
                Interlocked.Increment(ref ok);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException)
            {
                line["status"] = "error";
                line["error"] = ex.Message;
                Interlocked.Increment(ref failed);
            }
            lines.Enqueue(line.ToJsonString(Compact));
            Progress(Interlocked.Increment(ref count), todo.Count);
        });
        Console.Error.WriteLine();
        File.AppendAllLines(manifest, lines);
        Console.WriteLine($"{category}: {sel.Count:N0} selected, {done.Count:N0} already done, {ok:N0} written, {failed:N0} failed, {sw.Elapsed.TotalSeconds:F1} s -> {Path.GetFullPath(output)}");
        return failed > 0 ? 1 : 0;
    }

    private static int RawDecode(string input, string dxgiText, string widthText, string heightText, string output)
    {
        if (!uint.TryParse(dxgiText, out uint dxgi) || !uint.TryParse(widthText, out uint w) || !uint.TryParse(heightText, out uint h))
        {
            Console.Error.WriteLine("dxgi, width and height must be numbers.");
            return 1;
        }
        var fmt = TtpfFormats.FromDxgi(dxgi);
        if (fmt == TtpfFormat.Unknown) { Console.Error.WriteLine($"DXGI format {dxgi} is not supported."); return 1; }
        var data = File.ReadAllBytes(input);
        long need = fmt.ToTexel().LevelSize(w, h);
        if (data.Length < need) { Console.Error.WriteLine($"Input has {data.Length:N0} bytes, {need:N0} needed."); return 1; }
        var rgba = TexelDecoder.ToRgba(fmt.ToTexel(), data, w, h);
        File.WriteAllBytes(output, PngWriter.Write(rgba, w, h));
        Console.WriteLine($"{w} x {h} {TtpfFormats.DxgiName(dxgi)} -> {Path.GetFullPath(output)}");
        return 0;
    }
}
