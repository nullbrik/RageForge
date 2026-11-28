/* RAGEFORGE - GTA V Commands */

using System.Diagnostics;
using RageForge.Gta5;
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
    }

    private static int Usage()
    {
        PrintUsage();
        return 1;
    }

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
                File.WriteAllBytes(target, f.Entry.IsArchive ? f.Archive.ReadStored(f.Entry) : fs.ReadFile(f));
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
        if (fs.Find(path) is not { } file || !file.Entry.IsResource)
        {
            Console.Error.WriteLine($"No resource at '{path}'.");
            return 1;
        }
        var textures = Gta5TextureDictionary.Read(Rsc7Resource.FromEntry(file.Archive, file.Entry));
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
                foreach (var t in Gta5TextureDictionary.Read(Rsc7Resource.FromEntry(f.Archive, f.Entry)))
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
}
