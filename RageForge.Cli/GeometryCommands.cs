/* RAGEFORGE - World Geometry Commands */

using System.Globalization;
using System.Numerics;
using RageForge.Gta6.Index;
using RageForge.Gta6.Rpf9;
using RageForge.Gta6.World;

static partial class GeometryCommands
{
    public static int? Run(string[] args)
    {
        if (args.Length < 2) return null;
        Func<string, IReadOnlyList<IndexEntry>, int>? command = args[0] switch
        {
            "grass" when args.Length >= 3 => (root, index) => Grass(root, index, args[2], Area(args, 3), args.Contains("--rebuild")),
            "interiors" when args.Length >= 3 => (root, index) => Interiors(root, index, args[2], args.Length >= 4 && !args[3].StartsWith("--") ? args[3] : null),
            "interior-export" when args.Length >= 4 => (root, index) => InteriorExport(root, index, args[2], args[3], args),
            "surfaces" when args.Length >= 3 => (root, index) => Surfaces(root, index, args[2], args.Contains("--rebuild")),
            "link-archetypes" => (root, index) => LinkArchetypes(root, index),
            "heightmap-levels" when args.Length >= 3 => (root, index) => LevelsHeightMap(root, index, args[2]),
            _ => null,
        };
        if (command is null) return null;
        string gameRoot = args[1];
        TocCipher.Use(gameRoot);
        try
        {
            var index = GameIndexer.LoadCached(gameRoot, GameIndexer.DefaultIndexDir);
            if (index.Count == 0)
            {
                Console.Error.WriteLine("No index for this game folder. Run 'rageforge index' first.");
                return 1;
            }
            return command(gameRoot, index);
        }
        finally
        {
            TocCipher.Shutdown();
        }
    }

    private static (Vector2 Centre, float Radius)? Area(string[] args, int at) =>
        args.Length >= at + 3 && float.TryParse(args[at], CultureInfo.InvariantCulture, out float x)
        && float.TryParse(args[at + 1], CultureInfo.InvariantCulture, out float y)
        && float.TryParse(args[at + 2], CultureInfo.InvariantCulture, out float radius)
            ? (new Vector2(x, y), radius) : null;

    private static Dictionary<uint, string> ModelNames(IReadOnlyList<IndexEntry> index)
    {
        var names = new Dictionary<uint, string>();
        foreach (var e in index)
            if (e.Tag is "dr" or "ft" or "dd") names.TryAdd(RageForge.Core.Hashing.Joaat.Hash(e.Name), e.Name);
        return names;
    }

    private static void Progress(string label, (int Done, int Total) p) => Console.Error.Write($"\r{label} {p.Done:N0} / {p.Total:N0}    ");
}

sealed class CountProgress(Action<(int Done, int Total)> report) : IProgress<(int Done, int Total)>
{
    public void Report((int Done, int Total) value) => report(value);
}
