/* RAGEFORGE - Interior Commands */

using System.Numerics;
using System.Text.Json;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Index;

static partial class GeometryCommands
{
    public static int Interiors(string root, IReadOnlyList<IndexEntry> index, string output, string? query)
    {
        var models = ModelLookup.Build(index).Models;
        var catalog = RageForge.Gta6.Export.Gta6InteriorExporter.Catalog(root, index, models);
        var rows = query is null ? catalog : [.. RageForge.Gta6.Export.Gta6InteriorExporter.Match(catalog, query)];
        Directory.CreateDirectory(output);
        using (var wFile = File.Create(Path.Combine(output, "interiors.json"))) using (var w = new Utf8JsonWriter(wFile, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartArray();
            foreach (var i in rows)
            {
                w.WriteStartObject();
                w.WriteString("archetype", i.Hash);
                w.WriteString("display", i.Display);
                w.WriteString("file", $"{i.File.Archive}@{i.File.Offset:x}");
                w.WriteNumber("entities", i.Layout.Entities.Length);
                w.WriteNumber("set_entities", i.Layout.SetEntities.Count());
                w.WriteNumber("rooms", i.Layout.Rooms.Count);
                w.WriteNumber("portals", i.Layout.Portals.Count);
                w.WriteNumber("entity_sets", i.Layout.EntitySets.Count);
                WorldLayer.Vector(w, "min", i.Layout.Min);
                WorldLayer.Vector(w, "max", i.Layout.Max);
                w.WriteStartArray("models");
                foreach (var m in i.Models.Take(12)) w.WriteStringValue(m);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        foreach (var i in rows.Take(40))
            Console.WriteLine($"  {i.Hash} {i.Display,-48} {i.Layout.Entities.Length,5} entities {i.Layout.Rooms.Count,4} rooms {i.Layout.Portals.Count,4} portals {i.Layout.EntitySets.Count,3} sets");
        Console.WriteLine($"{catalog.Count:N0} interiors ({catalog.Sum(i => i.Layout.Rooms.Count):N0} rooms, {catalog.Sum(i => i.Layout.Portals.Count):N0} portals, {catalog.Sum(i => i.Layout.EntitySets.Count):N0} entity sets), {rows.Count:N0} listed -> {output}");
        return 0;
    }

    public static int InteriorExport(string root, IReadOnlyList<IndexEntry> index, string query, string output, string[] args)
    {
        var models = ModelLookup.Build(index).Models;
        var catalog = RageForge.Gta6.Export.Gta6InteriorExporter.Catalog(root, index, models);
        var matches = RageForge.Gta6.Export.Gta6InteriorExporter.Match(catalog, query).ToList();
        if (matches.Count == 0)
        {
            Console.Error.WriteLine($"No interior matches '{query}' ({catalog.Count:N0} interiors). Run 'rageforge interiors' to list them.");
            return 1;
        }
        int take = args.Contains("--all-matches") ? matches.Count : 1;
        if (matches.Count > 1 && take == 1)
            Console.Error.WriteLine($"{matches.Count} interiors match; exporting {matches[0].Display} ({matches[0].Hash}). Use --all-matches for every one.");
        string? Value(string flag) => Array.IndexOf(args, flag) is var k && k >= 0 && k + 1 < args.Length ? args[k + 1] : null;
        var sets = args.Select((a, k) => (a, k)).Where(p => p.a == "--set" && p.k + 1 < args.Length).Select(p => args[p.k + 1]).ToList();
        var catalogTextures = args.Contains("--no-textures") ? null : RageForge.Gta6.Model.TextureCatalog.Build(root);
        foreach (var interior in matches.Take(take))
        {
            (Vector3, Quaternion)? world = null;
            if (args.Contains("--world"))
            {
                var instances = RageForge.Gta6.Export.Gta6InteriorExporter.Instances(root, index, interior.Layout.Name);
                int which = int.TryParse(Value("--instance"), out int n) ? n : 0;
                if (which < instances.Count) world = (instances[which].Instance.Position, instances[which].Instance.Rotation);
                else Console.Error.WriteLine($"{interior.Display}: {instances.Count} world instance(s), exporting in interior space.");
            }
            var options = new RageForge.Gta6.Export.InteriorExportOptions(args.Contains("--all-sets"), sets, args.Contains("--portals"), catalogTextures is not null, world);
            string dir = Path.Combine(output, GltfWriter.SafeName($"{interior.Display}_{interior.Hash}"));
            var result = RageForge.Gta6.Export.Gta6InteriorExporter.Export(interior, root, models, catalogTextures, dir, options, new SyncProgress(s => Console.Error.Write($"\r{s,-90}")));
            Console.Error.WriteLine();
            Console.WriteLine($"{interior.Display} ({interior.Hash}): {result.Placed:N0} of {result.Entities:N0} entities placed, {result.Models:N0} models, {result.MissingModels:N0} missing, "
                + $"{result.Rooms} rooms, {result.Sets} entity sets, {result.Portals} portals -> {result.Glb}");
        }
        return 0;
    }
}
