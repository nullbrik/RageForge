/* RAGEFORGE - Animation Track Commands */

using RageForge.Gta6.Anim;
using RageForge.Gta6.Index;
using RageForge.Gta6.Names;

static class AnimCommands
{
    public static int? Run(string[] args) => args switch
    {
        ["anim-tracks", var root, var filter, ..] => Tracks(root, filter, args.Length >= 4 && int.TryParse(args[3], out var n) ? n : 20),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Animation tracks:");
        Console.WriteLine("  rageforge anim-tracks <gameRoot> <dictFilter> [n] Track kinds (bones, facial, camera lens, generic) of matching clip dictionaries");
    }

    private static int Tracks(string root, string filter, int max)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0) { Console.Error.WriteLine($"No index for '{root}'. Run 'rageforge index {root}' first."); return 1; }
        var catalog = AnimationCatalog.Load(root, index, GameIndexer.DefaultIndexDir);
        var names = NameDictionary.Current;
        int shown = 0;
        foreach (var d in catalog.Dictionaries.Where(d => d.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            if (shown++ >= max) break;
            ClipDictionary? cd;
            try { cd = catalog.Open(d); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { cd = null; }
            if (cd is null) { Console.WriteLine($"{d.Name}: not decoded"); continue; }
            Console.WriteLine($"{d.Name}: {cd.Animations.Count} animations, {cd.Clips.Count} clips");
            foreach (var g in cd.Animations.SelectMany(a => a.Tracks).GroupBy(t => t.Kind).OrderByDescending(g => g.Count()))
            {
                var targets = g.Select(t => t.Bone).Distinct().Take(6).Select(b => names.Lookup(b) ?? $"0x{b:x8}");
                Console.WriteLine($"  {TrackKinds.Name(g.Key),-22} {g.Count(),6} tracks  {g.First().Value,-10} {string.Join(", ", targets)}");
            }
        }
        return 0;
    }
}
