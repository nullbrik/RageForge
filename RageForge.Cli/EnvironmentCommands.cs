/* RAGEFORGE - Environment Commands */

using System.Numerics;
using System.Text.Json;
using RageForge.Gta6.Index;
using RageForge.Gta6.Rpf9;
using RageForge.Gta6.World;

static partial class EnvironmentCommands
{
    public static int? Run(string[] args)
    {
        if (args.Length < 3) return null;
        Func<string, IReadOnlyList<IndexEntry>, string, int>? command = args[0] switch
        {
            "env-docs" => Docs,
            "ocean" => OceanData,
            "game-shapes" => GameShapeData,
            "world-env" => WorldEnvData,
            "timecycle-regions" => TimecycleRegionData,
            "ptfx" => (root, index, output) => ParticleData(root, index, output, args.Length > 3 ? args[3] : null),
            "inland-water" => InlandWaterData,
            "interior-probes" => InteriorProbeData,
            "water-grids" => (root, index, output) => WaterGridData(root, index, output, args.Contains("--tiles")),
            _ => null,
        };
        if (command is null) return null;
        string root = args[1], output = args[2];
        TocCipher.Use(root);
        try
        {
            var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
            if (index.Count == 0)
            {
                Console.Error.WriteLine("No index for this game folder. Run 'rageforge index' first.");
                return 1;
            }
            Directory.CreateDirectory(output);
            return command(root, index, output);
        }
        finally
        {
            TocCipher.Shutdown();
        }
    }

    public static void PrintUsage()
    {
        Console.WriteLine("World environment (GTA VI):");
        Console.WriteLine("  rageforge env-docs <game> <out>               every XML document of common.rpf, one file per document, with a list of roots");
        Console.WriteLine("  rageforge ocean <game> <out>                  ocean presets, calming curves, wave spectra, shore wave patches and constants, water globals");
        Console.WriteLine("  rageforge water-grids <game> <out> [--tiles]  water fog, height and shore grids placed on the map, mean sea level and ocean control maps");
        Console.WriteLine("  rageforge inland-water <game> <out>           river, canal, creek and lake tiles placed on the map, with their height scale (sloped tiles)");
        Console.WriteLine("  rageforge interior-probes <game> <out>        interior reflection probes placed in the world through every placed interior");
        Console.WriteLine("  rageforge game-shapes <game> <out>            game shape volumes: fog volumes with profiles, timecycle modifier volumes, named locations, all nodes");
        Console.WriteLine("  rageforge world-env <game> <out>              fog volumes and profiles, custom clouds, trains, procedural tags, region tints, scenic views, parking splines, sprinklers, visual settings");
        Console.WriteLine("  rageforge timecycle-regions <game> <out>      timecycle modifier volumes of the map files, modifier file names");
        Console.WriteLine("  rageforge ptfx <game> <out> [filter]          particle effect dictionaries: effect, emitter and particle rules, keyframe properties and textures");
    }

    private static string Safe(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_'));

    public static int Docs(string root, IReadOnlyList<IndexEntry> index, string output)
    {
        var docs = EnvironmentDocuments.Load(index, root);
        using var list = new StreamWriter(Path.Combine(output, "documents.tsv"));
        foreach (var d in docs)
        {
            File.WriteAllBytes(Path.Combine(output, Safe(d.Root) + "__" + Safe(d.Source) + ".xml"), d.Data);
            list.WriteLine($"{d.Root}\t{d.Source}\t{d.Data.Length}");
        }
        foreach (var g in docs.GroupBy(d => d.Root).OrderBy(g => g.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {g.Key,-48} {g.Count(),5}");
        Console.WriteLine($"{docs.Count:N0} documents -> {output}");
        return 0;
    }

    private static Utf8JsonWriter Json(string path) => new(File.Create(path), new JsonWriterOptions { Indented = true });

    private static void Vec(Utf8JsonWriter w, string name, Vector3 v)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(v.X);
        w.WriteNumberValue(v.Y);
        w.WriteNumberValue(v.Z);
        w.WriteEndArray();
    }

    private static void Vec(Utf8JsonWriter w, string name, Vector2 v)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(v.X);
        w.WriteNumberValue(v.Y);
        w.WriteEndArray();
    }
}
