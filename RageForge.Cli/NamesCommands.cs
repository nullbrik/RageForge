/* RAGEFORGE - Name Dictionary Commands */

using System.Globalization;
using RageForge.Core.Hashing;
using RageForge.Gta6.Index;
using RageForge.Gta6.Names;

static class NamesCommands
{
    public static int? Run(string[] args) => args switch
    {
        ["names", "build", var root] => Build(root),
        ["names", "lookup", ..] when args.Length >= 3 => Lookup(args[2..]),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Names:");
        Console.WriteLine("  rageforge names build <gameRoot>                  Build the hash name dictionary from the install");
        Console.WriteLine("  rageforge names lookup <0xhash|name>..            Names known for a hash (or the hashes of a name)");
    }

    private static int Build(string root)
    {
        RageForge.Gta6.Rpf9.TocCipher.Use(root);
        var index = GameIndexer.LoadCached(root, GameIndexer.DefaultIndexDir);
        if (index.Count == 0) { Console.Error.WriteLine($"No index for '{root}'. Run 'rageforge index {root}' first."); return 1; }
        var d = NameDictionary.Build(root, index, s => Console.Error.WriteLine(s));
        d.Save(NameDictionary.DefaultPath);
        NameDictionary.Reload();
        Console.WriteLine($"{d.Count:N0} hashes ({d.ExactCount:N0} case-sensitive) -> {NameDictionary.DefaultPath}");
        return 0;
    }

    private static int Lookup(string[] items)
    {
        var d = NameDictionary.Current;
        foreach (var item in items)
        {
            if (item.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(item[2..], NumberStyles.HexNumber, null, out var h))
            {
                var all = d.All(h).ToList();
                Console.WriteLine($"{h:x8}: {(all.Count == 0 ? "unknown" : string.Join(", ", all.Select(c => $"{c.Name} [{c.Source}{(c.CaseSensitive ? ", case-sensitive" : "")}]")))}");
            }
            else
            {
                Console.WriteLine($"{item}: joaat {Joaat.Hash(item):x8}, case-sensitive {NameDictionary.ExactHash(item):x8}");
            }
        }
        return 0;
    }
}
