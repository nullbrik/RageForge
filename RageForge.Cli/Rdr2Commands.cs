/* RAGEFORGE - RDR2 Commands */

using System.Diagnostics;
using RageForge.Rdr2;
using RageForge.Rdr2.Crypto;
using RageForge.Rdr2.Rpf8;

static partial class Rdr2Commands
{
    private static string? _magic;
    private static string? _names;

    public static int? Run(string[] args)
    {
        if (args is not ["rdr2", ..])
            return null;
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var rest = Options(args[1..]);
        try
        {
            return rest switch
            {
                ["magic", var path] => Magic(path),
                ["names", var path] => Names(path),
                ["keys", var root] => Keys(root),
                ["archives", var root] => Archives(root),
                ["ls", var root, ..] => List(root, rest.Length >= 3 ? rest[2] : "", Count(rest, 3, 200)),
                ["find", var root, var text, ..] => Find(root, text, Count(rest, 3, 100)),
                ["extract", var root, var path, var outDir] => Extract(root, path, outDir),
                ["check", var root, ..] => Check(root, rest.Length >= 3 ? rest[2] : ""),
                _ => RunResources(rest) ?? RunWorld(rest) ?? Usage(),
            };
        }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    public static void PrintUsage()
    {
        Console.WriteLine("RDR2 (RPF8):   options --magic <magic.dat> and --names <list.txt|folder> may follow any command");
        Console.WriteLine("  rageforge rdr2 magic <magic.dat>                       Set the RPF8 key tables (from your own install tools)");
        Console.WriteLine("  rageforge rdr2 names <list.txt|folder>                 Set the name list used to resolve file hashes");
        Console.WriteLine("  rageforge rdr2 keys <gameRoot>                         Load and check the keys");
        Console.WriteLine("  rageforge rdr2 archives <gameRoot>                     Every archive, nested ones included");
        Console.WriteLine("  rageforge rdr2 ls <gameRoot> [path] [n]                List files under a path");
        Console.WriteLine("  rageforge rdr2 find <gameRoot> <text> [n]              Search files by name");
        Console.WriteLine("  rageforge rdr2 extract <gameRoot> <path> <outDir>      Extract a file or a whole folder");
        Console.WriteLine("  rageforge rdr2 check <gameRoot> [path]                 Read every file under a path and report failures");
        PrintResourceUsage();
        PrintWorldUsage();
    }

    private static string[] Options(string[] args)
    {
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--magic" && i + 1 < args.Length) _magic = args[++i];
            else if (args[i] == "--names" && i + 1 < args.Length) _names = args[++i];
            else rest.Add(args[i]);
        }
        return [.. rest];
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
        Rdr2Game.SaveMagicPath(path);
        Console.WriteLine($"Magic source saved: {Path.GetFullPath(path)}");
        return 0;
    }

    private static int Names(string path)
    {
        var names = Rdr2Game.LoadNames(path);
        Rdr2Game.SaveNamesPath(path);
        Console.WriteLine($"Name list saved: {Path.GetFullPath(path)} ({names.Count:N0} hashes)");
        return 0;
    }

    private static int Keys(string root)
    {
        var sw = Stopwatch.StartNew();
        var context = Rdr2Game.LoadContext(root, _magic, _names);
        Console.WriteLine($"Keys loaded in {sw.ElapsedMilliseconds} ms ({Rdr2Keys.KeySetCount} key sets), Oodle {(context.Oodle is null ? "missing" : "loaded")}, {context.Names.Count:N0} names.");
        var first = Directory.EnumerateFiles(root, "*.rpf").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (first is not null)
        {
            using var archive = Rpf8Archive.Open(first, context);
            Console.WriteLine($"{archive.Name} opens with {archive.EntryCount:N0} entries (tag 0x{archive.DecryptionTag:X2}), {archive.Resolved:N0} names resolved.");
        }
        return 0;
    }

