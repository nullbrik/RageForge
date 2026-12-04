/* RAGEFORGE - Name Table */

using RageForge.Core.Hashing;

namespace RageForge.Rage.Names;

public interface INameDictionary
{
    string? Lookup(uint hash);
}

public sealed class NameTable : INameDictionary
{
    private readonly Dictionary<uint, string> _names = [];

    public int Count => _names.Count;

    public uint Add(string name)
    {
        uint hash = Joaat.Hash(name);
        _names.TryAdd(hash, name);
        return hash;
    }

    public void AddRange(IEnumerable<string> names)
    {
        foreach (var name in names)
            Add(name);
    }

    public string? Lookup(uint hash) => _names.GetValueOrDefault(hash);
}

public static class NameDictionaries
{
    public static string Label(this INameDictionary? names, uint hash) => names?.Lookup(hash) ?? $"0x{hash:x8}";
}
