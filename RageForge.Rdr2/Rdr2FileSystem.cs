/* RAGEFORGE - RDR2 File System */

using System.Collections.Concurrent;
using RageForge.Rdr2.Resources;
using RageForge.Rdr2.Rpf8;

namespace RageForge.Rdr2;

public sealed record Rdr2File(Rpf8Archive? Archive, Rpf8Entry Entry, string? LoosePath = null)
{
    public string Path => LoosePath ?? Archive!.Path + "\\" + Entry.Path;

    public bool IsLoose => LoosePath is not null;

    public string Container => LoosePath is { } p ? System.IO.Path.GetDirectoryName(p) ?? string.Empty : Archive!.Path;

    public byte[] Read() => LoosePath is { } p ? File.ReadAllBytes(p) : Archive!.ReadFile(Entry);

    public Rsc8Resource ReadResource() => LoosePath is { } p
        ? Rsc8Resource.FromFile(File.ReadAllBytes(p))
        : new Rsc8Resource(Archive!.ReadResourceData(Entry), Entry.VirtualFlags, Entry.PhysicalFlags);

    public static Rdr2File Loose(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        return new Rdr2File(null, Rpf8Entry.ForLooseFile(full), full);
    }
}

public sealed record Rdr2LoadError(string Path, string Message);

public sealed class Rdr2FileSystem : IDisposable
{
    public const string MountFolder = "opened";

    private readonly List<Rpf8Archive> _topLevel;
    private readonly List<Rpf8Archive> _archives;
    private readonly Dictionary<string, Rdr2File> _byPath;
    private readonly List<Rdr2LoadError> _errors;

    private Rdr2FileSystem(string root, Rpf8Context context, List<Rpf8Archive> topLevel, List<Rpf8Archive> archives,
        Dictionary<string, Rdr2File> byPath, List<Rdr2LoadError> errors)
    {
        GameRoot = root;
        Context = context;
        _topLevel = topLevel;
        _archives = archives;
        _byPath = byPath;
        _errors = errors;
    }

    public string GameRoot { get; }
    public Rpf8Context Context { get; }
    public IReadOnlyList<Rpf8Archive> TopLevelArchives => _topLevel;
    public IReadOnlyList<Rpf8Archive> Archives => _archives;
    public IReadOnlyCollection<Rdr2File> Files => _byPath.Values;
    public IReadOnlyList<Rdr2LoadError> Errors => _errors;

    public static Rdr2FileSystem Open(string gameRoot, Rpf8Context context, IProgress<string>? progress = null)
    {
        var root = System.IO.Path.GetFullPath(gameRoot);
        var paths = Directory.EnumerateFiles(root, "*.rpf", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var opened = new ConcurrentDictionary<int, List<Rpf8Archive>>();
        var errors = new ConcurrentBag<Rdr2LoadError>();
        var tops = new Rpf8Archive?[paths.Count];
        int done = 0;
        try
        {
            Parallel.For(0, paths.Count, i =>
            {
                var rel = System.IO.Path.GetRelativePath(root, paths[i]);
                try
                {
                    if (!Rpf8Archive.IsRpf8(paths[i]))
                    {
                        errors.Add(new Rdr2LoadError(rel, "not an RPF8 archive"));
                        return;
                    }
                    var top = Rpf8Archive.Open(paths[i], context, rel);
                    tops[i] = top;
                    var all = new List<Rpf8Archive>();
                    Collect(top, all, errors);
                    opened[i] = all;
                }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
                {
                    errors.Add(new Rdr2LoadError(rel, e.Message));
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
        var byPath = new Dictionary<string, Rdr2File>(StringComparer.OrdinalIgnoreCase);
        foreach (var archive in archives)
            Index(archive, byPath);
        return new Rdr2FileSystem(root, context, topLevel, archives, byPath,
            errors.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToList());
    }

    public Rdr2File? Find(string path) =>
        _byPath.TryGetValue(path.Replace('/', '\\').Trim('\\'), out var file) ? file : null;

    public IReadOnlyList<Rpf8Archive> Mount(string diskPath)
    {
        var full = System.IO.Path.GetFullPath(diskPath);
        if (!Rpf8Archive.IsRpf8(full))
            throw new InvalidDataException($"{System.IO.Path.GetFileName(full)} is not an RPF8 archive.");
        string name = MountFolder + "\\" + System.IO.Path.GetFileName(full);
        for (int i = 2; _topLevel.Any(a => a.Path.Equals(name, StringComparison.OrdinalIgnoreCase)); i++)
            name = MountFolder + "\\" + System.IO.Path.GetFileNameWithoutExtension(full) + $" ({i}).rpf";
        var top = Rpf8Archive.Open(full, Context, name);
        var all = new List<Rpf8Archive>();
        var errors = new ConcurrentBag<Rdr2LoadError>();
        Collect(top, all, errors);
        _topLevel.Add(top);
        _archives.AddRange(all);
        foreach (var archive in all)
            Index(archive, _byPath);
        _errors.AddRange(errors);
        return all;
    }

    public IEnumerable<Rdr2File> Under(string prefix)
    {
        var p = prefix.Replace('/', '\\').Trim('\\');
        if (p.Length == 0)
            return Files;
        return UnderPrefix(p);
    }

    private IEnumerable<Rdr2File> UnderPrefix(string prefix)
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

    private static void Index(Rpf8Archive archive, Dictionary<string, Rdr2File> byPath)
    {
        foreach (var entry in archive.Entries)
            byPath.TryAdd(archive.Path + "\\" + entry.Path, new Rdr2File(archive, entry));
    }

    private static void Collect(Rpf8Archive archive, List<Rpf8Archive> all, ConcurrentBag<Rdr2LoadError> errors)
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
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException or InvalidOperationException)
            {
                errors.Add(new Rdr2LoadError(archive.Path + "\\" + entry.Path, e.Message));
            }
        }
    }
}
