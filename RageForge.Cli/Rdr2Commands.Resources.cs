/* RAGEFORGE - RDR2 Resource Commands */

using System.Collections.Concurrent;
using System.Diagnostics;
using RageForge.Rdr2;
using RageForge.Rdr2.Export;
using RageForge.Rdr2.Resources;

static partial class Rdr2Commands
{
    private static int? RunResources(string[] rest) => rest switch
    {
        ["textures", var root, var path, "--check"] => CheckTextures(root, path),
        ["textures", var root, var path] => Textures(root, path, null, false),
        ["textures", var root, var path, var outDir, ..] => Textures(root, path, outDir, rest.Contains("--dds")),
        ["models", var root, var path, "--check"] => CheckModels(root, path),
        ["models", var root, var path] => Models(root, path),
        ["export-all", var root, var path, var outDir] => ExportAll(root, path, outDir),
        ["world-export", var root, var x, var y, var r, var output, ..] => WorldExport(root, x, y, r, output, Count(rest, Array.IndexOf(rest, "--hour") + 1, 13)),
        ["export", var root, var path, var outDir, ..] => ExportModel(root, path, outDir, !rest.Contains("--no-textures")),
        _ => null,
    };

    private static void PrintResourceUsage()
    {
        Console.WriteLine("  rageforge rdr2 textures <gameRoot> <ytd> [outDir] [--dds]  List or export a texture dictionary as PNG (and DDS)");
        Console.WriteLine("  rageforge rdr2 textures <gameRoot> <path> --check      Decode every .ytd under a path and report failures");
        Console.WriteLine("  rageforge rdr2 models <gameRoot> <ydr|ydd|yft>         Describe the meshes, shaders and textures of a model");
        Console.WriteLine("  rageforge rdr2 models <gameRoot> <path> --check        Read every model under a path and report failures");
        Console.WriteLine("  rageforge rdr2 export <gameRoot> <model> <outDir> [--no-textures]  Export a model as GLB with its textures");
        Console.WriteLine("  rageforge rdr2 export-all <gameRoot> <path> <outDir>   Export a file or folder converted: models as GLB, textures as PNG, others as is");
        Console.WriteLine("  rageforge rdr2 world-export <gameRoot> <x> <y> <radius> <out.glb> [--hour h]  Export the map area around a point as one GLB");
    }

    private static int ExportAll(string root, string path, string outDir)
    {
        using var fs = OpenFs(root);
        var trimmed = path.Replace('/', '\\').Trim('\\');
        List<Rdr2File> files = fs.Find(trimmed) is { Entry.IsArchive: false, Entry.IsDirectory: false } one ? [one] : fs.Under(trimmed).Where(f => !f.Entry.IsArchive && !f.Entry.IsDirectory).ToList();
        if (files.Count == 0) { Console.Error.WriteLine($"Nothing matches '{path}'."); return 1; }
        var baseDir = files.Count == 1 && files[0].Path.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(trimmed) ?? "" : trimmed;
        var jobs = files.Select(f => (f, f.Path[Math.Min(baseDir.Length, f.Path.Length)..].TrimStart('\\'))).ToList();
        var sw = Stopwatch.StartNew();
        var result = Rdr2BatchExporter.Export(new Rdr2TextureResolver(fs), fs.Context.Names, jobs, outDir, new Progress<string>(Console.Error.WriteLine));
        Console.WriteLine($"{jobs.Count:N0} files: {result.Files:N0} written to {Path.GetFullPath(outDir)} in {sw.Elapsed.TotalSeconds:F1} s{(result.Failed > 0 ? $", {result.Failed} failed" : "")}");
        return result.Failed > 0 ? 1 : 0;
    }

