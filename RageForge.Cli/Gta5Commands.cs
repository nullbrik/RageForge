/* RAGEFORGE - GTA V Commands */

using System.Diagnostics;
using RageForge.Gta5;
using RageForge.Gta5.Audio;
using RageForge.Gta5.Maps;
using RageForge.Gta5.Models;
using RageForge.Gta5.Writers;
using RageForge.Gta5.Resources;
using RageForge.Gta5.Rpf7;

static class Gta5Commands
{
    public static int? Run(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args is not ["gtav", .. var rest])
            return null;
        try
        {
            return rest switch
            {
                ["magic", var path] => Magic(path),
                ["keys", var root] => Keys(root),
                ["archives", var root] => Archives(root),
                ["ls", var root, ..] => List(root, rest.Length >= 3 ? rest[2] : "", Count(rest, 3, 200)),
                ["find", var root, var text, ..] => Find(root, text, Count(rest, 3, 100)),
                ["extract", var root, var path, var outDir] => Extract(root, path, outDir),
                ["textures", var root, var path, "--check"] => CheckTextures(root, path),
                ["models", var root, var path, "--check"] => CheckModels(root, path),
                ["audio", var root, var path, "--check"] => CheckAudio(root, path),
                ["maps", var root, "--index"] => IndexMaps(root),
                ["maps", var root, "--at", var x, var y, ..] => MapsAt(root, float.Parse(x, System.Globalization.CultureInfo.InvariantCulture),
                    float.Parse(y, System.Globalization.CultureInfo.InvariantCulture), rest.Length > 5 ? float.Parse(rest[5], System.Globalization.CultureInfo.InvariantCulture) : 60f),
                ["maps", var root, var path, "--check"] => CheckMaps(root, path),
                ["maps", var root, var path] => Maps(root, path),
                ["export-all", var root, var path, var outDir] => ExportAll(root, path, outDir),
                ["world-export", var root, var x, var y, var r, var output, ..] => WorldExport(root, Number(x), Number(y), Number(r), output, rest.Contains("--dlc")),
                ["export", var root, var name, var outDir, ..] => ExportModel(root, name, outDir, rest[4..]),
                ["ped", var root, var name, var outDir, ..] => ExportModel(root, name, outDir, rest[4..]),
                ["audio", var root, var path] => Audio(root, path, null),
                ["audio", var root, var path, var outDir] => Audio(root, path, outDir),
                ["models", var root, var path] => Models(root, path),
                ["textures", var root, var path] => Textures(root, path, null, false),
                ["textures", var root, var path, var outDir, ..] => Textures(root, path, outDir, rest.Contains("--dds")),
                _ => Usage(),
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
        Console.WriteLine("GTA V (RPF7):");
        Console.WriteLine("  rageforge gtav magic <key dll|magic.dat>   Set the key material source");
        Console.WriteLine("  rageforge gtav keys <gameRoot>                         Load and check the keys");
        Console.WriteLine("  rageforge gtav archives <gameRoot>                     Every archive, nested ones included");
        Console.WriteLine("  rageforge gtav ls <gameRoot> [path] [n]                List files under a path");
        Console.WriteLine("  rageforge gtav find <gameRoot> <text> [n]              Search files by name");
        Console.WriteLine("  rageforge gtav extract <gameRoot> <path> <outDir>      Extract a file or a whole folder");
        Console.WriteLine("  rageforge gtav textures <gameRoot> <ytd> [outDir] [--dds]  List or export a texture dictionary as PNG (and DDS)");
        Console.WriteLine("  rageforge gtav textures <gameRoot> <path> --check      Decode every .ytd under a path and report failures");
        Console.WriteLine("  rageforge gtav models <gameRoot> <ydr|yft|ydd>         Describe the meshes and textures of a model");
        Console.WriteLine("  rageforge gtav models <gameRoot> <path> --check        Read every model under a path and report failures");
        Console.WriteLine("  rageforge gtav audio <gameRoot> <awc> [outDir]         List or export the tracks of an .awc as WAV");
        Console.WriteLine("  rageforge gtav audio <gameRoot> <path> --check         Decode every .awc under a path and report failures");
        Console.WriteLine("  rageforge gtav maps <gameRoot> <ymap|ytyp>             Describe the entities of a map or the archetypes of a map type");
        Console.WriteLine("  rageforge gtav maps <gameRoot> --index                 Index every map placement by level of detail and report the cells");
        Console.WriteLine("  rageforge gtav maps <gameRoot> --at <x> <y> [radius]   List the placements around a point with their LOD cell and model");
        Console.WriteLine("  rageforge gtav maps <gameRoot> <path> --check          Read every .ymap and .ytyp under a path and resolve their models");
        Console.WriteLine("  rageforge gtav export <gameRoot> <name|path> <outDir> [--model] [--parts] [--textures] [--raw]");
        Console.WriteLine("                                                         Export a ped, prop or any model (default: --model)");
        Console.WriteLine("  rageforge gtav export-all <gameRoot> <path> <outDir>   Export a file or folder converted: models as GLB, textures as PNG, audio as WAV");
        Console.WriteLine("  rageforge gtav world-export <gameRoot> <x> <y> <radius> <out.glb> [--dlc]  Export the map area around a point as one GLB");
    }

    private static float Number(string text) => float.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static int ExportAll(string root, string path, string outDir)
    {
        var keys = Gta5Game.LoadKeys(root);
        using var fs = OpenFs(root);
        List<Gta5File> files = fs.Find(path) is { Entry.IsArchive: false } one ? [one] : fs.Under(path).Where(f => !f.Entry.IsArchive).ToList();
        if (files.Count == 0) { Console.Error.WriteLine($"Nothing matches '{path}'."); return 1; }
        var trimmed = path.Replace('/', '\\').Trim('\\');
        var baseDir = files.Count == 1 && files[0].Path.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(trimmed) ?? "" : trimmed;
        var jobs = files.Select(f => (f, f.Path[Math.Min(baseDir.Length, f.Path.Length)..].TrimStart('\\'))).ToList();
        var resolver = new Gta5ModelResolver(fs, Gta5ModelResolver.IndexDictionaries(fs.Files.Where(f => !f.Entry.IsArchive)));
        var sw = Stopwatch.StartNew();
        var result = Gta5BatchExporter.Export(resolver, keys, jobs, outDir, new Progress<string>(Console.Error.WriteLine));
        Console.WriteLine($"{jobs.Count:N0} files: {result.Files:N0} written to {Path.GetFullPath(outDir)} in {sw.Elapsed.TotalSeconds:F1} s{(result.Failed > 0 ? $", {result.Failed} failed" : "")}");
        return result.Failed > 0 ? 1 : 0;
    }

    private static int WorldExport(string root, float x, float y, float radius, string output, bool dlc)
    {
        using var fs = OpenFs(root);
        var sw = Stopwatch.StartNew();
        var world = Gta5World.Build(fs.Files.ToList(), new Progress<string>(_ => { }), default, dlc);
        Console.Error.WriteLine($"map index built in {sw.Elapsed.TotalSeconds:F1} s");
        var loader = new RageForge.Gui.Sources.Gta5WorldLoader(world, RageForge.Gta6.Export.SceneGlbExporter.TextureSize);
        var (scene, stats) = loader.Export(new System.Numerics.Vector2(x, y), radius, default, d => Console.Error.Write($"\rmodels {d}    "));
        Console.Error.WriteLine();
        var glb = RageForge.Gta6.Export.SceneGlbExporter.Write(scene.Models, scene.Instances);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllBytes(output, glb.Glb);
        Console.WriteLine($"{glb.Instances:N0} objects, {glb.Models:N0} models, {glb.Meshes:N0} meshes ({stats.MissingTextures:N0} textures not found, {stats.Absent:N0} models not found) -> {Path.GetFullPath(output)} in {sw.Elapsed.TotalSeconds:F1} s");
        return 0;
    }

    private static int Usage()
    {
        PrintUsage();
        return 1;
    }

    private static Gta5File? Locate(Gta5FileSystem fs, string path) =>
        fs.Find(path) ?? (Path.IsPathRooted(path) && File.Exists(path) ? Gta5File.Loose(path) : null);

    private static int Count(string[] a, int index, int fallback) =>
        a.Length > index && int.TryParse(a[index], out var n) ? n : fallback;

    private static int Magic(string path)
    {
        if (!File.Exists(path)) { Console.Error.WriteLine($"File not found: {path}"); return 1; }
        RageForge.Gta5.Crypto.Gta5MagicSource.Read(path);
        Gta5Game.SaveMagicPath(path);
        Console.WriteLine($"Magic source saved: {Path.GetFullPath(path)}");
        return 0;
    }

    private static int Keys(string root)
    {
        var sw = Stopwatch.StartNew();
        var keys = Gta5Game.LoadKeys(root);
        using var common = Rpf7Archive.Open(Path.Combine(root, "common.rpf"), keys);
        Console.WriteLine($"Keys loaded in {sw.ElapsedMilliseconds} ms; common.rpf opens with {common.Entries.Count} entries ({common.Encryption}).");
        return 0;
    }

    private static Gta5FileSystem OpenFs(string root)
    {
        var sw = Stopwatch.StartNew();
        var keys = Gta5Game.LoadKeys(root);
        var fs = Gta5FileSystem.Open(root, keys, progress: new Progress<string>(_ => { }));
        Console.Error.WriteLine($"{fs.Archives.Count:N0} archives, {fs.Files.Count:N0} files in {sw.Elapsed.TotalSeconds:F1} s");
        foreach (var err in fs.Errors)
            Console.Error.WriteLine($"  ! {err.Path}: {err.Message}");
        return fs;
    }

    private static int Archives(string root)
    {
        using var fs = OpenFs(root);
        foreach (var a in fs.Archives)
            Console.WriteLine($"{a.Path,-90} {a.Encryption,-5} {a.Entries.Count,7:N0} {a.Length / 1048576.0,10:F1} MB");
        return 0;
    }

    private static int List(string root, string prefix, int take)
    {
        using var fs = OpenFs(root);
        var rows = fs.Under(prefix).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var f in rows.Take(take))
            Print(f);
        if (rows.Count > take)
            Console.WriteLine($"... {rows.Count - take:N0} more");
        return 0;
    }

