/* RAGEFORGE - GTA V Ped Components */

using RageForge.Core.Hashing;

namespace RageForge.Gta5.Resources;

public static class Gta5PedComponents
{
    public static readonly string[] Slots = ["head", "berd", "hair", "uppr", "lowr", "hand", "feet", "teef", "accs", "task", "decl", "jbib"];

    private static readonly string[] Suffixes = ["u", "r", "m"];
    private const int MaxVariant = 64;
    private static readonly Lazy<Dictionary<uint, string>> Names = new(Build);

    public static string? NameOf(uint hash) => Names.Value.GetValueOrDefault(hash);

    public static (string Slot, int Variant)? Parse(string name)
    {
        var parts = name.Split('_');
        if (parts.Length < 2 || !Slots.Contains(parts[0]) || !int.TryParse(parts[1], out int variant))
            return null;
        return (parts[0], variant);
    }

    private static Dictionary<uint, string> Build()
    {
        var names = new Dictionary<uint, string>();
        foreach (var slot in Slots)
            for (int i = 0; i < MaxVariant; i++)
                foreach (var suffix in Suffixes)
                {
                    var name = $"{slot}_{i:D3}_{suffix}";
                    names.TryAdd(Joaat.Hash(name), name);
                }
        return names;
    }
}