    private static Rdr2FileSystem OpenFs(string root)
    {
        var sw = Stopwatch.StartNew();
        var context = Rdr2Game.LoadContext(root, _magic, _names);
        var fs = Rdr2FileSystem.Open(root, context, new Progress<string>(_ => { }));
        int resolved = fs.Archives.Sum(a => a.Resolved);
        int entries = fs.Archives.Sum(a => a.EntryCount);
        Console.Error.WriteLine($"{fs.Archives.Count:N0} archives, {fs.Files.Count:N0} files ({resolved:N0}/{entries:N0} names resolved) in {sw.Elapsed.TotalSeconds:F1} s");
        foreach (var err in fs.Errors)
            Console.Error.WriteLine($"  ! {err.Path}: {err.Message}");
        return fs;
    }

    private static int Archives(string root)
    {
        using var fs = OpenFs(root);
        foreach (var a in fs.Archives)
            Console.WriteLine($"{a.Path,-90} {(a.IsEncrypted ? $"0x{a.DecryptionTag:X2}" : "plain"),-5} {a.EntryCount,7:N0} {a.Resolved * 100.0 / Math.Max(1, a.EntryCount),5:F1}% {a.Length / 1048576.0,10:F1} MB");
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
        var rows = fs.Files.Where(f => f.Path.Contains(text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var f in rows.Take(take))
            Print(f);
        Console.WriteLine($"{rows.Count:N0} match(es)");
        return 0;
    }

    private static int Check(string root, string prefix)
    {
        using var fs = OpenFs(root);
        var files = fs.Under(prefix).Where(f => !f.Entry.IsArchive).ToList();
        var sw = Stopwatch.StartNew();
        int done = 0, failed = 0;
        long bytes = 0;
        var reasons = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        var samples = new System.Collections.Concurrent.ConcurrentQueue<string>();
        Parallel.ForEach(files, f =>
        {
            try
            {
                Interlocked.Add(ref bytes, f.Read().LongLength);
                Interlocked.Increment(ref done);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException or InvalidOperationException or OverflowException)
            {
                Interlocked.Increment(ref failed);
                var key = $"{f.Entry.TypeExtension} c{f.Entry.Compressor} cfg{f.Entry.Config:X2}";
                reasons.AddOrUpdate(key, 1, (_, n) => n + 1);
                if (samples.Count < 20)
                    samples.Enqueue($"{f.Path}: {e.Message}");
            }
        });
        foreach (var s in samples)
            Console.WriteLine($"  ! {s}");
        foreach (var (key, n) in reasons.OrderByDescending(kv => kv.Value).Take(20))
            Console.WriteLine($"  {key,-24} {n,8:N0} failed");
        Console.WriteLine($"{done:N0} read ({bytes / 1048576.0:N1} MB), {failed:N0} failed, in {sw.Elapsed.TotalSeconds:F1} s");
        return failed == 0 ? 0 : 1;
    }

    private static void Print(Rdr2File f)
    {
        var e = f.Entry;
        var kind = e.IsResource ? $"v{e.ResourceVersion}" : "bin";
        var flags = (e.IsCompressed ? $"c{e.Compressor}" : "--") + (e.IsEncrypted ? $" k{e.KeyId:X2}/{e.Config:X2}" : "");
        Console.WriteLine($"{f.Path,-100} {kind,-5} {e.Length,12:N0}  {flags}");
    }

    private static int Extract(string root, string path, string outDir)
    {
        using var fs = OpenFs(root);
        var files = fs.Find(path) is { } single ? [single] : fs.Under(path).Where(f => !f.Entry.IsArchive).ToList();
        if (files.Count == 0) { Console.Error.WriteLine($"Nothing found at {path}"); return 1; }
        var trimmed = path.Replace('/', '\\').Trim('\\');
        int cut = files.Count == 1 && files[0].Path.Equals(trimmed, StringComparison.OrdinalIgnoreCase)
            ? files[0].Path.LastIndexOf('\\') + 1
            : trimmed.LastIndexOf('\\') + 1;
        int done = 0, failed = 0;
        foreach (var f in files)
        {
            var target = Path.Combine(outDir, f.Path[cut..]);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, f.Read());
                done++;
            }
            catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException or InvalidOperationException)
            {
                failed++;
                Console.Error.WriteLine($"  ! {f.Path}: {e.Message}");
            }
        }
        Console.WriteLine($"Extracted {done:N0} file(s) to {outDir}{(failed > 0 ? $", {failed:N0} failed" : "")}.");
        return failed == 0 ? 0 : 1;
    }
}