    private static int WorldExport(string root, string x, string y, string r, string output, int hour)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var center = new System.Numerics.Vector2(float.Parse(x, culture), float.Parse(y, culture));
        float radius = float.Parse(r, culture);
        using var fs = OpenFs(root);
        var sw = Stopwatch.StartNew();
        var world = RageForge.Rdr2.Maps.Rdr2World.Build(fs.Files.ToList(), null);
        Console.Error.WriteLine($"map index built in {sw.Elapsed.TotalSeconds:F1} s");
        var loader = new RageForge.Gui.Sources.Rdr2WorldLoader(world, fs.Context.Names, RageForge.Gta6.Export.SceneGlbExporter.TextureSize);
        var (scene, stats) = loader.Export(center, radius, hour, default, d => Console.Error.Write($"\rmodels {d}    "));
        Console.Error.WriteLine();
        var glb = RageForge.Gta6.Export.SceneGlbExporter.Write(scene.Models, scene.Instances);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllBytes(output, glb.Glb);
        Console.WriteLine($"{glb.Instances:N0} objects, {glb.Models:N0} models, {glb.Meshes:N0} meshes ({stats.MissingTextures:N0} textures not found, {stats.Absent:N0} models not found) -> {Path.GetFullPath(output)} in {sw.Elapsed.TotalSeconds:F1} s");
        return 0;
    }

    private static Rdr2File Require(Rdr2FileSystem fs, string path) =>
        fs.Find(path) ?? (Path.IsPathRooted(path) && File.Exists(path) ? Rdr2File.Loose(path) : null)
        ?? FindByName(fs, path)
        ?? throw new FileNotFoundException($"Not found: {path}");

    private static Rdr2File? FindByName(Rdr2FileSystem fs, string name) =>
        fs.Files.Where(f => f.Entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Path.Length).FirstOrDefault();

    private static int Textures(string root, string path, string? outDir, bool dds)
    {
        using var fs = OpenFs(root);
        var file = Require(fs, path);
        var textures = Rdr2TextureDictionary.Read(file.ReadResource());
        Console.WriteLine($"{file.Path}: {textures.Count} texture(s)");
        foreach (var t in textures.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
            Console.WriteLine($"  {t.Name,-48} {t.Width,5}x{t.Height,-5} {t.FormatName,-12} mips {t.Mips,2}  {t.Dimension}  tile {t.TileMode}");
        if (outDir is null)
            return 0;
        var (written, failed) = Rdr2TextureExporter.Export(textures, outDir, true, dds, s => Console.Error.WriteLine($"  ! {s}"));
        Console.WriteLine($"Wrote {written} file(s) to {outDir}{(failed > 0 ? $", {failed} failed" : "")}.");
        return failed == 0 ? 0 : 1;
    }

    private static int CheckTextures(string root, string path)
    {
        using var fs = OpenFs(root);
        var files = fs.Under(path).Where(f => f.Entry.IsResource && f.Entry.Extension == ".ytd").ToList();
        var sw = Stopwatch.StartNew();
        int dictionaries = 0, textures = 0, decoded = 0, failed = 0;
        var formats = new ConcurrentDictionary<string, int>();
        var samples = new ConcurrentQueue<string>();
        Parallel.ForEach(files, f =>
        {
            try
            {
                var list = Rdr2TextureDictionary.Read(f.ReadResource());
                Interlocked.Increment(ref dictionaries);
                foreach (var t in list)
                {
                    Interlocked.Increment(ref textures);
                    formats.AddOrUpdate(t.FormatName, 1, (_, n) => n + 1);
                    if (!t.Decodable) continue;
                    t.Decode(64);
                    Interlocked.Increment(ref decoded);
                }
            }
            catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException or InvalidOperationException or ArgumentException)
            {
                Interlocked.Increment(ref failed);
                if (samples.Count < 20) samples.Enqueue($"{f.Path}: {e.Message}");
            }
        });
        foreach (var s in samples)
            Console.WriteLine($"  ! {s}");
        foreach (var (format, n) in formats.OrderByDescending(kv => kv.Value))
            Console.WriteLine($"  {format,-14} {n,9:N0}");
        Console.WriteLine($"{dictionaries:N0}/{files.Count:N0} dictionaries, {textures:N0} textures, {decoded:N0} decoded, {failed:N0} failed, in {sw.Elapsed.TotalSeconds:F1} s");
        return failed == 0 ? 0 : 1;
    }

    private static int Models(string root, string path)
    {
        using var fs = OpenFs(root);
        var file = Require(fs, path);
        var names = fs.Context.Names;
        var parts = Rdr2Models.Load(file.ReadResource(), file.Entry.Extension, file.Entry.Name, names, allLods: true);
        var resolver = new Rdr2TextureResolver(fs);
        Console.WriteLine($"{file.Path}: {parts.Count} drawable(s), resource v{file.Entry.ResourceVersion}");
        foreach (var part in parts)
        {
            var d = part.Drawable;
            Console.WriteLine($"{part.Name}: {d.Meshes.Count} meshes, {d.Shaders.Count} shaders, {d.EmbeddedTextures.Count} embedded textures, skeleton {(d.HasSkeleton ? "yes" : "no")}, bounds {d.BoundsMin} .. {d.BoundsMax}");
            foreach (var m in d.Meshes)
            {
                var shader = d.ShaderOf(m);
                var material = shader is null ? null : Rdr2Material.From(shader, names);
                var streams = string.Join(" ", Enumerable.Range(0, Rdr2VertexSlot.Count).Where(m.Format.Has).Select(s => $"{Rdr2VertexSlot.Name(s)}:{m.Format.Types[s]}"));
                Console.WriteLine($"  [{m.Lod} model {m.Model}] {m.Positions.Length,7:N0} v {m.Indices.Length / 3,7:N0} t  shader {material?.Shader ?? "?"} bucket {shader?.Bucket} {material?.Pass} {material?.Layout}{(m.TessellationFlags != 0 ? $" tess {m.TessellationFlags}" : "")}");
                Console.WriteLine($"      {streams}");
                static string Range(System.Numerics.Vector2[]? uv) => uv is { Length: > 0 } ? $"{uv.Min(t => t.X):0.###}..{uv.Max(t => t.X):0.###} x {uv.Min(t => t.Y):0.###}..{uv.Max(t => t.Y):0.###}" : "-";
                Console.WriteLine($"      uv0 {Range(m.Uv0)}  uv1 {Range(m.Uv1)}  uv2 {Range(m.Uv2)}");
            }
            foreach (var (shader, index) in d.Shaders.Select((s, i) => (s, i)))
            {
                var material = Rdr2Material.From(shader, names);
                Console.WriteLine($"  shader {index}: {material.Shader} bucket {shader.Bucket}{(shader.IsInstanced ? " instanced" : "")} bumpiness {material.Bumpiness:0.###}");
                foreach (var t in shader.Textures)
                {
                    var found = resolver.Find(t.Name, d, file, [part.Name]);
                    Console.WriteLine($"      {names.NameOr(t.Param),-28} {t.Name,-40} {(found is null ? "not found" : $"{found.Width}x{found.Height} {found.FormatName}")}");
                }
                foreach (var (param, values) in shader.Constants)
                    Console.WriteLine($"      {names.NameOr(param),-28} = {string.Join(", ", values.Select(v => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)))}");
            }
        }
        return 0;
    }

    private static int CheckModels(string root, string path)
    {
        using var fs = OpenFs(root);
        var files = fs.Under(path).Where(f => f.Entry.IsResource && Rdr2Models.IsModel(f.Entry.Extension)).ToList();
        var sw = Stopwatch.StartNew();
        int ok = 0, failed = 0, empty = 0;
        long meshes = 0, vertices = 0, badNormals = 0, normals = 0;
        var types = new ConcurrentDictionary<string, int>();
        var versions = new ConcurrentDictionary<string, int>();
        var samples = new ConcurrentQueue<string>();
        Parallel.ForEach(files, f =>
        {
            versions.AddOrUpdate($"{f.Entry.Extension} v{f.Entry.ResourceVersion}", 1, (_, n) => n + 1);
            try
            {
                var parts = Rdr2Models.Load(f.ReadResource(), f.Entry.Extension, f.Entry.Name);
                long localMeshes = 0;
                foreach (var part in parts)
                    foreach (var m in part.Drawable.Meshes)
                    {
                        localMeshes++;
                        Interlocked.Add(ref vertices, m.Positions.Length);
                        foreach (var s in Enumerable.Range(0, Rdr2VertexSlot.Count).Where(m.Format.Has))
                            types.AddOrUpdate($"{Rdr2VertexSlot.Name(s)}:{m.Format.Types[s]}", 1, (_, n) => n + 1);
                        if (m.Indices.Any(i => i >= m.Positions.Length))
                            throw new InvalidDataException($"index out of range in {part.Name}");
                        if (m.Normals is { } ns)
                        {
                            int bad = 0;
                            for (int i = 0; i < ns.Length; i += 7)
                            {
                                float l = ns[i].Length();
                                if (l < 0.8f || l > 1.2f) bad++;
                            }
                            Interlocked.Add(ref badNormals, bad);
                            Interlocked.Add(ref normals, (ns.Length + 6) / 7);
                        }
                    }
                Interlocked.Add(ref meshes, localMeshes);
                if (localMeshes == 0) Interlocked.Increment(ref empty);
                Interlocked.Increment(ref ok);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
                Interlocked.Increment(ref failed);
                if (samples.Count < 20) samples.Enqueue($"{f.Path}: {e.Message}");
            }
        });
        foreach (var s in samples)
            Console.WriteLine($"  ! {s}");
        foreach (var (v, n) in versions.OrderBy(kv => kv.Key))
            Console.WriteLine($"  {v,-14} {n,9:N0}");
        foreach (var (t, n) in types.OrderByDescending(kv => kv.Value))
            Console.WriteLine($"  {t,-30} {n,9:N0}");
        Console.WriteLine($"{ok:N0}/{files.Count:N0} models read ({empty:N0} without geometry), {meshes:N0} meshes, {vertices:N0} vertices, normals off unit length {badNormals:N0}/{normals:N0} sampled, {failed:N0} failed, in {sw.Elapsed.TotalSeconds:F1} s");
        return failed == 0 ? 0 : 1;
    }

    private static int ExportModel(string root, string path, string outDir, bool textures)
    {
        using var fs = OpenFs(root);
        var file = Require(fs, path);
        var result = Rdr2ModelExporter.Export(new Rdr2TextureResolver(fs), file, outDir, textures, fs.Context.Names, new Progress<string>(Console.WriteLine));
        Console.WriteLine($"{result.Files} file(s) written to {outDir}.");
        return 0;
    }
}
