/* RAGEFORGE - Texture Users And Gaps Commands */

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using RageForge.Core.Hashing;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Names;
using RageForge.Gta6.Ttpf;

static class TextureCommands
{
    public static int? Run(string[] args) => args switch
    {
        ["texture-users", "build", var root] => BuildUsers(root),
        ["texture-users", var root, var texture] => Users(root, texture),
        ["texture-gaps", var root, ..] => Gaps(root, Option(args, "--out"), Option(args, "--json")),
        ["ttpf", ..] => TtpfCommands.Run(args),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Textures:");
        Console.WriteLine("  rageforge texture-users build <gameRoot>          Index which models and materials use each texture");
        Console.WriteLine("  rageforge texture-users <gameRoot> <hash|name>    Materials and models that use a texture");
        Console.WriteLine("  rageforge texture-gaps <gameRoot> [--out f.tsv] [--json f.json]");
        Console.WriteLine("                                                   BCPack textures with flat or low mips, with their users;");
        Console.WriteLine("                                                   --json adds material classes, slot roles and terrain layer surfaces");
        TtpfCommands.PrintUsage();
    }

    private static int BuildUsers(string root)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0) { Console.Error.WriteLine($"No index for '{root}'. Run 'rageforge index {root}' first."); return 1; }
        var users = TextureUsers.Build(root, index, (d, t) => Console.Error.Write($"\r{d:N0}/{t:N0} models"));
        Console.Error.WriteLine();
        users.Save(TextureUsers.DefaultPath);
        Console.WriteLine($"{users.Models.Count:N0} models, {users.Materials.Count:N0} distinct materials, {users.ByTexture().Count:N0} textures used -> {TextureUsers.DefaultPath}");
        return 0;
    }

    private static TextureUsers? LoadUsers()
    {
        var users = TextureUsers.Load(TextureUsers.DefaultPath);
        if (users is null) Console.Error.WriteLine("No texture users index. Run 'rageforge texture-users build <gameRoot>' first.");
        return users;
    }

    private static ulong ParseTexture(string text) =>
        text.Length == 16 && ulong.TryParse(text, NumberStyles.HexNumber, null, out var h) ? h : Murmur3.NameId(text);

    private static int Users(string root, string texture)
    {
        if (LoadUsers() is not { } users) return 1;
        ulong hash = ParseTexture(texture);
        var catalog = TextureCatalog.Build(root);
        var names = NameDictionary.Current;
        Console.WriteLine(catalog.Find(hash) is { } t ? $"{hash:x16}  {t.Width}x{t.Height} {t.FormatName}" : $"{hash:x16}  (not in the texture stores)");
        if (!users.ByTexture().TryGetValue(hash, out var uses)) { Console.WriteLine("No model uses it."); return 0; }
        var byMaterial = users.ByMaterial();
        foreach (var (material, param) in uses)
        {
            var m = users.Materials[material];
            Console.WriteLine($"material {material}  shader {names.Label(m.Shader, NameContext.Shader)}  slot {names.Label(param, NameContext.Param)}");
            foreach (var (p, other) in m.Slots)
                if (other != hash)
                    Console.WriteLine($"    {names.Label(p, NameContext.Param),-28} {other:x16}{(catalog.Find(other) is { } o ? $"  {o.Width}x{o.Height} {o.FormatName}" : "")}");
            var models = byMaterial.GetValueOrDefault(material) ?? [];
            Console.WriteLine($"    used by {models.Count:N0} model(s): {string.Join(", ", models.Take(8).Select(u => u.Name))}{(models.Count > 8 ? ", ..." : "")}");
        }
        return 0;
    }

    private static string? Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static int Gaps(string root, string? output, string? json)
    {
        var catalog = TextureCatalog.Build(root);
        var gaps = TextureUsers.Gaps(catalog.Stores).ToList();
        foreach (var g in gaps.GroupBy(g => g.Status).OrderBy(g => g.Key))
            Console.WriteLine($"{g.Key,-12} {g.Count(),9:N0}");
        Console.WriteLine();
        foreach (var g in gaps.Where(g => g.Status is GapStatus.Flat or GapStatus.LowMip).GroupBy(g => Path.GetFileName(g.Store.Path)).OrderByDescending(g => g.Count()).Take(20))
            Console.WriteLine($"  {g.Key,-44} {g.Count(s => s.Status == GapStatus.Flat),7:N0} flat {g.Count(s => s.Status == GapStatus.LowMip),7:N0} low mip");
        var users = TextureUsers.Load(TextureUsers.DefaultPath);
        var byTexture = users?.ByTexture();
        var byMaterial = users?.ByMaterial();
        if (users is not null)
        {
            var hit = gaps.Where(g => g.Status is GapStatus.Flat or GapStatus.LowMip && byTexture!.ContainsKey(g.Texture.Hash))
                .SelectMany(g => byTexture![g.Texture.Hash].Select(u => (Gap: g, u.Material)))
                .GroupBy(x => x.Material)
                .Select(x => (Material: x.Key, Gaps: x.ToList(), Models: byMaterial!.GetValueOrDefault(x.Key)?.Count ?? 0))
                .OrderByDescending(x => x.Models).ToList();
            Console.WriteLine();
            Console.WriteLine($"{hit.Count:N0} materials use a flat or low-mip texture; most used:");
            var names = NameDictionary.Current;
            foreach (var (material, list, models) in hit.Take(20))
                Console.WriteLine($"  material {material,6} {names.Label(users.Materials[material].Shader, NameContext.Shader),-28} {models,6:N0} models  {string.Join(" ", list.Select(x => $"{x.Gap.Texture.HashHex}:{x.Gap.Status}{(x.Gap.Status == GapStatus.LowMip ? x.Gap.Mip.ToString(CultureInfo.InvariantCulture) : "")}"))}");
        }
        if (output is not null)
        {
            using var w = new StreamWriter(output);
            w.WriteLine("texture\tstore\twidth\theight\tformat\tstatus\tmip\tmaterials\tmodels");
            foreach (var g in gaps.Where(g => g.Status != GapStatus.Ok))
            {
                var mats = byTexture?.GetValueOrDefault(g.Texture.Hash)?.Select(x => x.Material).Distinct().ToList() ?? [];
                int models = mats.Sum(m => byMaterial!.GetValueOrDefault(m)?.Count ?? 0);
                w.WriteLine($"{g.Texture.HashHex}\t{Path.GetFileName(g.Store.Path)}\t{g.Texture.Width}\t{g.Texture.Height}\t{g.Texture.FormatName}\t{g.Status}\t{g.Mip}\t{mats.Count}\t{models}");
            }
            Console.WriteLine($"-> {output}");
        }
        if (json is not null)
        {
            if (users is null) { Console.Error.WriteLine("--json needs the texture users index: run 'rageforge texture-users build <gameRoot>' first."); return 1; }
            WriteGapJson(json, gaps, users, byTexture!, byMaterial!);
            Console.WriteLine($"-> {json}");
        }
        return 0;
    }

    private static void WriteGapJson(string path, List<TextureGap> gaps, TextureUsers users, Dictionary<ulong, List<(int Material, uint Param)>> byTexture, Dictionary<int, List<TextureUser>> byMaterial)
    {
        var names = NameDictionary.Current;
        var gapOf = new Dictionary<ulong, TextureGap>();
        foreach (var g in gaps) gapOf.TryAdd(g.Texture.Hash, g);
        var affected = gaps.Where(g => g.Status is GapStatus.Flat or GapStatus.LowMip && byTexture.ContainsKey(g.Texture.Hash))
            .SelectMany(g => byTexture[g.Texture.Hash].Select(u => u.Material)).Distinct().Order().ToList();
        var materials = new JsonArray();
        var summary = new Dictionary<string, int>();
        foreach (int id in affected)
        {
            var m = users.Materials[id];
            string shader = names.Label(m.Shader, NameContext.Shader);
            string shaderClass = TextureGapCensus.ShaderClass(shader);
            var models = byMaterial.GetValueOrDefault(id) ?? [];
            var classes = models.Select(u => TextureGapCensus.Classify(u.Name, shaderClass, u.Archive)).ToList();
            var cls = classes.Count > 0 ? classes.GroupBy(c => c).MaxBy(g => g.Count())!.Key : TextureGapCensus.Classify("", shaderClass, "");
            var slots = new List<(string Role, JsonObject Node, TextureGap? Gap)>();
            foreach (var (param, tex) in m.Slots)
            {
                TextureGap? g = gapOf.TryGetValue(tex, out var found) ? found : null;
                string role = TextureGapCensus.SlotRole(param, g?.Texture.DxgiFormat ?? 0, shaderClass);
                var node = new JsonObject
                {
                    ["param"] = $"{param:x8}",
                    ["param_name"] = names.Label(param, NameContext.Param),
                    ["role"] = role,
                    ["texture"] = $"{tex:x16}",
                    ["status"] = g is { } st ? st.Status.ToString() : "NotInStores",
                };
                if (g is { } t)
                {
                    node["store"] = Path.GetFileName(t.Store.Path);
                    node["width"] = t.Texture.Width;
                    node["height"] = t.Texture.Height;
                    node["format"] = t.Texture.FormatName;
                    node["mip"] = t.Mip;
                }
                slots.Add((role, node, g));
            }
            var worst = TextureGapCensus.Worst(slots.Where(s => s.Gap is not null).Select(s => s.Gap!.Value.Status));
            string key = $"{cls.Class}/{worst}";
            summary[key] = summary.GetValueOrDefault(key) + 1;
            var entry = new JsonObject
            {
                ["material"] = id,
                ["shader"] = shader,
                ["shader_class"] = shaderClass,
                ["class"] = cls.Class,
                ["class_source"] = cls.Source,
                ["worst"] = worst.ToString(),
                ["models"] = models.Count,
                ["sample_models"] = new JsonArray([.. models.Take(8).Select(u => (JsonNode)u.Name)]),
                ["slots"] = new JsonArray([.. slots.Select(s => (JsonNode)s.Node)]),
            };
            if (cls.Class == "terrain" || shaderClass == "terrain_multilayer")
            {
                var layers = new JsonArray();
                JsonObject? layer = null;
                foreach (var (role, node, g) in slots)
                {
                    if (TextureGapCensus.IsColourRole(role) || layer is null)
                    {
                        layer = new JsonObject { ["slots"] = new JsonArray() };
                        layers.Add(layer);
                        if (TextureGapCensus.IsColourRole(role) && g is { } cg && TextureGapCensus.MeanColour(cg.Store, cg.Texture) is { } mean)
                        {
                            layer["mean_rgba"] = new JsonArray([.. mean.Select(v => (JsonNode)v)]);
                            layer["colour_surface"] = TextureGapCensus.ColourSurface(mean[0], mean[1], mean[2]);
                        }
                        if (models.Select(u => TextureGapCensus.NameSurface(u.Name)).FirstOrDefault(n => n is not null) is { } named)
                            layer["name_surface"] = named;
                    }
                    ((JsonArray)layer["slots"]!).Add((string)node["param"]!);
                }
                entry["layers"] = layers;
            }
            materials.Add(entry);
        }
        var root = new JsonObject
        {
            ["textures"] = gaps.Count,
            ["by_status"] = new JsonObject(gaps.GroupBy(g => g.Status).OrderBy(g => g.Key).Select(g => KeyValuePair.Create(g.Key.ToString(), (JsonNode?)g.Count()))),
            ["materials_affected"] = affected.Count,
            ["by_class"] = new JsonObject(summary.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => KeyValuePair.Create(k.Key, (JsonNode?)k.Value))),
            ["materials"] = materials,
        };
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
