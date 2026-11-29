/* RAGEFORGE - Cutscenes */

using System.Collections.Concurrent;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Anim;

public sealed record SceneDictionary(string Name, IndexEntry Entry, uint[] Animations);

public sealed class Cutscenes
{
    private const string Prefix = "cin@";
    private const int CacheVersion = 2;

    public required string Root { get; init; }
    public required IReadOnlyList<SceneDictionary> Dictionaries { get; init; }

    public IEnumerable<string> Scenes => Dictionaries.Select(d => d.Name).Where(n => !IsPart(n)).Order(StringComparer.OrdinalIgnoreCase);

    public static bool IsPart(string name) => name.LastIndexOf('-') is var dash and > 0 && int.TryParse(name.AsSpan(dash + 1), out _);

    public static Cutscenes Load(string root, IReadOnlyList<IndexEntry> index, string cacheDir)
    {
        string cache = Path.Combine(cacheDir, "cutscenes.txt");
        var byKey = index.Where(Candidate).GroupBy(e => (e.Archive, e.Offset)).ToDictionary(g => g.Key, g => g.First());
        var found = new List<SceneDictionary>();
        if (File.Exists(cache) && File.ReadLines(cache).FirstOrDefault() == $"v{CacheVersion}")
            foreach (var line in File.ReadLines(cache).Skip(1))
            {
                var f = line.Split('\t');
                if (f.Length == 4 && ulong.TryParse(f[2], out ulong offset) && byKey.TryGetValue((f[1], offset), out var e))
                    found.Add(new SceneDictionary(f[0], e, f[3].Length == 0 ? [] : [.. f[3].Split(',').Select(k => Convert.ToUInt32(k, 16))]));
            }
        if (found.Count == 0)
        {
            var bag = new ConcurrentBag<SceneDictionary>();
            Parallel.ForEach(byKey.Values, e =>
            {
                try
                {
                    var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                    if (ClipDictionary.NameOf(r) is { } n && n.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                        bag.Add(new SceneDictionary(n, e, [.. ClipDictionary.AnimationKeys(r)]));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
                {
                }
            });
            found = [.. bag.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)];
            Directory.CreateDirectory(cacheDir);
            File.WriteAllLines(cache, [$"v{CacheVersion}", .. found.Select(d => $"{d.Name}\t{d.Entry.Archive}\t{d.Entry.Offset}\t{string.Join(',', d.Animations.Select(k => k.ToString("x8")))}")]);
        }
        return new Cutscenes { Root = root, Dictionaries = found };
    }

    private static bool Candidate(IndexEntry e) =>
        e.Kind is ResourceKind.Resource or ResourceKind.RageObj && e.Archive.StartsWith("pack/", StringComparison.OrdinalIgnoreCase);

    public ClipDictionary? Open(string scene)
    {
        var baseDict = Dictionaries.FirstOrDefault(d => d.Name.Equals(scene, StringComparison.OrdinalIgnoreCase));
        if (baseDict is null) return null;
        var bases = Dictionaries.Where(d => !IsPart(d.Name)).Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parts = Dictionaries.Where(d => IsPart(d.Name) && d.Name.StartsWith(baseDict.Name, StringComparison.OrdinalIgnoreCase) && Owner(GroupOf(d.Name), bases) is { } owner && owner.Equals(baseDict.Name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => GroupOf(d.Name).Length == baseDict.Name.Length ? 0 : 1).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var loaded = new ClipDictionary?[parts.Count + 1];
        Parallel.For(0, loaded.Length, i =>
        {
            var d = i == 0 ? baseDict : parts[i - 1];
            loaded[i] = ClipDictionary.Parse(d.Entry.Load(Path.Combine(Root, d.Entry.Archive), withGfx: false));
        });
        return loaded[0]?.Join(loaded.Skip(1).OfType<ClipDictionary>());
    }

    private static string GroupOf(string part) => part[..part.LastIndexOf('-')];

    private static string? Owner(string group, HashSet<string> bases)
    {
        if (bases.Contains(group)) return group;
        string? best = null;
        foreach (var b in bases)
            if (group.StartsWith(b, StringComparison.OrdinalIgnoreCase) && b.Length > (best?.Length ?? 0)) best = b;
        return best;
    }
}
