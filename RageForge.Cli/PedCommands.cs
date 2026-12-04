/* RAGEFORGE - Ped Data Commands */

using System.Globalization;
using System.Text;
using System.Text.Json;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

static class PedCommands
{
    public static int? Run(string[] args) => args switch
    {
        ["head-deltas", var root, var output, ..] => HeadDeltaRows(root, output, args.Contains("--build")),
        ["face-extras", var root, ..] => FaceExtras(root, args.Length >= 3 ? args[2] : ""),
        ["part-skins", var root, var filter, ..] => PartSkinRows(root, filter),
        ["ped-parts", var root, var model, ..] => PedParts(root, model),
        ["ped-users", var root, var filter, ..] => PedUsers(root, filter),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Ped data:");
        Console.WriteLine("  rageforge head-deltas <gameRoot> <outDir> [--build]  Match head identity deltas to their heads (index.jsonl); --build writes OBJ heads rebuilt from base + delta");
        Console.WriteLine("  rageforge face-extras <gameRoot> [headFilter]        Keyed face textures of each head preset, with template inheritance");
        Console.WriteLine("  rageforge part-skins <gameRoot> <animalFilter>       Animal part presets and the skin chosen for each part");
        Console.WriteLine("  rageforge ped-parts <gameRoot> <model>               Every part of a character's wardrobe with its variants and outfits");
        Console.WriteLine("  rageforge ped-users <gameRoot> <drawableFilter>      Characters and outfits that wear matching drawables");
    }

