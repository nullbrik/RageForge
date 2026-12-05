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
        ["lods", var root, var x, var y, var z, ..] => Lods(root, x, y, z, rest.Length >= 6 ? rest[5] : ""),
        ["meta", var root, var path, ..] => MetaDump(root, path, Count(rest, 3, 3)),
        _ => null,
    };

    private static void PrintWorldUsage()
    {
        Console.WriteLine("  rageforge rdr2 ymap <gameRoot> <ymap> [n]              Describe a map placement file and its first entities");
        Console.WriteLine("  rageforge rdr2 ytyp <gameRoot> <ytyp> [n]              Describe the archetypes of a map types file");
        Console.WriteLine("  rageforge rdr2 world <gameRoot> [ymap]                 Index the map, link its LODs and resolve archetypes to models");
        Console.WriteLine("  rageforge rdr2 meta <gameRoot> <file> [n]              Dump the classes and the root object of an RSC8 meta file");
        Console.WriteLine("  rageforge rdr2 lods <gameRoot> <x> <y> <z> [filter]     Entities the LOD tree shows from a camera position");
    }

    private static int Ymap(string root, string path, int take)
    {
        using var fs = OpenFs(root);
        var file = Require(fs, path);
        var meta = Rsc8Meta.Read(file.ReadResource());
        var map = Rdr2MapData.Read(meta);
        var lights = Rdr2LodLights.Read(meta);
        var names = fs.Context.Names;
        Console.WriteLine($"{file.Path}: name {names.NameOr(map.Name)}, parent {(map.ParentName == 0 ? "-" : names.NameOr(map.ParentName))}, flags 0x{map.Flags:X}, content 0x{map.ContentFlags:X}");
        Console.WriteLine($"  streaming {map.StreamingMin} .. {map.StreamingMax}");
        Console.WriteLine($"  entities  {map.EntitiesMin} .. {map.EntitiesMax}");
        Console.WriteLine($"  {map.Placements.Count:N0} entities ({map.Interiors.Count:N0} interior instances), {map.SkippedEntities:N0} other entity types skipped{(Rdr2MapData.IsScripted(map) ? ", script-managed" : "")}");
        if (lights.Distant.Length > 0)
            Console.WriteLine($"  {lights.Distant.Length:N0} distant lights, first at {lights.Distant[0].Position} colour {lights.Distant[0].R},{lights.Distant[0].G},{lights.Distant[0].B} intensity {lights.Distant[0].Intensity:G4}");
        if (lights.Lod.Length > 0)
            Console.WriteLine($"  {lights.Lod.Length:N0} LOD lights, first type {lights.Lod[0].Type} falloff {lights.Lod[0].Falloff:G4} exponent {lights.Lod[0].FalloffExponent:G4} hours 0x{lights.Lod[0].TimeAndStateFlags & 0xFFFFFF:X6}");
        foreach (var g in map.Placements.GroupBy(p => p.Level).OrderBy(g => g.Key))
            Console.WriteLine($"    {g.Key,-9} {g.Count(),6:N0}");
        foreach (var p in map.Placements.Take(take))
            Console.WriteLine($"  {names.NameOr(p.Archetype),-40} pos {p.Position.X,9:F2} {p.Position.Y,9:F2} {p.Position.Z,8:F2}  scale {p.Scale.X:F2}/{p.Scale.Z:F2}  {p.Level} lod {p.LodDistance:F0} child {p.ChildLodDistance:F0} parent {p.LodParent} children {p.ChildCount} flags 0x{p.Flags:X}");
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
        var lightMaps = world.LodLightMaps().ToList();
        Console.WriteLine($"Lights: {world.DistantLights.Count:N0} distant, {lightMaps.Sum(m => world.LodLightsOf(m).Count()):N0} LOD lights paired in {lightMaps.Count:N0} ymaps");
        var exponents = lightMaps.SelectMany(m => world.LodLightsOf(m)).GroupBy(l => l.Lod.FalloffExponent).OrderByDescending(g => g.Count()).Take(8);
        Console.WriteLine($"LOD light falloff exponents: {string.Join(", ", exponents.Select(g => $"{g.Key:G4} x{g.Count()}"))}");
        Console.WriteLine($"Weathers: {string.Join(", ", world.Weathers.Names)} ({world.Weathers.Unreadable} unreadable)");
        Console.WriteLine($"Map state: {index.EnabledMapCount:N0} ymaps enabled, {world.ScriptedMaps:N0} script-managed ymaps disabled; {world.CullBoxes.Count:N0} cull boxes ({world.CullBoxes.Count(b => b.Enabled):N0} enabled)");
        Console.WriteLine($"Interiors: {world.InteriorCount:N0} interior archetypes, {world.InteriorInstances:N0} placed interior instances");
        if (ymap is null) return 0;
        var file = Require(fs, ymap);
        int at = world.MapOf(file);
        var map = Rdr2MapData.Read(file.ReadResource());
        var center = (map.EntitiesMin + map.EntitiesMax) * 0.5f;
        var maps = world.MapsAt(center);
        Console.WriteLine($"{Path.GetFileName(file.Path)} is map {at}; {maps.Count} ymaps stream at {center.X:F0}, {center.Y:F0}, {center.Z:F0} ({Rdr2CullBoxes.Culled(world.CullBoxes, center).Count:N0} containers culled there)");
        int known = 0, model = 0, total = 0;
        var missing = new Dictionary<ArchetypeAsset, int>();
        foreach (int m in maps)
            foreach (var p in world.Expand(world.ReadMap(m)).Select(d => d.Placement))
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

    private static int Lods(string root, string x, string y, string z, string filter)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var eye = new System.Numerics.Vector3(float.Parse(x, inv), float.Parse(y, inv), float.Parse(z, inv));
        using var fs = OpenFs(root);
        var world = Rdr2World.Build(fs.Files, null);
        var index = world.Index;
        var names = fs.Context.Names;
        var tree = new RageForge.Gta5.Maps.Gta5LodTree(index.EntityCount);
        var label = new Dictionary<int, string>();
        foreach (int m in world.MapsAt(eye))
        {
            var placed = world.ReadMap(m).Placements;
            int first = index.BaseOf(m), count = Math.Min(placed.Count, index.Map(m).Count);
            var nodes = new List<RageForge.Gta5.Maps.Gta5LodNode>(count);
            for (int i = 0; i < count; i++)
            {
                nodes.Add(RageForge.Gta5.Maps.Gta5LodNode.From(first + i, index.ParentOf(first + i), placed[i], world.Archetype(placed[i].Archetype)?.LodDistance ?? 0f));
                label[first + i] = $"{names.NameOr(placed[i].Archetype)} [{world.NameOfMap(m)} {placed[i].Level}] id {first + i} parent {index.ParentOf(first + i)} children {placed[i].ChildCount} lod {placed[i].LodDistance:F0}/{placed[i].ChildLodDistance:F0} at {placed[i].Position.X:F0} {placed[i].Position.Y:F0} {placed[i].Position.Z:F0}";
            }
            tree.Add(nodes);
        }
        tree.Update(eye);
        var shown = label.Where(kv => tree.Visible[kv.Key] != 0 && kv.Value.Contains(filter, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Value).OrderBy(s => s, StringComparer.Ordinal).ToList();
        Console.WriteLine($"{tree.Count:N0} nodes, {tree.Shown:N0} shown, {shown.Count:N0} match \"{filter}\"");
        foreach (var s in shown)
            Console.WriteLine($"  {s}");
        return 0;
    }

    private static int MetaDump(string root, string path, int take)
    {
        using var fs = OpenFs(root);
        var file = Require(fs, path);
        var meta = Rsc8Meta.Read(file.ReadResource());
        Console.WriteLine($"{file.Path}: {meta.Classes.Count} classes, {meta.Blocks.Count} blocks, root block {meta.RootBlock}");
        foreach (var c in meta.Classes.OrderBy(c => c.Name))
        {
            Console.WriteLine($"  class 0x{c.Name:X8} size {c.Size}");
            foreach (var f in c.Entries)
                Console.WriteLine($"    0x{f.Name:X8} @{f.Offset,-4} type 0x{f.Type:X2} ref {f.Reference} typename 0x{f.TypeName:X8}");
        }
        if (meta.Root is { } r) DumpObject(r, take, "", 0);
        return 0;
    }

    private static void DumpObject(Rsc8MetaObject o, int take, string indent, int depth)
    {
        Console.WriteLine($"{indent}object 0x{o.Type.Name:X8} at {o.At.Block}+0x{o.At.Offset:X}");
        foreach (var f in o.Type.Entries)
        {
            if (f.Name == Rsc8Meta.ArrayInfo) continue;
            if (f.Type == Rsc8Meta.ArrayType)
            {
                var items = o.Objects(f.Name);
                var raw = o.U32s(f.Name);
                Console.WriteLine($"{indent}  0x{f.Name:X8} array: {items.Count} objects, {raw.Count} words{(raw.Count > 0 ? " [" + string.Join(" ", raw.Take(8).Select(v => $"0x{v:X8}")) + "]" : "")}");
                if (depth < 3)
                    foreach (var item in items.Take(take))
                        DumpObject(item, take, indent + "    ", depth + 1);
            }
            else
                Console.WriteLine($"{indent}  0x{f.Name:X8} type 0x{f.Type:X2} = 0x{o.U32(f.Name):X8} ({o.F32(f.Name)})");
        }
    }
}
