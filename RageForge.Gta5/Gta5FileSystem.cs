/* RAGEFORGE - GTA V File System */

using System.Collections.Concurrent;
using RageForge.Gta5.Crypto;
using RageForge.Gta5.Resources;
using RageForge.Gta5.Rpf7;

namespace RageForge.Gta5;

public sealed record Gta5File(Rpf7Archive? Archive, Rpf7Entry Entry, string? LoosePath = null)
{
    public string Path => LoosePath ?? Archive!.Path + "\\" + Entry.Path;

    public bool IsLoose => LoosePath is not null;

    public string Container => LoosePath is { } p ? System.IO.Path.GetDirectoryName(p) ?? string.Empty : Archive!.Path;

    public byte[] Read() => LoosePath is { } p ? File.ReadAllBytes(p) : Archive!.ReadFile(Entry);

    public Rsc7Resource ReadResource() =>
        LoosePath is { } p ? Rsc7Resource.FromFile(File.ReadAllBytes(p)) : Rsc7Resource.FromEntry(Archive!, Entry);

    public static Gta5File Loose(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        return new Gta5File(null, Rpf7Entry.ForLooseFile(full), full);
    }
}

public sealed record Gta5LoadError(string Path, string Message);

public sealed class Gta5FileSystem : IDisposable
{
    public const string MountFolder = "opened";

    private readonly List<Rpf7Archive> _topLevel;
    private readonly List<Rpf7Archive> _archives;
    private readonly Dictionary<string, Gta5File> _byPath;
    private readonly List<Gta5LoadError> _errors;

    private Gta5FileSystem(string root, Gta5Keys keys, List<Rpf7Archive> topLevel, List<Rpf7Archive> archives,
        Dictionary<string, Gta5File> byPath, List<Gta5LoadError> errors)
    {
        GameRoot = root;
        Keys = keys;
        _topLevel = topLevel;
        _archives = archives;
        _byPath = byPath;
        _errors = errors;
    }

    public string GameRoot { get; }
    public Gta5Keys Keys { get; }
    public IReadOnlyList<Rpf7Archive> TopLevelArchives => _topLevel;
    public IReadOnlyList<Rpf7Archive> Archives => _archives;
    public IReadOnlyCollection<Gta5File> Files => _byPath.Values;
    public IReadOnlyList<Gta5LoadError> Errors => _errors;

    public static Gta5FileSystem Open(string gameRoot, Gta5Keys keys, bool includeMods = false, IProgress<string>? progress = null)
    {
        var root = System.IO.Path.GetFullPath(gameRoot);
        var paths = Directory.EnumerateFiles(root, "*.rpf", SearchOption.AllDirectories)
            .Where(p => includeMods || !IsUnderMods(root, p))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var opened = new ConcurrentDictionary<int, List<Rpf7Archive>>();
        var errors = new ConcurrentBag<Gta5LoadError>();
        var tops = new Rpf7Archive?[paths.Count];
        int done = 0;
        try
        {
            Parallel.For(0, paths.Count, i =>
            {
                var rel = System.IO.Path.GetRelativePath(root, paths[i]);
                try
                {
                    if (!Rpf7Archive.IsRpf7(paths[i]))
                    {
                        errors.Add(new Gta5LoadError(rel, "not an RPF7 archive"));
                        return;
                    }
                    var top = Rpf7Archive.Open(paths[i], keys, rel);
                    tops[i] = top;
                    var all = new List<Rpf7Archive>();
                    Collect(top, all, errors);
                    opened[i] = all;
                }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    errors.Add(new Gta5LoadError(rel, e.Message));
                }
                progress?.Report($"{Interlocked.Increment(ref done)}/{paths.Count} {rel}");
            });
        }
        catch
        {
            foreach (var top in tops)
                top?.Dispose();
            throw;
        }

        var topLevel = tops.Where(a => a is not null).Select(a => a!).ToList();
        var archives = opened.OrderBy(kv => kv.Key).SelectMany(kv => kv.Value).ToList();
        var byPath = new Dictionary<string, Gta5File>(StringComparer.OrdinalIgnoreCase);
        foreach (var archive in archives)
            foreach (var entry in archive.Entries)
                if (!entry.IsDirectory)
                    byPath.TryAdd(archive.Path + "\\" + entry.Path, new Gta5File(archive, entry));

        return new Gta5FileSystem(root, keys, topLevel, archives, byPath,
            errors.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToList());
    }

    public Gta5File? Find(string path) =>
        _byPath.TryGetValue(path.Replace('/', '\\').Trim('\\'), out var file) ? file : null;

    public byte[] ReadFile(Gta5File file) => file.Read();

    public IReadOnlyList<Rpf7Archive> Mount(string diskPath)
    {
        var full = System.IO.Path.GetFullPath(diskPath);
        if (!Rpf7Archive.IsRpf7(full))
            throw new InvalidDataException($"{System.IO.Path.GetFileName(full)} is not an RPF7 archive.");
        string name = MountFolder + "\\" + System.IO.Path.GetFileName(full);
        for (int i = 2; _topLevel.Any(a => a.Path.Equals(name, StringComparison.OrdinalIgnoreCase)); i++)
            name = MountFolder + "\\" + System.IO.Path.GetFileNameWithoutExtension(full) + $" ({i}).rpf";
        var top = Rpf7Archive.Open(full, Keys, name);
        var all = new List<Rpf7Archive>();
        var errors = new ConcurrentBag<Gta5LoadError>();
        Collect(top, all, errors);
        _topLevel.Add(top);
        _archives.AddRange(all);
        foreach (var archive in all)
            foreach (var entry in archive.Entries)
                if (!entry.IsDirectory)
                    _byPath.TryAdd(archive.Path + "\\" + entry.Path, new Gta5File(archive, entry));
        if (!errors.IsEmpty)
            _errors.AddRange(errors);
        return all;
    }

    public IEnumerable<Gta5File> Under(string prefix)
    {
        var p = prefix.Replace('/', '\\').Trim('\\');
        if (p.Length == 0)
            return Files;
        return UnderPrefix(p);
    }

    private IEnumerable<Gta5File> UnderPrefix(string prefix)
    {
        foreach (var (path, file) in _byPath)
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && (path.Length == prefix.Length || path[prefix.Length] == '\\'))
                yield return file;
    }

    public void Dispose()
    {
        foreach (var a in _topLevel)
            a.Dispose();
    }

    private static void Collect(Rpf7Archive archive, List<Rpf7Archive> all, ConcurrentBag<Gta5LoadError> errors)
    {
        all.Add(archive);
        foreach (var entry in archive.Entries)
        {
            if (!entry.IsArchive)
                continue;
            try
            {
                Collect(archive.OpenNested(entry), all, errors);
            }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException)
            {
                errors.Add(new Gta5LoadError(archive.Path + "\\" + entry.Path, e.Message));
            }
        }
    }

    private static bool IsUnderMods(string root, string path)
    {
        var rel = System.IO.Path.GetRelativePath(root, path);
        return rel.StartsWith("mods" + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
