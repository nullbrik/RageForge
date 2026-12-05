/* RAGEFORGE - RDR2 World Commands */

using System.Diagnostics;
using RageForge.Rage.World;
using RageForge.Rdr2;
using RageForge.Rdr2.Maps;

static partial class Rdr2Commands
{
    private static int? RunWorld(string[] rest) => rest switch
    {
        ["ymap", var root, var path, ..] => Ymap(root, path, Count(rest, 3, 10)),
        ["ytyp", var root, var path, ..] => Ytyp(root, path, Count(rest, 3, 10)),
        ["world", var root, ..] => World(root, rest.Length >= 3 ? rest[2] : null),
        _ => null,
    };

    private static void PrintWorldUsage()
    {
        Console.WriteLine("  rageforge rdr2 ymap <gameRoot> <ymap> [n]              Describe a map placement file and its first entities");
        Console.WriteLine("  rageforge rdr2 ytyp <gameRoot> <ytyp> [n]              Describe the archetypes of a map types file");
        Console.WriteLine("  rageforge rdr2 world <gameRoot> [ymap]                 Index the map, link its LODs and resolve archetypes to models");
    }

    private static int Ymap(string root, string path, int take)
    {
        using var fs = OpenFs(root);
        var file = Require(fs, path);
        var map = Rdr2MapData.Read(file.ReadResource());
        var names = fs.Context.Names;
        Console.WriteLine($"{file.Path}: name {names.NameOr(map.Name)}, parent {(map.ParentName == 0 ? "-" : names.NameOr(map.ParentName))}, flags 0x{map.Flags:X}, content 0x{map.ContentFlags:X}");
        Console.WriteLine($"  streaming {map.StreamingMin} .. {map.StreamingMax}");
        Console.WriteLine($"  entities  {map.EntitiesMin} .. {map.EntitiesMax}");
        Console.WriteLine($"  {map.Placements.Count:N0} entities, {map.SkippedEntities:N0} other entity types skipped");
        foreach (var g in map.Placements.GroupBy(p => p.Level).OrderBy(g => g.Key))
            Console.WriteLine($"    {g.Key,-9} {g.Count(),6:N0}");
        foreach (var p in map.Placements.Take(take))
            Console.WriteLine($"  {names.NameOr(p.Archetype),-40} pos {p.Position.X,9:F2} {p.Position.Y,9:F2} {p.Position.Z,8:F2}  scale {p.Scale.X:F2}/{p.Scale.Z:F2}  {p.Level} lod {p.LodDistance:F0} child {p.ChildLodDistance:F0} parent {p.LodParent} children {p.ChildCount}");
        return 0;
    }

    private static int Ytyp(string root, string path, int take)
    {
        using var fs = OpenFs(root);
        var file = Require(fs, path);
        var archetypes = Rdr2MapTypes.Read(file.ReadResource());
        var names = fs.Context.Names;
        Console.WriteLine($"{file.Path}: {archetypes.Count} archetype(s)");
        foreach (var g in archetypes.GroupBy(a => a.Asset).OrderBy(g => g.Key))
            Console.WriteLine($"    {g.Key,-18} {g.Count(),6:N0}");
        foreach (var a in archetypes.Take(take))
            Console.WriteLine($"  {names.NameOr(a.Name),-40} {a.Asset,-18} asset {names.NameOr(a.AssetName),-32} txd {(a.TextureDictionary == 0 ? "-" : names.NameOr(a.TextureDictionary)),-32} lod {a.LodDistance:F0} radius {a.SphereRadius:F1}{(a.ActiveHours is { } h ? $" hours 0x{h:X6}" : "")}");
        return 0;
    }

    private static int World(string root, string? ymap)
    {
        using var fs = OpenFs(root);
        var sw = Stopwatch.StartNew();
        var world = Rdr2World.Build(fs.Files, new Progress<string>(s => Console.Error.WriteLine($"  {s}")));
        var index = world.Index;
        Console.WriteLine($"Indexed in {sw.Elapsed.TotalSeconds:F1} s: {index.MapCount:N0} ymaps ({world.UnreadableMaps:N0} unreadable), {index.EntityCount:N0} entities, {world.ArchetypeCount:N0} archetypes ({world.UnreadableTypes:N0} unreadable ytyp), {world.SkippedEntities:N0} other entity types skipped");
        Console.WriteLine($"LOD links: {index.LinkedEntities:N0} linked, {index.OrphanEntities:N0} without parent, {index.BrokenLinks:N0} broken");
        if (ymap is null) return 0;
        var file = Require(fs, ymap);
        int at = world.MapOf(file);
        var map = Rdr2MapData.Read(file.ReadResource());
        var center = (map.EntitiesMin + map.EntitiesMax) * 0.5f;
        var maps = index.MapsAt(new System.Numerics.Vector2(center.X, center.Y));
        Console.WriteLine($"{Path.GetFileName(file.Path)} is map {at}; {maps.Count} ymaps stream at {center.X:F0}, {center.Y:F0}");
        int known = 0, model = 0, total = 0;
        var missing = new Dictionary<ArchetypeAsset, int>();
        foreach (int m in maps)
            foreach (var p in world.ReadMap(m).Placements)
            {
                total++;
                if (world.Archetype(p.Archetype) is not { } a) continue;
                known++;
                if (world.ModelOf(a) is not null) model++;
                else missing[a.Asset] = missing.GetValueOrDefault(a.Asset) + 1;
            }
        Console.WriteLine($"  {total:N0} entities, {known:N0} with a known archetype, {model:N0} resolved to a model file");
        foreach (var (asset, count) in missing.OrderByDescending(kv => kv.Value))
            Console.WriteLine($"    no model file: {asset} x{count:N0}");
        return 0;
    }
}