    private static IReadOnlyList<IndexEntry>? Open(string root)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count > 0) return index;
        Console.Error.WriteLine($"No index for '{root}'. Run 'rageforge index {root}' first.");
        return null;
    }

    private static int HeadDeltaRows(string root, string output, bool build)
    {
        if (Open(root) is not { } index) return 1;
        var deltas = HeadDeltas.Match(root, index, s => Console.Error.Write($"\r{s,-80}"));
        Console.Error.WriteLine();
        Directory.CreateDirectory(output);
        var lines = new List<string>();
        int rebuilt = 0;
        foreach (var r in deltas.Rows)
        {
            string? file = null;
            if (build && r.Lod == 0 && r.Head is null && deltas.Rebuild(root, r) is var (_, mesh))
            {
                string stem = $"{r.HeadByOrder ?? "head_" + r.Class}_delta_{r.Entry.Offset:x}";
                file = Path.Combine(output, stem + ".obj");
                File.WriteAllText(file, Obj(mesh, stem));
                rebuilt++;
            }
            lines.Add(JsonSerializer.Serialize(new
            {
                id = $"{r.Entry.Archive}@{r.Entry.Offset:x}",
                @class = r.Class,
                lod = r.Lod,
                vertices = r.Vertices,
                @base = r.Base,
                head = r.Head,
                error_um = r.ErrorMicrons is { } e ? new[] { e.Median, e.Max } : null,
                between = r.Between,
                head_by_order = r.HeadByOrder,
                file,
            }));
        }
        File.WriteAllLines(Path.Combine(output, "index.jsonl"), lines);
        int matched = deltas.Rows.Count(r => r.Head is not null), ordered = deltas.Rows.Count(r => r.Head is null && r.HeadByOrder is not null);
        Console.WriteLine($"{deltas.Rows.Count} deltas: {matched} matched to a head drawable, {ordered} named by archive order, {rebuilt} heads rebuilt");
        foreach (var g in deltas.Rows.GroupBy(r => (r.Class, r.Lod)).OrderBy(g => g.Key.Class, StringComparer.Ordinal).ThenBy(g => g.Key.Lod))
            Console.WriteLine($"  {g.Key.Class,-6} LOD{g.Key.Lod} {g.Count(),5} deltas, {g.Count(r => r.Head is not null),5} matched, {g.First().Vertices,6} vertices");
        return 0;
    }

    private static string Obj(HeadMesh mesh, string name)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"o {name}\n");
        foreach (var p in mesh.Positions) sb.Append(CultureInfo.InvariantCulture, $"v {p.X:R} {p.Z:R} {-p.Y:R}\n");
        foreach (var t in mesh.Uv) sb.Append(CultureInfo.InvariantCulture, $"vt {t.U:R} {1 - t.V:R}\n");
        for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
            sb.Append(CultureInfo.InvariantCulture, $"f {mesh.Indices[i] + 1}/{mesh.Indices[i] + 1} {mesh.Indices[i + 1] + 1}/{mesh.Indices[i + 1] + 1} {mesh.Indices[i + 2] + 1}/{mesh.Indices[i + 2] + 1}\n");
        return sb.ToString();
    }

    private static int FaceExtras(string root, string filter)
    {
        if (Open(root) is not { } index) return 1;
        var faces = FacePresets.Load(root, index);
        Console.WriteLine($"{faces.Count} heads with a face preset, {faces.WithExtras} face textures with keyed extras");
        var names = index.Where(e => e.Tag == "dr" && ModelWardrobes.IsHead(e.Name) && e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal);
        int shown = 0;
        foreach (var n in names)
        {
            if (faces.For(n) is not ({ } tex, var source)) continue;
            var extras = faces.Extras(tex.Albedo);
            Console.WriteLine($"{n}: albedo {tex.Albedo:x16} normal {tex.Normal:x16}{(source != n ? $" (from {source})" : "")}");
            foreach (var (key, texture) in extras)
                Console.WriteLine($"    {key:x8} {texture:x16}{(Array.IndexOf(FacePresets.ExtraKeys, key) is var k and >= 0 ? $" ({new[] { "wrinkle masks", "region mask", "extra map" }[k]})" : "")}");
            if (++shown >= 200) break;
        }
        return 0;
    }

    private static int PartSkinRows(string root, string filter)
    {
        if (Open(root) is not { } index) return 1;
        var skins = PartSkins.Load(root, index);
        var catalog = TextureCatalog.Build(root);
        Console.WriteLine($"{skins.Sets.Count} animal preset sets, {skins.Sets.Sum(s => s.Presets.Length)} presets, {skins.Palettes} animal tint palettes");
        var parts = index.Where(e => e.Tag == "dr" && PartSkins.IsAnimal(e.Name) && e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Name.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal).Take(400);
        foreach (var n in parts)
        {
            var choice = skins.Choose(n, 0, h => PartSkins.IsSrgb(catalog.Find(h)), skins.Tintable);
            Console.WriteLine(choice is null
                ? $"{n}: no preset"
                : $"{n}: {(choice.Tinted ? "tinted" : "painted")} albedo {choice.Albedo:x16} normal {choice.Normal:x16} preset {choice.Preset:x8} by {choice.SlotSource}, {choice.Usable}/{choice.Count} usable{(choice.Tinted ? $", palette {choice.Palette:x8} rows {choice.Tint[0]} {choice.Tint[1]} {choice.Tint[2]}" : "")}");
        }
        return 0;
    }

    private static WardrobeModel? Model(ModelWardrobes wardrobes, string name) =>
        wardrobes.Models.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? wardrobes.Models.FirstOrDefault(m => m.Label.Contains(name, StringComparison.OrdinalIgnoreCase));

    private static int PedParts(string root, string name)
    {
        if (Open(root) is not { } index) return 1;
        var wardrobes = ModelWardrobes.Load(root, index, GameIndexer.DefaultIndexDir);
        if (Model(wardrobes, name) is not { } model || PedSets.Of(wardrobes, model) is not { } set)
        {
            Console.Error.WriteLine($"No wardrobe for '{name}'.");
            return 1;
        }
        Console.WriteLine($"{model.Label}: {set.Outfits.Count} outfits ({set.Outfits.Count(o => o.Listed)} listed), {set.Parts.Count} parts");
        for (int i = 0; i < set.Outfits.Count; i++)
            Console.WriteLine($"  [{i}] {set.Outfits[i].Id:x8} {(set.Outfits[i].Listed ? "listed" : "other "),-6} {set.Outfits[i].Parts,3} parts  {set.Outfits[i].Label}");
        foreach (var p in set.Parts)
        {
            Console.WriteLine($"  {p.Kind,-9} {p.Slot,-11} {p.Drawable}");
            foreach (var v in p.Variants)
                Console.WriteLine($"      preset {v.Preset:x8} tone {v.Tone:x8} albedo {v.Albedo:x16} category {v.Category:x8} outfits {string.Join(",", v.Outfits)}");
        }
        return 0;
    }

    private static int PedUsers(string root, string filter)
    {
        if (Open(root) is not { } index) return 1;
        var wardrobes = ModelWardrobes.Load(root, index, GameIndexer.DefaultIndexDir);
        var users = PedSets.Users(wardrobes, n => n.Contains(filter, StringComparison.OrdinalIgnoreCase));
        foreach (var (drawable, list) in users.OrderBy(u => u.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"{drawable}: {list.Select(x => x.Model.Id).Distinct().Count()} characters");
            foreach (var g in list.GroupBy(x => x.Model.Label))
                Console.WriteLine($"    {g.Key}: {string.Join(", ", g.Select(x => x.Outfit.ToString("x8", CultureInfo.InvariantCulture)))}");
        }
        if (users.Count == 0) Console.WriteLine("no character wears a matching drawable");
        return 0;
    }
}
