/* RAGEFORGE - Meta Commands (UI, Scripts, Bench) */

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Scripts;
using RageForge.Gta6.Shaders;
using RageForge.Gta6.Text;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.Ui;
using RageForge.Gta6.World;

static partial class MetaCommands
{
    private static int? RunMore(string[] args) => args switch
    {
        ["shader-presets", var root, var output, ..] => ShaderPresetsCommand(root, output, args.Length > 3 && !args[3].StartsWith("--") ? args[3] : "common"),
        ["scaleform", var root, ..] => Scaleform(root, Positional(args, 2) ?? "data", args),
        ["fonts", var root, ..] => Fonts(root, Positional(args, 2) ?? "data", args),
        ["font-metrics", var root, var output, ..] => FontMetricsCommand(root, output, Positional(args, 3) ?? "data", args),
        ["ui-flow", var root, var output, ..] => UiFlowCommand(root, output, Positional(args, 3) ?? "data", Flag(args, "--srt")),
        ["script-docs", var root, var output, ..] => ScriptDocs(root, output, Positional(args, 3) ?? "script"),
        ["script-code", var root, var output, ..] => ScriptCode(root, output, [.. args.Skip(3).Where(a => !a.StartsWith("--"))], args),
        ["bench", var root, ..] => Bench(root, args),
        ["--bench", var root, ..] => Bench(root, args),
        _ => null,
    };

    private static string? Positional(string[] args, int index)
    {
        if (index >= args.Length || args[index].StartsWith("--")) return null;
        return index > 0 && args[index - 1] is "--name" or "--out" or "--limit" ? null : args[index];
    }

    private static (List<IndexEntry> Rows, string Path)? Archive(string root, string archive, Func<IndexEntry, bool> keep)
    {
        var all = Load(root);
        var rows = all.Where(e => ArchiveMatches(e.Archive, archive) && keep(e)).ToList();
        if (rows.Count == 0) { Console.Error.WriteLine($"Nothing to read in '{archive}'."); return null; }
        return (rows, Path.Combine(root, rows[0].Archive));
    }

    private static int ShaderPresetsCommand(string root, string output, string archive)
    {
        if (Archive(root, archive, e => e.Kind == ResourceKind.Bin && !e.IsRaw) is not var (rows, path)) return 1;
        var tables = new JsonArray();
        int presets = 0;
        foreach (var e in rows)
        {
            byte[] data;
            try { data = e.ReadAll(path); }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { continue; }
            if (!ShaderPresets.Is(data)) continue;
            List<ShaderPreset> list;
            try { list = ShaderPresets.Parse(data); }
            catch (InvalidDataException ex) { Console.Error.WriteLine($"  {Id(e)}: {ex.Message}"); continue; }
            presets += list.Count;
            var buckets = new JsonObject();
            foreach (var g in list.GroupBy(p => p.DrawBucket).OrderBy(g => g.Key)) buckets[g.Key.ToString()] = g.Count();
            var categories = new JsonObject();
            foreach (var g in list.GroupBy(p => p.Category).OrderBy(g => g.Key, StringComparer.Ordinal)) categories[g.Key] = g.Count();
            tables.Add(new JsonObject
            {
                ["id"] = Id(e),
                ["bytes"] = data.Length,
                ["presets"] = list.Count,
                ["shaders"] = list.Select(p => p.Shader).Distinct().Count(),
                ["draw_buckets"] = buckets,
                ["categories"] = categories,
                ["top_shaders"] = new JsonArray([.. list.GroupBy(p => p.Shader).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(20).Select(g => (JsonNode)new JsonArray(g.Key, g.Count()))]),
                ["list"] = new JsonArray([.. list.Select(p => (JsonNode)new JsonObject
                {
                    ["preset"] = p.Path,
                    ["raw"] = p.RawPath,
                    ["category"] = p.Category,
                    ["preset_hash"] = MetaJson.Hex(p.PresetHash),
                    ["shader"] = p.Shader,
                    ["shader_hash"] = MetaJson.Hex(p.ShaderHash),
                    ["draw_bucket"] = p.DrawBucket,
                })]),
            });
        }
        if (tables.Count == 0) { Console.Error.WriteLine($"No SPS1 table in '{archive}'."); return 1; }
        string file = Path.Combine(output, "shader_presets", "shader_presets.json");
        Write(file, tables, pretty: true);
        Console.WriteLine($"{tables.Count} SPS1 table(s), {presets:N0} presets -> {Path.GetFullPath(file)}");
        return 0;
    }

