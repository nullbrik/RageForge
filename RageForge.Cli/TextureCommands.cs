/* RAGEFORGE - Texture Users And Gaps Commands */

using System.Globalization;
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
        ["texture-gaps", var root, ..] => Gaps(root, args.Length >= 4 && args[2] == "--out" ? args[3] : null),
        ["ttpf", ..] => TtpfCommands.Run(args),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Textures:");
        Console.WriteLine("  rageforge texture-users build <gameRoot>          Index which models and materials use each texture");
        Console.WriteLine("  rageforge texture-users <gameRoot> <hash|name>    Materials and models that use a texture");
        Console.WriteLine("  rageforge texture-gaps <gameRoot> [--out f.tsv]   BCPack textures with flat or low mips, with their users");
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

    private static int Gaps(string root, string? output)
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
        return 0;
    }
}
