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
            ["vehicle", var root, var name, "--glb", var output, .. var rest] => WithLibrary(root, l => Glb(l, name, output, rest)),
            ["vehicle", var root, var name, "--parts", var c] => WithLibrary(root, l => { Console.Write(l.DescribeParts(name, int.Parse(c, CultureInfo.InvariantCulture))); return 0; }),
            ["vehicle", var root, var name, "--parts"] => WithLibrary(root, l => { Console.Write(l.DescribeParts(name, 0)); return 0; }),
            ["handling", var root] => WithLibrary(root, Handling),
            ["handling", var root, var name] => WithLibrary(root, l => { Console.Write(l.Handling.Describe(l.Data?.HandlingOf(VehicleAssembler.ModelOf(name)) is { } h and not 0 ? h : VehicleAssembler.ModelOf(name), l.NameOf)); return 0; }),
            ["liveries", var root] => WithLibrary(root, Liveries),
            ["plates", var root] => WithLibrary(root, Plates),
            ["paints", var root] => WithLibrary(root, Paints),
            ["weapons", var root] => WithLibrary(root, Weapons),
            ["weapon", var root, var name, "--glb", var output, .. var rest] => WithLibrary(root, l => WeaponGlb(l, name, output, Option(rest, "--preset"))),
            ["plates", var root, "--png", var output, .. var rest] => WithLibrary(root, l => PlatePngs(l, output, Option(rest, "--text"))),
            ["liveries", var root, "--textures", var output] => WithLibrary(root, l => StickerPngs(l, output)),
            ["vehicle-lights", var root, var name, .. var rest] => WithLibrary(root, l => Lights(l, name, Option(rest, "--seconds"))),
            ["weapon", var root, var name] => WithLibrary(root, l => { Console.Write(l.DescribeWeapon(name)); return 0; }),
            _ => null,
        };
    }

    public static void PrintUsage()
    {
        Console.WriteLine("  vehicles <gameRoot>                 vehicle models with configurations, variations and handling");
        Console.WriteLine("  vehicle <gameRoot> <model>          everything known about one vehicle");
        Console.WriteLine("  vehicle <gameRoot> <model> --parts [config]   the parts a configuration fits, on their bones");
        Console.WriteLine("  vehicle <gameRoot> <model> --glb <out.glb> [--config N] [--colour RRGGBB] [--with p,..] [--without p,..]");
        Console.WriteLine("          [--rim name] [--tyre name] [--no-wheels] [--plate id] [--text PLATE] [--livery brand[:slot=option,..]]");
        Console.WriteLine("                                      the complete vehicle as one rigged GLB");
        Console.WriteLine("  handling <gameRoot> [model]         vehicle handling records");
        Console.WriteLine("  liveries <gameRoot>                 vehicle liveries and their stickers");
        Console.WriteLine("  plates <gameRoot>                   number plate definitions and window tints");
        Console.WriteLine("  paints <gameRoot>                   paint coats and surfaces of the vehicle library");
        Console.WriteLine("  weapons <gameRoot>                  weapon families, slots and presets");
        Console.WriteLine("  weapon <gameRoot> <model>           one weapon family, its presets and finish blocks (abrasion)");
        Console.WriteLine("  weapon <gameRoot> <model> --glb <out.glb> [--preset hex]   the assembled weapon as one GLB");
        Console.WriteLine("  plates <gameRoot> --png <dir> [--text PLATE]   every plate composited with text: albedo and embossed normal PNGs");
        Console.WriteLine("  liveries <gameRoot> --textures <dir>  every sticker picture as PNG (mask stickers in their colours)");
        Console.WriteLine("  vehicle-lights <gameRoot> <model> [--seconds S]   light patterns of a vehicle, sampled from their waveform atlas");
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

    private static string? Option(string[] rest, string name)
    {
        int i = Array.IndexOf(rest, name);
        return i >= 0 && i + 1 < rest.Length ? rest[i + 1] : null;
    }

    private static uint[]? Hashes(VehicleLibrary l, string? list) => list?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l.PartHash).ToArray();

    private static int Glb(VehicleLibrary l, string name, string output, string[] rest)
    {
        uint? colour = Option(rest, "--colour") is { Length: 6 } c && uint.TryParse(c, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? (rgb >> 16 & 0xff) | (rgb & 0xff00) | (rgb & 0xff) << 16 : null;
        var options = new VehicleBuildOptions
        {
            Configuration = int.TryParse(Option(rest, "--config"), CultureInfo.InvariantCulture, out var n) ? n : 0,
            BodyColour = colour,
            With = Hashes(l, Option(rest, "--with")),
            Without = Hashes(l, Option(rest, "--without")),
            Wheels = !rest.Contains("--no-wheels"),
            Rim = Option(rest, "--rim"),
            Tyre = Option(rest, "--tyre"),
        };
        var catalog = RageForge.Gta6.Model.TextureCatalog.Build(l.GameRoot);
        var vehicle = RageForge.Gta6.Export.Gta6VehicleExporter.Build(l, l.Models, catalog, name, options, out _);
        var extras = new Dictionary<string, object?>();
        VehicleExtras.Apply(l, vehicle, catalog, Option(rest, "--plate"), Option(rest, "--text"), Option(rest, "--livery"), extras);
        var result = RageForge.Gta6.Export.Gta6VehicleExporter.Write(vehicle, output, extras);
        foreach (var line in result.Report) Console.WriteLine("  " + line);
        Console.WriteLine($"{Path.GetFullPath(result.Glb)}: {result.Meshes} meshes, {result.Materials} materials, {result.Joints} joints, {vehicle.Pieces.Count} pieces");
        return 0;
    }

    private static int WeaponGlb(VehicleLibrary l, string name, string output, string? preset)
    {
        if (l.Weapons.FamilyOf(name) is not { } family) { Console.Error.WriteLine($"{name}: no weapon family"); return 1; }
        var parts = RageForge.Gta6.Weapons.WeaponAssembler.PartModels(l.Index);
        var entry = parts.GetValueOrDefault(family.Model) ?? l.Models.Find(name);
        if (entry is null) { Console.Error.WriteLine($"{name}: no model"); return 1; }
        uint wanted = preset is null ? 0 : VehicleExtras.ParseHex(preset);
        var build = family.Builds.FirstOrDefault(b => b.Preset == wanted) ?? (preset is null ? family.Builds.FirstOrDefault() : null);
        var catalog = RageForge.Gta6.Model.TextureCatalog.Build(l.GameRoot);
        var body = entry.Load(Path.Combine(l.GameRoot, entry.Archive));
        var materials = l.WeaponMaterials;
        uint?[]? Finish(uint f) => materials.Block(f) is { } b ? [.. b.Colours] : null;
        var meshes = RageForge.Gta6.Weapons.WeaponAssembler.Assemble(body, entry.Name, build, family, parts, l.GameRoot, catalog, Finish);
        if (meshes.Count == 0) meshes = RageForge.Gta6.Model.Drawable.ExtractMeshes(body, catalog);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllBytes(output, RageForge.Gta6.Export.Gta6Glb.Model(meshes));
        Console.WriteLine($"{Path.GetFullPath(output)}: {meshes.Count} meshes, preset {(build is null ? "-" : MetaJson.Hex(build.Preset))}");
        return 0;
    }

    private static int PlatePngs(VehicleLibrary l, string output, string? text)
    {
        var catalog = RageForge.Gta6.Model.TextureCatalog.Build(l.GameRoot);
        Directory.CreateDirectory(output);
        int n = 0;
        foreach (var p in l.Plates.Plates)
        {
            if (VehiclePlates.Compose(p, catalog, text, p.Name) is not { } c) continue;
            File.WriteAllBytes(Path.Combine(output, $"plate_{MetaJson.Hex(p.Name)}.png"), RageForge.Gta5.Writers.PngWriter.Write(c.Albedo.Rgba, c.Albedo.Width, c.Albedo.Height));
            File.WriteAllBytes(Path.Combine(output, $"plate_{MetaJson.Hex(p.Name)}_n.png"), RageForge.Gta5.Writers.PngWriter.Write(c.Normal.Rgba, c.Normal.Width, c.Normal.Height));
            Console.WriteLine($"plate {MetaJson.Hex(p.Name)}  \"{c.Text}\"  {(p.Font is { } f ? $"{f.Columns}x{f.Rows} cells, {f.Ranges.Count} ranges{(f.OutlineOn ? ", outline" : "")}" : "no font")}");
            n++;
        }
        Console.WriteLine($"{n} of {l.Plates.Plates.Count} plates written to {Path.GetFullPath(output)}");
        return 0;
    }

    private static int StickerPngs(VehicleLibrary l, string output)
    {
        var catalog = RageForge.Gta6.Model.TextureCatalog.Build(l.GameRoot);
        Directory.CreateDirectory(output);
        int n = 0;
        foreach (var s in l.Liveries.Stickers.Values.Where(s => s.Texture != 0))
        {
            if (VehicleLiveries.Picture(s, catalog) is not { } t) continue;
            File.WriteAllBytes(Path.Combine(output, $"sticker_{MetaJson.Hex(s.Name)}.png"), RageForge.Gta5.Writers.PngWriter.Write(t.Rgba, t.Width, t.Height));
            n++;
        }
        Console.WriteLine($"{n} of {l.Liveries.Stickers.Count} sticker pictures written to {Path.GetFullPath(output)}");
        return 0;
    }

    private static int Lights(VehicleLibrary l, string name, string? seconds)
    {
        if (l.Data is not { } data) return 1;
        uint model = VehicleAssembler.ModelOf(name);
        double at = double.TryParse(seconds, CultureInfo.InvariantCulture, out var s) ? s : 0.5;
        var catalog = RageForge.Gta6.Model.TextureCatalog.Build(l.GameRoot);
        var linked = l.Lights.For(data, model);
        var pack = l.Lights.PackOf(data, model);
        Console.WriteLine($"{l.NameOf(model)}: {linked.Count} linked patterns, {pack.Count} in its light pack");
        foreach (var p in pack.Concat(linked).DistinctBy(p => p.Name))
        {
            var atlas = LightAtlas.Load(catalog, p.Clock);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"pattern {MetaJson.Hex(p.Name)} speed {p.Speed:0.##} atlas {p.Clock:x16} {(atlas is null ? "missing" : $"{atlas.Width}x{atlas.Height}, {atlas.Tracks} tracks")}{(linked.Contains(p) ? " linked" : "")}"));
            foreach (var lamp in p.Lamps)
            {
                var c = atlas?.Sample(p, lamp, at);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {FieldNames.Of(lamp.Bone),-20} steps {string.Join(" ", lamp.Steps.Select(x => $"{x.Offset:0.###}/{x.Flash}"))}{(c is { } v ? string.Create(CultureInfo.InvariantCulture, $"  at {at:0.##}s rgb {v.X:0.##} {v.Y:0.##} {v.Z:0.##}") : "")}"));
            }
        }
        if (linked.FirstOrDefault() is { } first && LightAtlas.Load(catalog, first.Clock) is { } firstAtlas)
        {
            Console.WriteLine($"attached pattern {MetaJson.Hex(first.Name)} with {first.Lamps.Count} lamps");
            var vehicle = RageForge.Gta6.Export.Gta6VehicleExporter.Build(l, l.Models, catalog, name, new VehicleBuildOptions(), out _);
            var lampBones = first.Lamps.Select(x => x.Bone).ToHashSet();
            foreach (var bone in lampBones)
            {
                var b = vehicle.Skeleton?.Bones.FirstOrDefault(x => x.NameHash == bone);
                Console.WriteLine($"lamp bone {MetaJson.Hex(bone)} {FieldNames.Of(bone)}: skeleton {(b is null ? "missing" : $"index {b.Index} {b.Name}")}");
            }
            int skinned = 0, palettes = 0, hits = 0;
            var used = new HashSet<uint>();
            foreach (var m in vehicle.All)
            {
                if (m.Joints is not { } joints) continue;
                skinned++;
                if (m.BonePalette is { } palette)
                {
                    palettes++;
                    foreach (int j in joints.Distinct()) if (j < palette.Length) used.Add(palette[j]);
                    if (palette.Any(lampBones.Contains)) hits++;
                }
                else if (vehicle.Skeleton is { } sk)
                    foreach (int j in joints.Distinct()) if (j < sk.Bones.Count) used.Add(sk.Bones[j].NameHash);
            }
            Console.WriteLine($"{skinned} skinned meshes, {palettes} with a bone palette, {hits} palettes naming a lamp bone, {used.Count(lampBones.Contains)} lamp bones referenced by joints");
            var near = vehicle.Skeleton?.Bones.Where(b => b.Name.Contains("siren", StringComparison.OrdinalIgnoreCase) || b.Name.Contains("light", StringComparison.OrdinalIgnoreCase)).Select(b => $"{b.Name}={MetaJson.Hex(b.NameHash)}{(used.Contains(b.NameHash) ? "*" : "")}") ?? [];
            Console.WriteLine("light-like skeleton bones (* = used by joints): " + string.Join(" ", near));
            int meshIndex = 0;
            foreach (var m in vehicle.All)
            {
                meshIndex++;
                if (m.Joints is not { } joints || m.Weights is not { } weights || joints.Length != 4 * m.Positions.Count || weights.Length != 4 * m.Positions.Count) continue;
                var hit = new Dictionary<uint, int>();
                for (int v = 0; v < m.Positions.Count; v++)
                {
                    int best = 0;
                    for (int k = 1; k < 4; k++) if (weights[4 * v + k] > weights[4 * v + best]) best = k;
                    int j = joints[4 * v + best];
                    uint? tag = m.BonePalette is { } palette ? j < palette.Length ? palette[j] : null : vehicle.Skeleton is { } sk && j < sk.Bones.Count ? sk.Bones[j].NameHash : null;
                    if (tag is { } t && vehicle.Skeleton?.Bones.FirstOrDefault(b => b.NameHash == t) is { } bone && (lampBones.Contains(t) || bone.Name.Contains("light", StringComparison.OrdinalIgnoreCase)))
                        hit[t] = hit.GetValueOrDefault(t) + 1;
                }
                if (hit.Count == 0) continue;
                Console.WriteLine($"mesh {meshIndex}: {m.Positions.Count} vertices, painted {m.Paint is { Painted: true }}, translucent {m.IsTranslucent}, palette {(m.BonePalette is null ? "none" : m.BonePalette.Length.ToString(CultureInfo.InvariantCulture))}, best-joint bones {string.Join(" ", hit.Select(h => $"{vehicle.Skeleton!.Bones.First(b => b.NameHash == h.Key).Name}x{h.Value}{(lampBones.Contains(h.Key) ? "(lamp)" : "")}"))}");
            }
            Console.WriteLine($"Attach binds {VehicleLights.Attach(vehicle.All, first, firstAtlas, vehicle.Skeleton)} meshes");
        }
        return 0;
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