    private static List<(IndexEntry Entry, ScaleformMovie Movie)> Movies(List<IndexEntry> rows, string path)
    {
        var movies = new ConcurrentBag<(IndexEntry, ScaleformMovie)>();
        Parallel.ForEach(rows, e =>
        {
            try
            {
                if (ScaleformMovie.Parse(e.ReadAll(path)) is { } m) movies.Add((e, m));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { }
        });
        return [.. movies.OrderBy(m => m.Item1.Offset)];
    }

    private static int Scaleform(string root, string archive, string[] args)
    {
        if (Archive(root, archive, e => e.Kind == ResourceKind.Gfx) is not var (rows, path)) return 1;
        var movies = Movies(rows, path);
        Regex? rx = Option(args, "--name") is { } n ? new Regex(n, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) : null;
        bool summary = Flag(args, "--summary");
        var list = new JsonArray();
        foreach (var (e, m) in movies)
        {
            if (rx is not null && !(rx.IsMatch(e.Name) || m.RootClass is { } rc && rx.IsMatch(rc) || m.Classes.Any(c => rx.IsMatch(c.Name)) || m.Symbols.Concat(m.Exports).Any(s => rx.IsMatch(s.Name)))) continue;
            var node = m.Summary(!summary);
            node["id"] = Id(e);
            node["name"] = e.Name;
            list.Add(node);
        }
        var doc = new JsonObject
        {
            ["movies"] = movies.Count,
            ["listed"] = list.Count,
            ["classes"] = movies.Sum(m => m.Movie.Classes.Count),
            ["symbols"] = movies.Sum(m => m.Movie.Symbols.Count),
            ["exports"] = movies.Sum(m => m.Movie.Exports.Count),
            ["fonts"] = movies.Sum(m => m.Movie.Tags.Count(t => t.Code == ScaleformMovie.TagDefineFont3)),
            ["errors"] = movies.Count(m => m.Movie.Error is not null),
            ["list"] = list,
        };
        if (Option(args, "--out") is { } output)
        {
            string file = Path.Combine(output, "scaleform", "movies.json");
            Write(file, doc, pretty: true);
            Console.WriteLine($"{movies.Count:N0} movies, {list.Count:N0} listed -> {Path.GetFullPath(file)}");
        }
        else
        {
            Console.OutputEncoding = Encoding.UTF8;
            foreach (var item in list)
                Console.WriteLine($"{item!["name"],-40} {item["width"],5}x{item["height"],-5} {item["root_class"],-40} classes {item["classes"],4}  symbols {item["symbols"],4}  exports {item["exports"],4}");
            Console.WriteLine($"{movies.Count:N0} movies, {doc["classes"]:N0} classes, {doc["symbols"]} symbols, {doc["exports"]} exports, {doc["fonts"]} fonts, {doc["errors"]} with errors");
        }
        return 0;
    }

    private static int Fonts(string root, string archive, string[] args)
    {
        if (Archive(root, archive, e => e.Kind == ResourceKind.Gfx) is not var (rows, path)) return 1;
        Regex? rx = Option(args, "--name") is { } n ? new Regex(n, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) : null;
        var best = new Dictionary<string, (MovieFont Font, IndexEntry Entry, int Copies)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (e, m) in Movies(rows, path))
            foreach (var f in ScaleformFonts.Read(m))
            {
                if (f.Glyphs.Count == 0 || rx is not null && !rx.IsMatch(f.Name)) continue;
                string key = $"{f.Name}{(f.Bold ? " Bold" : "")}{(f.Italic ? " Italic" : "")}";
                if (!best.TryGetValue(key, out var old)) best[key] = (f, e, 1);
                else best[key] = f.Glyphs.Count > old.Font.Glyphs.Count ? (f, e, old.Copies + 1) : old with { Copies = old.Copies + 1 };
            }
        string? output = Option(args, "--out");
        var list = new JsonArray();
        foreach (var (key, (font, entry, copies)) in best.OrderBy(b => b.Key, StringComparer.OrdinalIgnoreCase))
        {
            var item = new JsonObject
            {
                ["font"] = key,
                ["movie"] = entry.Name,
                ["id"] = Id(entry),
                ["copies"] = copies,
                ["glyphs"] = font.Glyphs.Count,
                ["outlined"] = font.Glyphs.Count(g => g.Contours.Count > 0),
                ["ascent"] = font.Ascent,
                ["descent"] = font.Descent,
                ["leading"] = font.Leading,
            };
            if (output is not null)
            {
                string dir = Path.Combine(output, "fonts");
                Directory.CreateDirectory(dir);
                string safe = GltfWriter.SafeName(key);
                File.WriteAllBytes(Path.Combine(dir, safe + ".ttf"), ScaleformFonts.ToTrueType(font));
                Write(Path.Combine(dir, safe + ".typeface.json"), ScaleformFonts.ToTypeface(font));
                item["ttf"] = safe + ".ttf";
            }
            list.Add(item);
        }
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine(new JsonObject { ["fonts"] = list.Count, ["list"] = list }.ToJsonString(Pretty));
        if (output is not null) Console.Error.WriteLine($"{list.Count} fonts written to {Path.GetFullPath(Path.Combine(output, "fonts"))}");
        return 0;
    }

