/* RAGEFORGE - World Data Commands */

using RageForge.Gta6.Export;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static class WorldDataCommands
{
    public static int HeightMap(string root, string output)
    {
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0)
        {
            Console.Error.WriteLine("No index for this game folder. Run 'rageforge index' first.");
            return 1;
        }
        if (RageForge.Gta6.World.HeightMap.Load(index, root) is not { } map)
        {
            Console.Error.WriteLine("No world height map found in common.rpf.");
            return 1;
        }
        File.WriteAllBytes(output, Gta6WorldExporter.HeightMapPng(map));
        Console.WriteLine($"{Gta6WorldExporter.Describe(map)} -> {output}");
        return 0;
    }

    public static int Roads(string root, string output)
    {
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (RoadNetwork.Load(index, root) is not { } roads)
        {
            Console.Error.WriteLine("No road network found.");
            return 1;
        }
        var (glb, segments) = Gta6WorldExporter.RoadsGlb(roads);
        File.WriteAllBytes(output, glb);
        Console.WriteLine($"{roads.Nodes.Count:N0} nodes, {roads.Links.Count:N0} links, {segments:N0} road segments -> {output}");
        return 0;
    }

    public static int Animations(string root, string dictionary, string output)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        var clips = Gta6AnimationExporter.FindDictionary(root, index, dictionary);
        if (clips is null)
        {
            Console.Error.WriteLine($"No clip dictionary named '{dictionary}' in anim.rpf.");
            return 1;
        }
        int written = Gta6AnimationExporter.WriteClips(root, index, clips, output, Console.WriteLine);
        Console.WriteLine($"{written} of {clips.Clips.Count} clips of {clips.Name} -> {output}");
        RageForge.Gta6.Rpf9.TocCipher.Shutdown();
        return 0;
    }

    public static int Cutscene(string root, string scene, string output)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        var catalog = RageForge.Gta6.Anim.Cutscenes.Load(root, index, GameIndexer.DefaultIndexDir);
        var names = Gta6AnimationExporter.MatchScenes(catalog, scene);
        if (names.Count != 1 && !names.Contains(scene, StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"{names.Count} scenes match '{scene}' ({catalog.Scenes.Count()} in all):");
            foreach (var n in names.Take(40)) Console.WriteLine("  " + n);
            RageForge.Gta6.Rpf9.TocCipher.Shutdown();
            return names.Count == 0 ? 1 : 0;
        }
        string name = names.FirstOrDefault(n => n.Equals(scene, StringComparison.OrdinalIgnoreCase)) ?? names[0];
        if (Gta6AnimationExporter.Cutscene(root, index, catalog, name, output, Console.WriteLine) is not { } result)
        {
            Console.Error.WriteLine($"{name}: no readable clip dictionary.");
            RageForge.Gta6.Rpf9.TocCipher.Shutdown();
            return 1;
        }
        Console.WriteLine($"{result.Name}: {result.Written} of {result.Clips} clips written, {result.Unresolved} windows without animation, {result.Peds} peds and {result.Props} props in the scene files");
        RageForge.Gta6.Rpf9.TocCipher.Shutdown();
        return 0;
    }
}
