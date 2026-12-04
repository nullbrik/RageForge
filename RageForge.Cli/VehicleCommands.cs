/* RAGEFORGE - Vehicle Commands */

using System.Globalization;
using RageForge.Gta6.Index;
using RageForge.Gta6.Vehicles;
using RageForge.Gta6.World;

static class VehicleCommands
{
    public static int? Run(string[] args)
    {
        return args switch
        {
            ["vehicles", var root] => WithLibrary(root, Vehicles),
            ["vehicle", var root, var name] => WithLibrary(root, l => { Console.Write(l.Describe(name)); return 0; }),
            ["handling", var root] => WithLibrary(root, Handling),
            ["handling", var root, var name] => WithLibrary(root, l => { Console.Write(l.Handling.Describe(l.Data?.HandlingOf(VehicleAssembler.ModelOf(name)) is { } h and not 0 ? h : VehicleAssembler.ModelOf(name), l.NameOf)); return 0; }),
            ["liveries", var root] => WithLibrary(root, Liveries),
            ["plates", var root] => WithLibrary(root, Plates),
            ["paints", var root] => WithLibrary(root, Paints),
            ["weapons", var root] => WithLibrary(root, Weapons),
            ["weapon", var root, var name] => WithLibrary(root, l => { Console.Write(l.DescribeWeapon(name)); return 0; }),
            _ => null,
        };
    }

    public static void PrintUsage()
    {
        Console.WriteLine("  vehicles <gameRoot>                 vehicle models with configurations, variations and handling");
        Console.WriteLine("  vehicle <gameRoot> <model>          everything known about one vehicle");
        Console.WriteLine("  handling <gameRoot> [model]         vehicle handling records");
        Console.WriteLine("  liveries <gameRoot>                 vehicle liveries and their stickers");
        Console.WriteLine("  plates <gameRoot>                   number plate definitions and window tints");
        Console.WriteLine("  paints <gameRoot>                   paint coats and surfaces of the vehicle library");
        Console.WriteLine("  weapons <gameRoot>                  weapon families, slots and presets");
        Console.WriteLine("  weapon <gameRoot> <model>           one weapon family");
    }

    private static int WithLibrary(string root, Func<VehicleLibrary, int> run)
    {
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0)
        {
            Console.Error.WriteLine("No index for this game folder. Run 'rageforge index' first.");
            return 1;
        }
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        try { return run(new VehicleLibrary(index, root)); }
        finally { RageForge.Gta6.Rpf9.TocCipher.Shutdown(); }
    }

    private static int Vehicles(VehicleLibrary l)
    {
        if (l.Data is not { } data) { Console.Error.WriteLine("No vehicle data found."); return 1; }
        foreach (var model in data.Configurations.Select(c => c.Model).Distinct().OrderBy(l.NameOf, StringComparer.Ordinal))
        {
            uint handling = data.HandlingOf(model);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{l.NameOf(model),-28} configurations {data.ConfigurationsOf(model).Count(),3}  variations {data.VariationsOf(model).Count(),3}  handling {(handling != 0 ? l.NameOf(handling) : "-"),-20} {(l.Handling.Records.ContainsKey(handling) ? "" : "(no record)")}"));
        }
        return 0;
    }

    private static int Handling(VehicleLibrary l)
    {
        foreach (var r in l.Handling.Records.Values.OrderBy(r => l.NameOf(r.Name), StringComparer.Ordinal))
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{l.NameOf(r.Name),-28} base {(r.Base != 0 ? l.NameOf(r.Base) : "-"),-24} mass {l.Handling.Find(r.Name, "fMass")?.ToString("0.#", CultureInfo.InvariantCulture) ?? "?",8}  components {r.Components.Count}"));
        Console.WriteLine($"{l.Handling.Records.Count} handling records");
        return 0;
    }

    private static int Liveries(VehicleLibrary l)
    {
        foreach (var g in l.Liveries.Liveries.GroupBy(x => x.Model).OrderBy(g => l.NameOf(g.Key), StringComparer.Ordinal))
        {
            Console.WriteLine(l.NameOf(g.Key));
            foreach (var livery in g)
            {
                Console.WriteLine($"  brand {MetaJson.Hex(livery.Brand)}");
                foreach (var s in livery.Stickers)
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    slot {MetaJson.Hex(s.Slot)} option {s.Option + 1}/{s.Options} {s.Probability:0.#}%  sticker {(s.Sticker is { } k ? $"{MetaJson.Hex(k.Name)} tex {k.Texture:x16}{(k.Mask ? " mask" : "")}" : "-")}  layout {(s.Layout is { } x ? $"zones [{string.Join(',', x.Zones)}] pos {x.Position.X:0.###},{x.Position.Y:0.###} size {x.Size.X:0.###},{x.Size.Y:0.###} rot {x.Rotation:0.#} uv {x.UvSet}" : "-")}"));
            }
        }
        Console.WriteLine($"{l.Liveries.Liveries.Count} liveries, {l.Liveries.Stickers.Count} sticker records");
        return 0;
    }

    private static int Plates(VehicleLibrary l)
    {
        foreach (var p in l.Plates.Plates)
            Console.WriteLine($"plate {MetaJson.Hex(p.Name)}  albedo {p.Albedo:x16}  normal {p.Normal:x16}  font {p.FontAtlas:x16}  glyphs {p.GlyphCount} rows {p.AtlasRows}");
        foreach (var t in l.Plates.WindowTints)
            Console.WriteLine($"window tint {MetaJson.Hex(t.Name)}  colour {t.Colour:x8}");
        return 0;
    }

    private static int Paints(VehicleLibrary l)
    {
        var p = l.Paint;
        foreach (var c in p.Coats.Values.OrderBy(c => c.Name))
            Console.WriteLine($"coat {MetaJson.Hex(c.Name)}: {c.Describe()}");
        Console.WriteLine($"{p.Coats.Count} coats, {p.Surfaces.Count} surfaces, {p.ColourRecords.Count} colour records, {p.Parts.Count} part sets");
        return 0;
    }

    private static int Weapons(VehicleLibrary l)
    {
        foreach (var f in l.Weapons.Families.Values.OrderBy(f => l.NameOf(f.Model), StringComparer.Ordinal))
            Console.WriteLine($"{l.NameOf(f.Model),-32} slots {f.Slots.Count,3}  presets {f.Builds.Count,3}");
        Console.WriteLine($"{l.Weapons.Families.Count} weapon families, {l.Weapons.Components.Count} components");
        return 0;
    }
}
