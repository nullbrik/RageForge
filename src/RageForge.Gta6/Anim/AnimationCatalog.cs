/* RAGEFORGE - Animation Catalog */

using System.Collections.Concurrent;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Anim;

public sealed class AnimationCatalog
{
    private const int CacheVersion = 1;
    private const string Archive = "anim.rpf";

    public required string Root { get; init; }
    public required IReadOnlyList<SceneDictionary> Dictionaries { get; init; }

    public static AnimationCatalog Load(string root, IReadOnlyList<IndexEntry> index, string cacheDir)
    {
        string cache = Path.Combine(cacheDir, "animations.txt");
        var byKey = index.Where(e => e.Archive == Archive && e.Kind is ResourceKind.Resource or ResourceKind.RageObj)
            .GroupBy(e => e.Offset).ToDictionary(g => g.Key, g => g.First());
        var found = new List<SceneDictionary>();
        if (File.Exists(cache) && File.ReadLines(cache).FirstOrDefault() == $"v{CacheVersion}")
            foreach (var line in File.ReadLines(cache).Skip(1))
            {
                var f = line.Split('\t');
                if (f.Length == 2 && ulong.TryParse(f[1], out ulong offset) && byKey.TryGetValue(offset, out var e)) found.Add(new SceneDictionary(f[0], e, []));
            }
        if (found.Count == 0)
        {
            var bag = new ConcurrentBag<SceneDictionary>();
            Parallel.ForEach(byKey.Values, e =>
            {
                try
                {
                    if (ClipDictionary.NameOf(e.Load(Path.Combine(root, e.Archive), withGfx: false)) is { Length: > 0 } n) bag.Add(new SceneDictionary(n, e, []));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
                {
                }
            });
            found = [.. bag.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)];
            Directory.CreateDirectory(cacheDir);
            File.WriteAllLines(cache, [$"v{CacheVersion}", .. found.Select(d => $"{d.Name}\t{d.Entry.Offset}")]);
        }
        return new AnimationCatalog { Root = root, Dictionaries = found };
    }

    public ClipDictionary? Open(SceneDictionary dictionary) =>
        ClipDictionary.Parse(dictionary.Entry.Load(Path.Combine(Root, dictionary.Entry.Archive), withGfx: false));
}