    private static int FontMetricsCommand(string root, string output, string archive, string[] args)
    {
        if (Archive(root, archive, e => e.Kind == ResourceKind.Pso || e.Kind == ResourceKind.Resource && e.Sub == "7a") is not var (rows, path)) return 1;
        var found = new ConcurrentBag<(IndexEntry Entry, string Container, FontMetricTable Table)>();
        int failures = 0;
        Parallel.ForEach(rows, e =>
        {
            try
            {
                MetaJson? json = null;
                string container;
                if (e.Kind == ResourceKind.Pso)
                {
                    if (RageForge.Gta6.World.PsoFile.Parse(e.ReadAll(path)) is not { } pso || !pso.Blocks.Any(b => b.Hash == FontMetrics.Root)) return;
                    json = new MetaJson(pso);
                    container = "pso";
                }
                else
                {
                    var r = e.Load(path, withGfx: false);
                    if (!RageForge.Gta6.Meta.PsoDocument.IsMeta(r)) return;
                    var meta = new MetaReader(r);
                    if (!meta.Has(FontMetrics.Root)) return;
                    json = new MetaJson(meta);
                    container = "0x7a";
                }
                if (FontMetrics.Read(json) is { } t) found.Add((e, container, t));
                else Interlocked.Increment(ref failures);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { Interlocked.Increment(ref failures); }
        });
        string dir = Path.Combine(output, "font_metrics");
        Directory.CreateDirectory(Path.Combine(dir, "fnt"));
        var atlases = Flag(args, "--atlas") ? FontAtlases(root) : null;
        var lines = new List<string>();
        int atlasWritten = 0;
        foreach (var (e, container, t) in found.OrderBy(f => f.Entry.Offset))
        {
            string face = $"font_{e.Offset:x}";
            string page = face + ".png";
            JsonNode? atlasInfo = null;
            if (atlases is not null && AtlasFor(atlases, t) is var (atlas, score) && score >= 0.9)
            {
                var px = atlas.Pixels;
                File.WriteAllBytes(Path.Combine(dir, "fnt", page), PngWriter.Write(px.Rgba, px.Width, px.Height));
                atlasWritten++;
                atlasInfo = new JsonObject { ["texture"] = atlas.Texture.HashHex, ["store"] = "data/ttdb/graphics/ttdb_graphics.ttpf", ["score"] = Math.Round(score, 4) };
            }
            File.WriteAllText(Path.Combine(dir, "fnt", face + ".fnt"), FontMetrics.ToBmFont(t, face, page));
            lines.Add(new JsonObject
            {
                ["id"] = Id(e),
                ["name"] = e.Name,
                ["container"] = container,
                ["line_height"] = t.LineHeight,
                ["baseline"] = t.Baseline,
                ["atlas_width"] = t.AtlasWidth,
                ["atlas_height"] = t.AtlasHeight,
                ["glyphs"] = t.Glyphs.Count,
                ["kernings"] = t.Kernings.Count,
                ["codepoint_min"] = t.CodepointMin,
                ["codepoint_max"] = t.CodepointMax,
                ["atlas"] = atlasInfo,
            }.ToJsonString(Compact));
        }
        File.WriteAllLines(Path.Combine(dir, "fonts.jsonl"), lines);
        var summary = new JsonObject
        {
            ["archive"] = rows[0].Archive,
            ["fonts"] = found.Count,
            ["pso"] = found.Count(f => f.Container == "pso"),
            ["meta"] = found.Count(f => f.Container == "0x7a"),
            ["glyphs"] = found.Sum(f => f.Table.Glyphs.Count),
            ["kernings"] = found.Sum(f => f.Table.Kernings.Count),
            ["failures"] = failures,
            ["atlases_written"] = atlasWritten,
        };
        Write(Path.Combine(dir, "summary.json"), summary, pretty: true);
        Console.WriteLine(summary.ToJsonString(Pretty));
        return 0;
    }

    private sealed record FontAtlas(TtpfTexture Texture, DecodedTexture Pixels, int[] Ink, int InkTotal);

    private static List<FontAtlas> FontAtlases(string root)
    {
        string file = Path.Combine(root, "data", "ttdb", "graphics", "ttdb_graphics.ttpf");
        if (!File.Exists(file)) { Console.Error.WriteLine($"Atlas store not found: {file}"); return []; }
        var store = TtpfStore.Open(file);
        var result = new ConcurrentBag<FontAtlas>();
        Parallel.ForEach(store.Textures.Where(t => t.Mips == 1 && TtpfFormats.FromDxgi(t.DxgiFormat) == TtpfFormat.Bc4 && t.Width >= 256), t =>
        {
            var d = TtpfDecoder.Decode(store, t);
            int w = (int)d.Width, h = (int)d.Height;
            var ink = new int[(w + 1) * (h + 1)];
            int total = 0;
            for (int y = 0; y < h; y++)
            {
                int row = 0;
                for (int x = 0; x < w; x++)
                {
                    if (d.Rgba[4 * (y * w + x)] >= 128) { row++; total++; }
                    ink[(y + 1) * (w + 1) + x + 1] = ink[y * (w + 1) + x + 1] + row;
                }
            }
            result.Add(new FontAtlas(t, d, ink, total));
        });
        return [.. result.OrderBy(a => a.Texture.Hash)];
    }

    private static int InkIn(FontAtlas a, int x0, int y0, int x1, int y1)
    {
        int w = (int)a.Pixels.Width, h = (int)a.Pixels.Height, stride = w + 1;
        x0 = Math.Clamp(x0, 0, w); x1 = Math.Clamp(x1, 0, w); y0 = Math.Clamp(y0, 0, h); y1 = Math.Clamp(y1, 0, h);
        if (x1 <= x0 || y1 <= y0) return 0;
        return a.Ink[y1 * stride + x1] - a.Ink[y0 * stride + x1] - a.Ink[y1 * stride + x0] + a.Ink[y0 * stride + x0];
    }

    private static (FontAtlas Atlas, double Score)? AtlasFor(List<FontAtlas> atlases, FontMetricTable t)
    {
        (FontAtlas, double)? best = null;
        foreach (var a in atlases)
        {
            if (a.Pixels.Width != t.AtlasWidth || a.Pixels.Height != t.AtlasHeight || a.InkTotal == 0) continue;
            var covered = new bool[t.Glyphs.Count];
            long inside = 0;
            int empty = 0;
            foreach (var g in t.Glyphs)
            {
                int n = InkIn(a, (int)MathF.Floor(g.X), (int)MathF.Floor(g.Y), (int)MathF.Ceiling(g.X + g.Width), (int)MathF.Ceiling(g.Y + g.Height));
                inside += n;
                if (n == 0 && g.Width > 4 && g.Height > 4) empty++;
            }
            double score = Math.Min(1.0, inside / (double)a.InkTotal) * (1.0 - empty / (double)Math.Max(1, t.Glyphs.Count));
            if (best is not { } b || score > b.Item2) best = (a, score);
        }
        return best;
    }

    private static int UiFlowCommand(string root, string output, string archive, bool srt)
    {
        var all = Load(root);
        var rows = all.Where(e => ArchiveMatches(e.Archive, archive) && e.Kind == ResourceKind.Rbf).ToList();
        if (rows.Count == 0) { Console.Error.WriteLine($"No RBF file in '{archive}'."); return 1; }
        string path = Path.Combine(root, rows[0].Archive);
        var movieNames = new ConcurrentBag<string>(all.Where(e => e.Kind == ResourceKind.Video).Select(e => e.Name));
        var bk2 = new Regex(@"[A-Za-z0-9_./\\-]+\.bk2", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        Parallel.ForEach(all.Where(e => ArchiveMatches(e.Archive, archive) && e.Kind is ResourceKind.Xml or ResourceKind.Text), e =>
        {
            try
            {
                foreach (Match m in bk2.Matches(Encoding.UTF8.GetString(e.ReadAll(path)))) movieNames.Add(m.Value);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { }
        });
        var movies = UiFlow.MovieNames(movieNames);
        var docs = new ConcurrentBag<(string Id, XElement Root)>();
        int failed = 0;
        Parallel.ForEach(rows, e =>
        {
            try
            {
                var xml = RbfDocument.ToXml(e.ReadAll(path));
                docs.Add((Id(e), XDocument.Parse(xml).Root!));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or RbfException or System.Xml.XmlException) { Interlocked.Increment(ref failed); }
        });
        var catalog = new UiFlowCatalog();
        foreach (var (id, xroot) in docs.OrderBy(d => d.Id, StringComparer.Ordinal)) catalog.Add(id, xroot, movies);
        catalog.Sort();
        string dir = Path.Combine(output, "ui_flow");
        Write(Path.Combine(dir, "ui_flow.json"), catalog.ToJson(), pretty: true);
        int written = 0;
        if (srt)
        {
            string sdir = Path.Combine(dir, "subtitles");
            Directory.CreateDirectory(sdir);
            foreach (var s in catalog.Subtitles.Where(s => s.Cues.Count > 0))
            {
                string name = s.TextBlock.Length > 0 ? GltfWriter.SafeName(s.TextBlock) : GltfWriter.SafeName(s.Entry.Replace('/', '_').Replace('@', '_'));
                File.WriteAllText(Path.Combine(sdir, name + ".srt"), s.ToSrt());
                written++;
            }
        }
        var summary = catalog.Summary();
        summary["rbf_failed"] = failed;
        summary["srt_written"] = written;
        Console.WriteLine(summary.ToJsonString(Pretty));
        return 0;
    }

    private static int ScriptDocs(string root, string output, string archive)
    {
        if (Archive(root, archive, e => e.Kind == ResourceKind.Pso) is not var (rows, path)) return 1;
        string dir = Path.Combine(output, "script_docs", Stem(rows[0].Archive));
        Directory.CreateDirectory(dir);
        var lines = new ConcurrentBag<(ulong Offset, string Line)>();
        int skipped = 0;
        Parallel.ForEach(rows, e =>
        {
            try
            {
                if (RageForge.Gta6.World.PsoFile.Parse(e.ReadAll(path)) is not { } pso || ScriptDocument.ToXml(pso) is not var (xml, stats)) { Interlocked.Increment(ref skipped); return; }
                string file = $"{e.Offset:x}.xml";
                File.WriteAllText(Path.Combine(dir, file), xml);
                lines.Add((e.Offset, new JsonObject
                {
                    ["id"] = Id(e),
                    ["file"] = file,
                    ["root"] = stats.Root,
                    ["elements"] = stats.Elements,
                    ["attributes"] = stats.Attributes,
                    ["names_resolved"] = stats.NamesResolved,
                    ["names_total"] = stats.NamesTotal,
                    ["strings_resolved"] = stats.StringsResolved,
                    ["strings_total"] = stats.StringsTotal,
                }.ToJsonString(Compact)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { Interlocked.Increment(ref skipped); }
        });
        File.WriteAllLines(Path.Combine(dir, "index.jsonl"), lines.OrderBy(l => l.Offset).Select(l => l.Line));
        Console.WriteLine($"{rows.Count:N0} PSO files, {lines.Count:N0} documents converted, {skipped:N0} not documents -> {Path.GetFullPath(dir)}");
        return 0;
    }

    private static int ScriptCode(string root, string output, List<string> archives, string[] args)
    {
        if (archives.Count == 0) archives = ["script", "pack/story000/story000_script.rpf"];
        var all = Load(root);
        string dir = Path.Combine(output, "script_code");
        Directory.CreateDirectory(dir);
        var lines = new List<string>();
        int scanned = 0, decoded = 0;
        bool strings = Flag(args, "--strings");
        foreach (string archive in archives)
        {
            var rows = all.Where(e => ArchiveMatches(e.Archive, archive) && e.Kind == ResourceKind.Resource && e.Sub == "59").ToList();
            if (rows.Count == 0) { Console.Error.WriteLine($"No compiled script (resource 0x59) indexed in '{archive}'."); continue; }
            string path = Path.Combine(root, rows[0].Archive);
            var found = new ConcurrentBag<(ulong Offset, string Line)>();
            Parallel.ForEach(rows, e =>
            {
                Interlocked.Increment(ref scanned);
                try
                {
                    var r = e.Load(path, withGfx: false);
                    if (ScriptProgram.Parse(r) is not { } s) return;
                    Interlocked.Increment(ref decoded);
                    var node = new JsonObject
                    {
                        ["id"] = Id(e),
                        ["name"] = e.Name,
                        ["script"] = MetaJson.Hex(s.Id),
                        ["name_hash"] = MetaJson.Hex(s.NameHash),
                        ["resolved"] = RageForge.Gta6.Names.NameDictionary.Current.Lookup(s.NameHash),
                        ["version"] = s.Version,
                        ["types"] = s.TypeCount,
                        ["natives"] = s.NativeCount,
                        ["code_bytes"] = s.CodeSize,
                        ["data_bytes"] = s.DataSize,
                        ["statics_bytes"] = s.StaticsSize,
                        ["globals_bytes"] = s.GlobalsSize,
                        ["executable_rva"] = $"0x{s.ExecutableRva:x}",
                        ["modules"] = new JsonArray([.. s.Modules.Select(m => (JsonNode)new JsonObject { ["name_hash"] = MetaJson.Hex(m.NameHash), ["script"] = MetaJson.Hex(m.Script), ["first_type"] = m.FirstType, ["end_type"] = m.EndType })]),
                    };
                    if (strings) node["strings"] = new JsonArray([.. s.DataStrings(r).Select(x => (JsonNode)new JsonArray(x.Offset, x.Text))]);
                    found.Add((e.Offset, node.ToJsonString(Compact)));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException) { }
            });
            lines.AddRange(found.OrderBy(f => f.Offset).Select(f => f.Line));
        }
        File.WriteAllLines(Path.Combine(dir, "index.jsonl"), lines);
        Console.WriteLine($"{scanned:N0} script resources, {decoded:N0} headers decoded -> {Path.GetFullPath(Path.Combine(dir, "index.jsonl"))}");
        return decoded > 0 ? 0 : 1;
    }

    private struct Checksum
    {
        private ulong _value;

        public static Checksum New() => new() { _value = 0xcbf2_9ce4_8422_2325 };

        public void Add(ulong w) => _value = (_value ^ w) * 0x0000_0100_0000_01b3;

        public void Add(ReadOnlySpan<byte> b)
        {
            Add((ulong)b.Length);
            int i = 0;
            for (; i + 8 <= b.Length; i += 8) Add(System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(b[i..]));
            for (; i < b.Length; i++) Add(b[i]);
        }

        public readonly string Hex => _value.ToString("x16");
    }

    private static int Bench(string root, string[] args)
    {
        var parts = (Option(args, "--parts") ?? "index,search,textures,models").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int mb = IntOption(args, "--mb") ?? 1024;
        int count = IntOption(args, "--count") ?? 192;
        int models = IntOption(args, "--models") ?? 8;
        var result = new JsonObject();
        var total = Stopwatch.StartNew();
        var sw = Stopwatch.StartNew();
        var all = Load(root);
        if (all.Count == 0) return 1;
        result["index_load"] = new JsonObject { ["entries"] = all.Count, ["seconds"] = sw.Elapsed.TotalSeconds };

        if (parts.Contains("index"))
        {
            string archive = Option(args, "--archive") is { } a ? Path.Combine(root, all.First(e => ArchiveMatches(e.Archive, a)).Archive)
                : GameIndexer.FindFiles(root, "*.rpf").OrderByDescending(f => new FileInfo(f).Length).First();
            sw.Restart();
            var carved = Rpf9Carver.ScanArchive(archive, null, (ulong)mb << 20);
            var sum = Checksum.New();
            foreach (var c in carved.OrderBy(c => c.Offset)) { sum.Add(c.Offset); sum.Add((ulong)c.Streams.Count); }
            result["index"] = new JsonObject { ["archive"] = Path.GetRelativePath(root, archive), ["mb"] = mb, ["entries"] = carved.Count, ["seconds"] = sw.Elapsed.TotalSeconds, ["checksum"] = sum.Hex };
        }
        if (parts.Contains("search"))
        {
            sw.Restart();
            var sum = Checksum.New();
            int hits = 0;
            foreach (string q in new[] { "car", "ped", "hair", "door", "tree", "_lod", "int_", "veh" })
                foreach (var e in all.Where(e => e.Name.Contains(q, StringComparison.OrdinalIgnoreCase))) { hits++; sum.Add(e.Offset); }
            result["search"] = new JsonObject { ["queries"] = 8, ["hits"] = hits, ["seconds"] = sw.Elapsed.TotalSeconds, ["checksum"] = sum.Hex };
        }
        if (parts.Contains("textures"))
        {
            var dicts = Spread(all.Where(e => e.Tag == "td").OrderBy(e => e.Archive, StringComparer.Ordinal).ThenBy(e => e.Offset).ToList(), count);
            sw.Restart();
            var sums = new ulong[dicts.Count];
            long pixels = 0;
            int textures = 0;
            Parallel.For(0, dicts.Count, i =>
            {
                var e = dicts[i];
                var sum = Checksum.New();
                try
                {
                    var r = e.Load(Path.Combine(root, e.Archive), withGfx: true);
                    foreach (var t in TextureDictionary.Read(r).OrderBy(t => t.Key).Select(t => t.Value))
                        if (t.Decode() is { } d) { sum.Add(d.Rgba); Interlocked.Add(ref pixels, (long)d.Width * d.Height); Interlocked.Increment(ref textures); }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException) { }
                sums[i] = ulong.Parse(sum.Hex, System.Globalization.NumberStyles.HexNumber);
            });
            var total2 = Checksum.New();
            foreach (ulong s in sums) total2.Add(s);
            result["textures"] = new JsonObject { ["dictionaries"] = dicts.Count, ["textures"] = textures, ["megapixels"] = pixels / 1e6, ["seconds"] = sw.Elapsed.TotalSeconds, ["checksum"] = total2.Hex };
        }
        if (parts.Contains("models"))
        {
            var picks = Spread(all.Where(e => Categorizer.IsModel(e.Category) && e.Kind == ResourceKind.RageObj).OrderBy(e => e.Archive, StringComparer.Ordinal).ThenBy(e => e.Offset).ToList(), models);
            var catalog = TextureCatalog.Build(root);
            sw.Restart();
            var sum = Checksum.New();
            long vertices = 0;
            foreach (var e in picks)
            {
                try
                {
                    var meshes = Drawable.ExtractMeshes(e.Load(Path.Combine(root, e.Archive), withGfx: true), catalog);
                    foreach (var m in meshes)
                    {
                        vertices += m.Positions.Count;
                        sum.Add((ulong)m.Positions.Count);
                        sum.Add((ulong)m.Indices.Count);
                        foreach (int index in m.Indices) sum.Add((ulong)index);
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException) { }
            }
            result["models"] = new JsonObject { ["models"] = picks.Count, ["vertices"] = vertices, ["seconds"] = sw.Elapsed.TotalSeconds, ["checksum"] = sum.Hex };
        }
        result["seconds"] = total.Elapsed.TotalSeconds;
        Console.WriteLine(result.ToJsonString(Pretty));
        return 0;
    }

    private static List<T> Spread<T>(List<T> items, int n)
    {
        if (items.Count <= n) return items;
        return [.. Enumerable.Range(0, n).Select(i => items[(int)((long)i * items.Count / n)])];
    }
}
