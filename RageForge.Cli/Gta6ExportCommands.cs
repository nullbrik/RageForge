/* RAGEFORGE - GTA VI Export Commands */

using System.Diagnostics;
using RageForge.Gta5.Models;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Export;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

static class Gta6ExportCommands
{
    public static int? Run(string[] args)
    {
        try
        {
            return args switch
            {
                ["export", var root, var name, var outDir, ..] => Export(root, name, outDir, args[4..]),
                ["extract", var root, var filter, var outDir] => Extract(root, filter, outDir),
                ["export-all", var root, var filter, var outDir] => ExportAll(root, filter, outDir),
                ["textures", var root, var name] => Textures(root, name, null, false),
                ["textures", var root, var name, var outDir, ..] => Textures(root, name, outDir, args.Contains("--dds")),
                ["audio", var root, var name] => Audio(root, name, null),
                ["audio", var root, var name, var outDir] => Audio(root, name, outDir),
                ["ttpf", "export", var store, var outDir, ..] => StoreTextures(store, outDir, args.Contains("--dds"), args.Skip(4).FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))),
                _ => null,
            };
        }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    public static void PrintUsage()
    {
        Console.WriteLine("Export:");
        Console.WriteLine("  rageforge export <gameRoot> <name> <outDir> [--model] [--parts] [--textures] [--raw]");
        Console.WriteLine("                                                   Export a model, or a character with its default outfit (default: --model)");
        Console.WriteLine("      [--obj | --obj-only] [--lod 0|1|2|3|0,2|all] [--tint <row>] [--no-layers]");
        Console.WriteLine("      character: [--body-shape <control=value,...>] [--body-shape-preset <name|list|none>] [--pose <preset|arm_l=raise/swing,...>]");
        Console.WriteLine("                 [--expr <control=weight,...>|list] [--no-morphs] [--head-skin <n>] [--clip <dictionary>/<clip>]... [--anim-only] [--in-place]");
        Console.WriteLine("  rageforge extract <gameRoot> <name|filter|archive> <outDir>  Copy indexed files as they are");
        Console.WriteLine("  rageforge export-all <gameRoot> <name|filter|archive> <outDir>  Export matching files converted: models as GLB with PNG textures, others as is");
        Console.WriteLine("  rageforge textures <gameRoot> <name> [outDir]    List or export the textures of a texture dictionary or model as PNG");
        Console.WriteLine("  rageforge ttpf export <store.ttpf> <outDir> [hash] [--dds]  Export the textures of a store as PNG (and DDS)");
        Console.WriteLine("  rageforge audio <gameRoot> <name> [outDir]       List or export the tracks of an audio bank as WAV");
        Console.WriteLine("  rageforge anim <gameRoot> <dictionary> <outDir>  Export a clip dictionary as animated glTF");
        Console.WriteLine("  rageforge cutscene <gameRoot> <scene> <outDir>   Export a cutscene with its actors, props and cameras");
        Console.WriteLine("  rageforge heightmap <gameRoot> <out.png>         Export the world height map");
        Console.WriteLine("  rageforge roads <gameRoot> <out.glb>             Export the road network coloured by speed limit");
    }

    private static List<IndexEntry> Load(string root)
    {
        var all = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (all.Count == 0)
            throw new InvalidOperationException($"No index for '{root}'. Run 'rageforge index {root}' first.");
        return all;
    }

    private static IndexEntry? Find(List<IndexEntry> all, string name, Func<IndexEntry, bool>? accept = null)
    {
        accept ??= _ => true;
        return all.FirstOrDefault(e => e.Display.Equals(name, StringComparison.OrdinalIgnoreCase) && accept(e))
            ?? all.Where(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && Categorizer.IsModel(e.Category) && accept(e)).MaxBy(e => e.Size)
            ?? all.Where(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && accept(e)).MaxBy(e => e.Size);
    }

    private static (Gta5ModelExport What, Gta6ExportOptions Options) Options(string[] options)
    {
        var what = Gta5ModelExport.None;
        var o = new Gta6ExportOptions();
        var clips = new List<string>();
        string Next(ref int i)
        {
            if (i + 1 >= options.Length) throw new InvalidOperationException($"{options[i]} needs a value");
            return options[++i];
        }
        int Number(ref int i)
        {
            string name = options[i], text = Next(ref i);
            return int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : throw new InvalidOperationException($"{name} expects a number, got '{text}'");
        }
        for (int i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--model": what |= Gta5ModelExport.Model; break;
                case "--parts": what |= Gta5ModelExport.Parts; break;
                case "--textures": what |= Gta5ModelExport.Textures; break;
                case "--raw": what |= Gta5ModelExport.Raw; break;
                case "--obj": o = o with { Obj = true }; break;
                case "--obj-only": o = o with { ObjOnly = true }; break;
                case "--lod":
                {
                    var (lods, all) = Gta6ExportOptions.ParseLods(Next(ref i));
                    o = o with { Lods = lods, AllLods = all };
                    break;
                }
                case "--tint": o = o with { TintRow = Number(ref i) }; break;
                case "--no-layers": o = o with { Layers = false }; break;
                case "--body-shape": o = o with { BodyShape = Next(ref i) }; break;
                case "--body-shape-preset": o = o with { BodyPreset = Next(ref i) }; break;
                case "--pose": o = o with { Pose = Next(ref i) }; break;
                case "--expr":
                {
                    string text = Next(ref i);
                    o = text.Equals("list", StringComparison.OrdinalIgnoreCase)
                        ? o with { Expressions = new Dictionary<string, float> { ["list"] = 0 } }
                        : o with { Expressions = Gta6ExportOptions.Weights(text) };
                    break;
                }
                case "--no-morphs": o = o with { Morphs = false }; break;
                case "--head-skin": o = o with { HeadSkin = Number(ref i) }; break;
                case "--clip": clips.AddRange(Next(ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "--anim-only": o = o with { AnimOnly = true }; break;
                case "--in-place": o = o with { InPlace = true }; break;
                default: throw new InvalidOperationException($"unknown option {options[i]}");
            }
        }
        o = o with { Clips = clips };
        return (what == Gta5ModelExport.None ? Gta5ModelExport.Model : what, o);
    }

    private static int ExportCharacter(Gta6PedKit kit, RageForge.Gta6.Peds.PedCharacter character, string root, string outDir, Gta5ModelExport what, Gta6ExportOptions options,
        IProgress<string> progress, out Gta5ExportResult result)
    {
        result = new Gta5ExportResult(0, 0);
        if (options.BodyPreset is { } p && p.Equals("list", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var preset in kit.BodyRigs?.Presets ?? [])
                Console.WriteLine($"{preset.Key,-48} {string.Join(", ", preset.Controls.Where(c => c.Value != 0).Select(c => $"{c.Control}={c.Value:0.###}"))}");
            return 0;
        }
        var catalog = TextureCatalog.Build(root);
        var bodies = kit.Bodies();
        if (options.Expressions.ContainsKey("list"))
        {
            var ped = kit.Assemble(character, catalog);
            var look = Gta6PedLook.Prepare(ped, Gta6Glb.PedRig(ped, bodies), bodies, kit, options with { Expressions = new Dictionary<string, float>() });
            if (look.Expressions is not { } er)
            {
                Console.Error.WriteLine($"{character.Name}: no facial expression rig.");
                return 1;
            }
            foreach (var c in er.Controls.Concat(er.PoseControls)) Console.WriteLine(c);
            return 0;
        }
        IReadOnlyList<int> levels = options.AllLods ? [.. Enumerable.Range(0, kit.LodCount(character))] : options.Lods ?? [0];
        if (levels.Count == 0) levels = [0];
        int files = 0, failed = 0;
        foreach (int lod in levels)
        {
            var ped = kit.Assemble(character, catalog, lod);
            string suffix = levels.Count > 1 || lod != 0 ? $"_lod{lod}" : "";
            var r = Gta6ModelExporter.ExportPed(ped, root, bodies, outDir, what, progress, CancellationToken.None, options, kit, catalog, suffix);
            files += r.Files;
            failed += r.Failed;
        }
        result = new Gta5ExportResult(files, failed);
        return -1;
    }

    private static int Export(string root, string name, string outDir, string[] options)
    {
        var (what, exportOptions) = Options(options);
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        try
        {
            var all = Load(root);
            var sw = Stopwatch.StartNew();
            var progress = new Progress<string>(Console.Error.WriteLine);
            var entry = Find(all, name);
            bool model = entry is not null && Categorizer.IsModel(entry.Category);
            Gta6PedKit? kit = null;
            RageForge.Gta6.Peds.PedCharacter? character = null;
            if (!model || RageForge.Gta6.Peds.PedLibrary.Find(RageForge.Gta6.Peds.PedLibrary.Build(all), name) is { Pieces.Count: > 1 })
            {
                kit = Gta6PedKit.Load(root, all);
                character = kit.Find(name) ?? (entry is not null && Gta6ModelExporter.IsWardrobe(entry) ? kit.OfWardrobe(entry) : null);
            }
            Gta5ExportResult result;
            string label;
            if (kit is not null && character is not null)
            {
                int code = ExportCharacter(kit, character, root, outDir, what, exportOptions, progress, out result);
                if (code >= 0) return code;
                label = $"{character.Name} ({character.KindLabel}, {character.Pieces.Count} parts)";
            }
            else if (entry is not null && model)
            {
                var catalog = TextureCatalog.Build(root);
                if (what.HasFlag(Gta5ModelExport.Parts))
                    Console.Error.WriteLine($"{entry.Display} is a single model: --parts applies to characters only.");
                if (exportOptions.Shaped)
                    Console.Error.WriteLine($"{entry.Display} is a single model: body shape, pose, expressions, head skin and clips apply to characters only.");
                result = Gta6ModelExporter.Export(entry, root, catalog, Gta6ModelExporter.SkeletonReference(root, all, entry), outDir, what, progress, CancellationToken.None,
                    VehicleAttachments(root, all), exportOptions);
                label = entry.Display;
            }
            else
            {
                Console.Error.WriteLine($"No model or character named '{name}'. Try 'rageforge search' or 'rageforge peds'.");
                return 1;
            }
            Console.WriteLine($"{label}: {result.Files:N0} files written to {Path.GetFullPath(outDir)} in {sw.Elapsed.TotalSeconds:F1} s{(result.Failed > 0 ? $", {result.Failed} failed" : "")}");
            return result.Failed > 0 ? 1 : 0;
        }
        finally
        {
            RageForge.Gta6.Rpf9.TocCipher.Shutdown();
        }
    }

    private static MeshAttachments VehicleAttachments(string root, List<IndexEntry> all)
    {
        var data = new Lazy<RageForge.Gta6.Vehicles.VehicleData?>(() => RageForge.Gta6.Vehicles.VehicleData.Load(all, root));
        var paint = new Lazy<RageForge.Gta6.Vehicles.VehiclePaint>(() => RageForge.Gta6.Vehicles.VehiclePaint.Load(all, root));
        var models = new Lazy<ModelLookup>(() => ModelLookup.Build(all));
        return (entry, body, catalog, meshes) =>
        {
            if (entry.Category != AssetCategory.Vehicles || data.Value is not { } vehicles) return [];
            RageForge.Gta6.Vehicles.VehicleAssembler.Paint(meshes, entry.Name, vehicles, paint.Value);
            return RageForge.Gta6.Vehicles.VehicleAssembler.Wheels(body, entry.Name, vehicles, models.Value, root, catalog);
        };
    }

    private static int ExportAll(string root, string filter, string outDir)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        try
        {
            var all = Load(root);
            var files = Select(all, filter);
            if (files.Count == 0) { Console.Error.WriteLine($"Nothing matches '{filter}'."); return 1; }
            var models = files.Where(e => Categorizer.IsModel(e.Category) && e.Tag is "dr" or "ft" or null).ToList();
            var sw = Stopwatch.StartNew();
            var catalog = TextureCatalog.Build(root);
            var attachments = VehicleAttachments(root, all);
            int written = 0, failed = 0, done = 0;
            foreach (var e in models)
            {
                Console.Error.WriteLine($"[{++done}/{models.Count}] {e.Display}");
                try
                {
                    var r = Gta6ModelExporter.Export(e, root, catalog, Gta6ModelExporter.SkeletonReference(root, all, e), outDir, Gta5ModelExport.Model | Gta5ModelExport.Textures,
                        new Progress<string>(_ => { }), CancellationToken.None, attachments);
                    written += r.Files;
                    failed += r.Failed;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or InvalidOperationException or ArgumentException)
                {
                    Console.Error.WriteLine($"  ! {e.Display}: {ex.Message}");
                    failed++;
                }
            }
            var others = files.Except(models).ToList();
            if (others.Count > 0)
            {
                var (ok, bad) = Copy(root, others, outDir);
                written += ok;
                failed += bad;
            }
            Console.WriteLine($"{models.Count:N0} models and {others.Count:N0} other files: {written:N0} files written to {Path.GetFullPath(outDir)} in {sw.Elapsed.TotalSeconds:F1} s{(failed > 0 ? $", {failed} failed" : "")}");
            return failed > 0 ? 1 : 0;
        }
        finally
        {
            RageForge.Gta6.Rpf9.TocCipher.Shutdown();
        }
    }

    private static List<IndexEntry> Select(List<IndexEntry> all, string filter)
    {
        if (Find(all, filter) is { } one && (one.Display.Equals(filter, StringComparison.OrdinalIgnoreCase) || one.Name.Equals(filter, StringComparison.OrdinalIgnoreCase)))
            return [one];
        if (all.Any(e => e.Archive.Equals(filter, StringComparison.OrdinalIgnoreCase)))
            return [.. all.Where(e => e.Archive.Equals(filter, StringComparison.OrdinalIgnoreCase))];
        return [.. all.Where(e => e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))];
    }

    private static int Extract(string root, string filter, string outDir)
    {
        var all = Load(root);
        var files = Select(all, filter);
        if (files.Count == 0) { Console.Error.WriteLine($"Nothing matches '{filter}'."); return 1; }
        var (ok, failed) = Copy(root, files, outDir);
        Console.WriteLine($"{ok:N0} files extracted to {Path.GetFullPath(outDir)}{(failed > 0 ? $", {failed} failed" : "")}");
        return failed > 0 ? 1 : 0;
    }

    private static (int Ok, int Failed) Copy(string root, List<IndexEntry> files, string outDir)
    {
        if (files.Count == 0) return (0, 0);
        int ok = 0, failed = 0;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in files)
        {
            var name = Gta6ModelExporter.FileName(e);
            var folder = files.Count == 1 ? outDir : Path.Combine(outDir, RageForge.Gta5.Writers.GltfWriter.SafeName(Path.GetFileNameWithoutExtension(e.Archive)));
            var target = Path.Combine(folder, name);
            if (!used.Add(target))
                target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)}_{e.Offset:x}{Path.GetExtension(name)}");
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(target, e.ReadAll(Path.Combine(root, e.Archive)));
                ok++;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or InvalidOperationException)
            {
                Console.Error.WriteLine($"  ! {e.Display}: {ex.Message}");
                failed++;
            }
        }
        return (ok, failed);
    }

    private static int Textures(string root, string name, string? outDir, bool dds)
    {
        var all = Load(root);
        if (Find(all, name, e => e.Tag == "td" || Categorizer.IsModel(e.Category)) is not { } entry)
        {
            Console.Error.WriteLine($"No texture dictionary or model named '{name}'.");
            return 1;
        }
        var resource = entry.Load(Path.Combine(root, entry.Archive), withGfx: true);
        if (entry.Tag == "td")
        {
            var textures = TextureDictionary.Read(resource).Values.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var t in textures)
                Console.WriteLine($"{t.Name,-48} {t.Width,5} x {t.Height,-5} {TtpfFormats.DxgiName(t.Dxgi)}");
            if (outDir is null) return 0;
            if (dds) Console.Error.WriteLine("DDS is only written for texture stores (rageforge ttpf export).");
            var result = Gta6MediaExporter.ExportDictionaryTextures(resource, outDir, Console.Error.WriteLine);
            Console.WriteLine($"{result.Written} textures written to {Path.GetFullPath(outDir)}{(result.Failed > 0 ? $", {result.Failed} failed" : "")}");
            return result.Failed > 0 ? 1 : 0;
        }
        var catalog = TextureCatalog.Build(root);
        var meshes = Drawable.ExtractMeshes(resource, catalog);
        var used = meshes.SelectMany(m => new[] { (m, m.Texture, ""), (m, m.NormalMap, "_n"), (m, m.SpecularMap, "_s") })
            .Where(x => x.Item2 is { Width: > 0 })
            .DistinctBy(x => Gta6Glb.TextureName(x.m, x.Item3), StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var (m, t, suffix) in used)
            Console.WriteLine($"{Gta6Glb.TextureName(m, suffix),-48} {t!.Value.Width,5} x {t.Value.Height,-5}");
        if (outDir is null) return 0;
        if (dds) Console.Error.WriteLine("DDS is only written for texture stores (rageforge ttpf export).");
        var export = Gta6ModelExporter.Export(entry, root, catalog, _ => null, outDir, Gta5ModelExport.Textures, new Progress<string>(Console.Error.WriteLine), CancellationToken.None);
        Console.WriteLine($"{export.Files} textures written to {Path.GetFullPath(outDir)}{(export.Failed > 0 ? $", {export.Failed} failed" : "")}");
        return export.Failed > 0 ? 1 : 0;
    }

    private static int StoreTextures(string path, string outDir, bool dds, string? hash)
    {
        if (!File.Exists(path)) { Console.Error.WriteLine($"File not found: {path}"); return 1; }
        var store = TtpfStore.Open(path);
        var textures = store.Textures.Where(t => hash is null || t.HashHex.Contains(hash, StringComparison.OrdinalIgnoreCase)).ToList();
        var result = Gta6MediaExporter.ExportStoreTextures(store, textures, outDir, dds, Console.Error.WriteLine);
        Console.WriteLine($"{textures.Count - result.Failed} of {textures.Count} textures ({result.Written} files) written to {Path.GetFullPath(outDir)}{(result.Failed > 0 ? $", {result.Failed} failed" : "")}");
        return result.Failed > 0 ? 1 : 0;
    }

    private static int Audio(string root, string name, string? outDir)
    {
        var all = Load(root);
        if (Find(all, name, e => e.Kind == ResourceKind.Audio) is not { } entry)
        {
            Console.Error.WriteLine($"No audio bank named '{name}'.");
            return 1;
        }
        var tracks = Gta6MediaExporter.DecodeAudio(entry.ReadAll(Path.Combine(root, entry.Archive)));
        Console.WriteLine($"{entry.Display}: {tracks.Count} track(s)");
        for (int i = 0; i < tracks.Count; i++)
            Console.WriteLine($"  {i,3}  {tracks[i].Channels} ch  {tracks[i].SampleRate,6} Hz  {tracks[i].Seconds,7:F2} s");
        if (outDir is null) return 0;
        int written = Gta6MediaExporter.WriteWav(tracks, entry.Name, outDir);
        Console.WriteLine($"{written} WAV written to {Path.GetFullPath(outDir)}");
        return 0;
    }
}
