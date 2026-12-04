/* RAGEFORGE - RDR2 Name Dictionary */

using RageForge.Core.Hashing;

namespace RageForge.Rdr2.Names;

public sealed class Rdr2Names
{
    private readonly Dictionary<uint, string> _names = [];

    public int Count => _names.Count;

    public static Rdr2Names Empty => new();

    public void Add(string text)
    {
        var name = text.Trim().Replace('\\', '/');
        if (name.Length == 0)
            return;
        _names.TryAdd(Joaat.Hash(name), name);
        int slash = name.LastIndexOf('/');
        int dot = name.LastIndexOf('.');
        if (dot > slash + 1)
            _names.TryAdd(Joaat.Hash(name[..dot]), name[..dot]);
    }

    public string? Find(uint hash) => _names.TryGetValue(hash, out var name) ? name : null;

    public string NameOr(uint hash) => Find(hash) ?? $"0x{hash:X8}";

    public static Rdr2Names Load(string path)
    {
        var names = new Rdr2Names();
        if (Directory.Exists(path))
        {
            foreach (var file in Directory.EnumerateFiles(path, "*.txt", SearchOption.TopDirectoryOnly).Order(StringComparer.OrdinalIgnoreCase))
                names.AddFile(file);
        }
        else if (File.Exists(path))
        {
            names.AddFile(path);
        }
        else
        {
            throw new FileNotFoundException($"Name list not found: {path}", path);
        }
        return names;
    }

    public void AddFile(string path)
    {
        foreach (var line in File.ReadLines(path))
            Add(line);
    }
}