    private static int Find(string root, string text, int take)
    {
        using var fs = OpenFs(root);
        var rows = fs.Files.Where(f => f.Entry.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var f in rows.Take(take))
            Print(f);
        if (rows.Count > take)
            Console.WriteLine($"... {rows.Count - take:N0} more");
        return 0;
    }

    private static void Print(Gta5File f)
    {
        var e = f.Entry;
        var kind = e.IsResource ? $"rsc v{e.ResourceVersion}" : e.IsEncrypted ? "bin enc" : "bin";
        Console.WriteLine($"{f.Path,-100} {kind,-8} {e.Size,12:N0}");
    }

    private static int Extract(string root, string path, string outDir)
    {
        using var fs = OpenFs(root);
        var files = fs.Find(path) is { } one ? [one] : fs.Under(path).ToList();
        if (files.Count == 0) { Console.Error.WriteLine($"Nothing matches '{path}'."); return 1; }

        var trimmed = path.Replace('/', '\\').Trim('\\');
        var baseDir = files.Count == 1 && files[0].Path.Equals(trimmed, StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(trimmed) ?? ""
            : trimmed;
        int ok = 0, failed = 0;
        foreach (var f in files)
        {
            var rel = f.Path[baseDir.Length..].TrimStart('\\');
            var target = Path.Combine(outDir, rel);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, f.Entry.IsArchive ? f.Archive!.ReadStored(f.Entry) : fs.ReadFile(f));
                ok++;
            }
            catch (Exception e) when (e is InvalidDataException or IOException)
            {
                Console.Error.WriteLine($"  ! {f.Path}: {e.Message}");
                failed++;
            }
        }
        Console.WriteLine($"{ok:N0} files extracted to {Path.GetFullPath(outDir)}{(failed > 0 ? $", {failed} failed" : "")}");
        return failed > 0 ? 1 : 0;
    }

    private static int Textures(string root, string path, string? outDir, bool dds)
    {
        using var fs = OpenFs(root);
        if (Locate(fs, path) is not { } file || !file.Entry.IsResource)
        {
            Console.Error.WriteLine($"No resource at '{path}'.");
            return 1;
        }
        var textures = Gta5TextureDictionary.Read(file.ReadResource());
        int failed = 0;
        foreach (var t in textures)
        {
            Console.WriteLine($"{t.Name,-48} {t.Width,5} x {t.Height,-5} {t.FormatName,-9} {t.Levels,2} mips");
            if (outDir is null) continue;
            try
            {
                Directory.CreateDirectory(outDir);
                var image = t.Decode();
                File.WriteAllBytes(Path.Combine(outDir, t.Name + ".png"), PngWriter.Write(image.Rgba, image.Width, image.Height));
                if (dds)
                    File.WriteAllBytes(Path.Combine(outDir, t.Name + ".dds"), DdsWriter.Write(t));
            }
            catch (Exception e) when (e is NotSupportedException or InvalidDataException or IOException)
            {
                Console.Error.WriteLine($"  ! {t.Name}: {e.Message}");
                failed++;
            }
        }
        if (outDir is not null)
            Console.WriteLine($"{textures.Count - failed} textures written to {Path.GetFullPath(outDir)}");
        return failed > 0 ? 1 : 0;
    }

    private static int CheckTextures(string root, string path)
    {
        using var fs = OpenFs(root);
        var files = fs.Under(path).Where(f => f.Entry.IsResource && f.Entry.Extension == ".ytd").ToList();
        int dicts = 0, textures = 0, failed = 0;
        var formats = new Dictionary<string, (int Count, string Example)>();
        var sw = Stopwatch.StartNew();
        foreach (var f in files)
        {
            try
            {
                foreach (var t in Gta5TextureDictionary.Read(f.ReadResource()))
                {
                    var seen = formats.GetValueOrDefault(t.FormatName, (0, $"{f.Path} : {t.Name}"));
                    formats[t.FormatName] = (seen.Item1 + 1, seen.Item2);
                    if (t.ReadData((int)t.Levels).Length != t.DataSize())
                        throw new InvalidDataException($"{t.Name}: pixel data truncated.");
                    textures++;
                }
                dicts++;
            }
            catch (Exception e) when (e is NotSupportedException or InvalidDataException or ArgumentException or IOException)
            {
                if (failed++ < 20)
                    Console.Error.WriteLine($"  ! {f.Path}: {e.Message}");
            }
        }
        Console.WriteLine($"{dicts:N0}/{files.Count:N0} dictionaries, {textures:N0} textures read in {sw.Elapsed.TotalSeconds:F1} s, {failed:N0} failed");
        foreach (var (name, (n, example)) in formats.OrderByDescending(k => k.Value.Count))
            Console.WriteLine($"  {name,-12} {n,8:N0}   e.g. {example}");
        return failed > 0 ? 1 : 0;
    }

    private static int Models(string root, string path)
    {
        using var fs = OpenFs(root);
        if (Locate(fs, path) is not { } file || !file.Entry.IsResource || !Gta5Drawables.IsModel(file.Entry.Extension))
        {
            Console.Error.WriteLine($"No model at '{path}'.");
            return 1;
        }
        foreach (var d in Gta5Drawables.Read(file.ReadResource(), file.Entry.Extension))
        {
            Console.WriteLine($"{d.Name}: {d.Meshes.Count} meshes, {d.Shaders.Count} shaders, {d.Textures.Count} embedded textures, {d.Bones} bones");
            foreach (var m in d.Meshes)
            {
                var s = d.ShaderOf(m);
                var min = m.Positions.Aggregate(new System.Numerics.Vector3(float.MaxValue), System.Numerics.Vector3.Min);
                var max = m.Positions.Aggregate(new System.Numerics.Vector3(float.MinValue), System.Numerics.Vector3.Max);
                Console.WriteLine($"  {m.Positions.Length,6} v {m.Indices.Length / 3,6} t  uv {(m.Uv is null ? "-" : "y")} n {(m.Normals is null ? "-" : "y")}  {s?.Bucket,-7} shader 0x{s?.NameHash:x8} grass {s?.IsGrass} diffuse {s?.Diffuse ?? "-",-32} box {min:F2} .. {max:F2}");
            }
        }
        return 0;
    }

    private static int CheckModels(string root, string path)
    {
        using var fs = OpenFs(root);
        var files = fs.Under(path).Where(f => f.Entry.IsResource && Gta5Drawables.IsModel(f.Entry.Extension)).ToList();
        int ok = 0, failed = 0;
        long meshes = 0, withDiffuse = 0, withUv = 0;
        var errors = new Dictionary<string, (int Count, string Example)>();
        var sw = Stopwatch.StartNew();
        foreach (var f in files)
        {
            try
            {
                foreach (var d in Gta5Drawables.Read(f.ReadResource(), f.Entry.Extension))
                    foreach (var m in d.Meshes)
                    {
                        meshes++;
                        if (d.ShaderOf(m)?.Diffuse is not null) withDiffuse++;
                        if (m.Uv is not null) withUv++;
                    }
                ok++;
            }
            catch (Exception e) when (e is NotSupportedException or InvalidDataException or ArgumentException or IOException or IndexOutOfRangeException)
            {
                failed++;
                var key = $"{f.Entry.Extension} {e.GetType().Name}: {System.Text.RegularExpressions.Regex.Replace(e.Message, @"[0-9a-fx]{2,}", "#")}";
                var seen = errors.GetValueOrDefault(key, (0, f.Path));
                errors[key] = (seen.Item1 + 1, seen.Item2);
            }
        }
        Console.WriteLine($"{ok:N0}/{files.Count:N0} models read in {sw.Elapsed.TotalSeconds:F1} s, {meshes:N0} meshes ({withDiffuse:N0} with a diffuse texture, {withUv:N0} with UVs)");
        foreach (var (k, (n, example)) in errors.OrderByDescending(e => e.Value.Count).Take(25))
            Console.WriteLine($"  {n,7:N0}  {k}{Environment.NewLine}           e.g. {example}");
        return failed > 0 ? 1 : 0;
    }

    private static int Maps(string root, string path)
    {
        using var fs = OpenFs(root);
        if (Locate(fs, path) is not { } file || !file.Entry.IsResource || file.Entry.Extension is not (".ymap" or ".ytyp"))
        {
            Console.Error.WriteLine($"No map file at '{path}'.");
            return 1;
        }
        var names = fs.Files.Select(f => Path.GetFileNameWithoutExtension(f.Entry.Name).ToLowerInvariant())
            .GroupBy(RageForge.Core.Hashing.Joaat.Hash)
            .ToDictionary(g => g.Key, g => g.First());
        string Name(uint hash) => names.GetValueOrDefault(hash) ?? $"0x{hash:x8}";
        if (file.Entry.Extension == ".ymap")
        {
            var map = Gta5MapData.Read(file.ReadResource());
            Console.WriteLine($"{Name(map.Name)}: parent {(map.Parent == 0 ? "-" : Name(map.Parent))}, flags {map.Flags}, content {map.ContentFlags}, {map.Entities.Count} entities");
            Console.WriteLine($"  streaming {map.StreamingMin:F1} .. {map.StreamingMax:F1}");
            Console.WriteLine($"  {map.Grass.Count} grass batches ({map.Grass.Sum(g => g.Instances.Length):N0} instances, {map.Grass.SelectMany(g => g.Instances).Count(i => i.Ao < 255):N0} with ao < 255, min ao {(map.Grass.Count == 0 ? 255 : map.Grass.SelectMany(g => g.Instances).Min(i => i.Ao))}), {map.DistantLights.Count:N0} distant lights");
            foreach (var g in map.Grass.Take(5))
                Console.WriteLine($"  grass {Name(g.Archetype),-30} {g.Instances.Length,6} inst  box {g.Min:F1}..{g.Max:F1} scale {g.ScaleRange:F2} lod {g.LodDistance:F0} orient {g.OrientToTerrain:F2}  first {g.Transform(0).Translation:F1} rgb {g.Instances[0].R},{g.Instances[0].G},{g.Instances[0].B} ao {g.Instances[0].Ao} scale {g.Instances[0].Scale}");
            foreach (var l in map.DistantLights.Take(3))
                Console.WriteLine($"  light {l.Position:F1} rgbi 0x{l.Rgbi:x8}");
            foreach (var e in map.Entities.Take(200))
                Console.WriteLine($"  {e.LodLevel,-8} {Name(e.Archetype),-36} {e.Position:F2} scale {e.ScaleXY:F2}/{e.ScaleZ:F2} lod {e.LodDistance:F0} parent {e.ParentIndex}{(e.IsInterior ? " interior" : "")}");
        }
        else
        {
            var types = Gta5MapTypes.Read(file.ReadResource());
            Console.WriteLine($"{Name(types.Name)}: {types.Archetypes.Count} archetypes");
            foreach (var a in types.Archetypes.Take(200))
                Console.WriteLine($"  {a.Kind,-8} {Name(a.Name),-36} {a.AssetType,-18} txd {(a.TextureDictionary == 0 ? "-" : Name(a.TextureDictionary)),-28} lod {a.LodDistance:F0}{(a.Kind == Gta5ArchetypeKind.Interior ? $" {a.Entities.Count} entities, {a.EntitySets.Count} sets" : "")}");
        }
        return 0;
    }

    private static int IndexMaps(string root)
    {
        using var fs = OpenFs(root);
        var sw = Stopwatch.StartNew();
        var maps = Gta5MapSelection.Active(fs.Files);
        int names = fs.Files.Where(f => f.Entry.Extension == ".ymap").Select(f => f.Entry.Name.ToLowerInvariant()).Distinct().Count();
        Console.WriteLine($"{maps.Count:N0} active ymap out of {names:N0} names in {sw.Elapsed.TotalSeconds:F1} s");
        sw.Restart();
        var index = Gta5MapIndex.Build(maps);
        Console.WriteLine($"{index.MapCount:N0}/{maps.Count:N0} ymap indexed in {sw.Elapsed.TotalSeconds:F1} s ({index.UnreadableMaps:N0} unreadable): {index.EntityCount:N0} entities, {index.LinkedEntities:N0} linked to a parent, {index.OrphanEntities:N0} without parent, {index.BrokenLinks:N0} broken links");
        Console.WriteLine($"  {index.GrassBatchCount:N0} grass batches ({index.GrassInstanceCount:N0} instances), {index.DistantLights.Count:N0} distant lights");
        foreach (var (file, n) in index.DensestGrass(5))
            Console.WriteLine($"    {n,8:N0} grass instances in {Path.GetFileNameWithoutExtension(file.Entry.Name)}");
        foreach (var g in index.Cells.GroupBy(c => c.Level).OrderBy(g => g.Key))
            Console.WriteLine($"  level {g.Key}: {g.Count(),6:N0} cells of {Gta5MapIndex.SizeOf(g.Key):F0} m");
        return 0;
    }

    private static int MapsAt(string root, float x, float y, float radius)
    {
        using var fs = OpenFs(root);
        var world = Gta5World.Build(fs.Files.ToList());
        var names = fs.Files.Select(f => Path.GetFileNameWithoutExtension(f.Entry.Name).ToLowerInvariant())
            .GroupBy(RageForge.Core.Hashing.Joaat.Hash)
            .ToDictionary(g => g.Key, g => g.First());
        string Name(uint hash) => names.GetValueOrDefault(hash) ?? $"0x{hash:x8}";
        var point = new System.Numerics.Vector2(x, y);
        for (int level = 0; level <= Gta5MapIndex.MaxLevel; level++)
            foreach (var cell in world.Index.CellsWithin(level, point, radius))
                foreach (var e in world.Index.Entities(cell))
                {
                    if (System.Numerics.Vector2.Distance(new(e.Position.X, e.Position.Y), point) > radius) continue;
                    var archetype = world.Archetype(e.Archetype);
                    string model = archetype is null ? "no archetype" : world.ModelOf(archetype) is { } src ? src.File.Path : "no model file";
                    Console.WriteLine($"L{cell.Level} ({cell.X},{cell.Y}) {e.LodLevel,-14} {Name(e.Archetype),-36} lod {e.LodDistance,6:F0} child {e.ChildLodDistance,6:F0} parent {e.ParentIndex,5} flags 0x{e.Flags:x}  {model}");
                }
        return 0;
    }

    private static int CheckMaps(string root, string path)
    {
        using var fs = OpenFs(root);
        var files = fs.Under(path).Where(f => f.Entry.IsResource && f.Entry.Extension is ".ymap" or ".ytyp").ToList();
        int ok = 0, failed = 0, maps = 0, types = 0;
        long entities = 0, interiors = 0, interiorEntities = 0;
        var archetypes = new Dictionary<uint, Gta5Archetype>();
        var used = new HashSet<uint>();
        var errors = new Dictionary<string, (int Count, string Example)>();
        var sw = Stopwatch.StartNew();
        foreach (var f in files)
        {
            try
            {
                if (f.Entry.Extension == ".ymap")
                {
                    var map = Gta5MapData.Read(f.ReadResource());
                    maps++;
                    entities += map.Entities.Count;
                    foreach (var e in map.Entities)
                    {
                        used.Add(e.Archetype);
                        if (e.IsInterior) interiors++;
                    }
                }
                else
                {
                    var t = Gta5MapTypes.Read(f.ReadResource());
                    types++;
                    foreach (var a in t.Archetypes)
                    {
                        archetypes[a.Name] = a;
                        foreach (var e in a.Entities.Concat(a.EntitySets.SelectMany(s => s.Entities)))
                        {
                            used.Add(e.Archetype);
                            interiorEntities++;
                        }
                    }
                }
                ok++;
            }
            catch (Exception e) when (e is NotSupportedException or InvalidDataException or ArgumentException or IOException or IndexOutOfRangeException)
            {
                failed++;
                var key = $"{f.Entry.Extension} {e.GetType().Name}: {System.Text.RegularExpressions.Regex.Replace(e.Message, @"[0-9a-fx]{2,}", "#")}";
                var seen = errors.GetValueOrDefault(key, (0, f.Path));
                errors[key] = (seen.Item1 + 1, seen.Item2);
            }
        }
        var models = fs.Files.Where(f => f.Entry.IsResource && Gta5Drawables.IsModel(f.Entry.Extension))
            .Select(f => (Hash: RageForge.Core.Hashing.Joaat.Hash(Path.GetFileNameWithoutExtension(f.Entry.Name).ToLowerInvariant()), f.Entry.Extension))
            .ToLookup(x => x.Hash, x => x.Extension);
        int known = used.Count(archetypes.ContainsKey);
        int withModel = 0, byType = 0;
        foreach (var h in used)
        {
            if (!archetypes.TryGetValue(h, out var a)) continue;
            if (a.AssetType == Gta5AssetType.Assetless || a.Kind == Gta5ArchetypeKind.Interior) { withModel++; byType++; continue; }
            bool found = a.AssetType == Gta5AssetType.DrawableDictionary
                ? models[a.DrawableDictionary].Contains(".ydd")
                : models[a.AssetName].Any(x => x is ".ydr" or ".yft");
            if (found) withModel++;
        }
        Console.WriteLine($"{ok:N0}/{files.Count:N0} files read in {sw.Elapsed.TotalSeconds:F1} s: {maps:N0} ymap ({entities:N0} entities, {interiors:N0} interiors), {types:N0} ytyp ({archetypes.Count:N0} archetypes, {interiorEntities:N0} interior entities)");
        Console.WriteLine($"{used.Count:N0} archetypes placed: {known:N0} defined in a ytyp, {withModel:N0} with a model file ({byType:N0} interiors or assetless)");
        foreach (var (k, (n, example)) in errors.OrderByDescending(e => e.Value.Count).Take(25))
            Console.WriteLine($"  {n,7:N0}  {k}{Environment.NewLine}           e.g. {example}");
        return failed > 0 ? 1 : 0;
    }

    private static int Audio(string root, string path, string? outDir)
    {
        var keys = Gta5Game.LoadKeys(root);
        using var fs = OpenFs(root);
        if (Locate(fs, path) is not { } file || file.Entry.Extension != ".awc")
        {
            Console.Error.WriteLine($"No .awc at '{path}'.");
            return 1;
        }
        var raw = fs.ReadFile(file);
        var tracks = Gta5Awc.Decode(raw, keys.AwcKey);
        Console.WriteLine($"{(Gta5Awc.IsEncrypted(raw) ? "encrypted, " : "")}{tracks.Count} streams");
        foreach (var t in tracks)
            Console.WriteLine($"  0x{t.Id:x8}  {t.Codec,-5} {t.SampleRate,6} Hz  {t.Audio.Seconds,7:F2} s");
        if (outDir is null) return 0;
        Directory.CreateDirectory(outDir);
        var stem = Path.GetFileNameWithoutExtension(file.Entry.Name);
        var outputs = Gta5Awc.Pair(tracks);
        for (int i = 0; i < outputs.Count; i++)
            File.WriteAllBytes(Path.Combine(outDir, outputs.Count == 1 ? $"{stem}.wav" : $"{stem}_{i:D2}.wav"), WavWriter.Write(outputs[i]));
        Console.WriteLine($"{outputs.Count} WAV written to {Path.GetFullPath(outDir)}");
        return 0;
    }

    private static int CheckAudio(string root, string path)
    {
        var keys = Gta5Game.LoadKeys(root);
        using var fs = OpenFs(root);
        var files = fs.Under(path).Where(f => f.Entry.Extension == ".awc").ToList();
        int ok = 0, empty = 0, encrypted = 0;
        long tracks = 0;
        double seconds = 0;
        var codecs = new Dictionary<string, int>();
        var errors = new Dictionary<string, (int Count, string Example)>();
        var sw = Stopwatch.StartNew();
        foreach (var f in files)
        {
            try
            {
                var raw = fs.ReadFile(f);
                if (Gta5Awc.IsEncrypted(raw)) encrypted++;
                var decoded = Gta5Awc.Decode(raw, keys.AwcKey);
                if (decoded.Count == 0) empty++;
                foreach (var t in decoded)
                {
                    tracks++;
                    seconds += t.Audio.Seconds;
                    codecs[t.Codec.ToString()] = codecs.GetValueOrDefault(t.Codec.ToString()) + 1;
                }
                ok++;
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or IOException)
            {
                var key = $"{e.GetType().Name}: {e.Message}";
                var seen = errors.GetValueOrDefault(key, (0, f.Path));
                errors[key] = (seen.Item1 + 1, seen.Item2);
            }
        }
        Console.WriteLine($"{ok:N0}/{files.Count:N0} AWC decoded in {sw.Elapsed.TotalSeconds:F1} s ({encrypted:N0} encrypted, {empty:N0} without audio), {tracks:N0} streams, {seconds / 3600:F1} h");
        foreach (var (c, n) in codecs)
            Console.WriteLine($"  {c,-6} {n,8:N0}");
        foreach (var (k, (n, example)) in errors.OrderByDescending(e => e.Value.Count).Take(15))
            Console.WriteLine($"  {n,7:N0}  {k}{Environment.NewLine}           e.g. {example}");
        return errors.Count > 0 ? 1 : 0;
    }

    private static int ExportModel(string root, string name, string outDir, string[] options)
    {
        var what = Gta5ModelExport.None;
        foreach (var o in options)
            what |= o switch
            {
                "--model" => Gta5ModelExport.Model,
                "--parts" => Gta5ModelExport.Parts,
                "--textures" => Gta5ModelExport.Textures,
                "--raw" => Gta5ModelExport.Raw,
                _ => throw new InvalidOperationException($"unknown option {o}"),
            };
        if (what == Gta5ModelExport.None) what = Gta5ModelExport.Model;

        using var fs = OpenFs(root);
        var ped = Locate(fs, name)
            ?? fs.Files.FirstOrDefault(f => Gta5ModelResolver.IsPed(f) && Path.GetFileNameWithoutExtension(f.Entry.Name).Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? fs.Files.FirstOrDefault(f => f.Entry.IsResource && Gta5Drawables.IsModel(f.Entry.Extension) && Path.GetFileNameWithoutExtension(f.Entry.Name).Equals(name, StringComparison.OrdinalIgnoreCase));
        if (ped is null || !ped.Entry.IsResource || !Gta5Drawables.IsModel(ped.Entry.Extension))
        {
            Console.Error.WriteLine($"No model named '{name}'.");
            return 1;
        }
        var files = fs.Files.Where(f => !f.Entry.IsArchive);
        var resolver = new Gta5ModelResolver(fs, Gta5ModelResolver.IndexDictionaries(files));
        var sw = Stopwatch.StartNew();
        var result = Gta5ModelExporter.Export(resolver, ped, outDir, what, new Progress<string>(Console.Error.WriteLine));
        Console.WriteLine($"{ped.Path}: {result.Files:N0} files written to {Path.GetFullPath(outDir)} in {sw.Elapsed.TotalSeconds:F1} s{(result.Failed > 0 ? $", {result.Failed} failed" : "")}");
        return result.Failed > 0 ? 1 : 0;
    }
}
