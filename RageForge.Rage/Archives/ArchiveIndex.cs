/* RAGEFORGE - Archive Index */

using RageForge.Core.Hashing;
using RageForge.Rage.Names;

namespace RageForge.Rage.Archives;

public sealed record ArchiveFile(IArchive Archive, IArchiveEntry Entry)
{
    public string FullPath => Archive.Path + "\\" + Entry.Path;
}

public sealed class ArchiveIndex
{
    private readonly List<IArchive> _archives = [];
    private readonly List<ArchiveFile> _files = [];
    private readonly Dictionary<uint, List<ArchiveFile>> _byHash = [];
    private readonly Dictionary<string, ArchiveFile> _byPath = new(StringComparer.OrdinalIgnoreCase);

    public ArchiveIndex(INameDictionary? names = null)
    {
        Names = names;
    }

    public INameDictionary? Names { get; }
    public IReadOnlyList<IArchive> Archives => _archives;
    public IReadOnlyList<ArchiveFile> Files => _files;

    public static uint HashOf(string name) => Joaat.Hash(Path.GetFileNameWithoutExtension(name));

    public void Add(IArchive archive)
    {
        _archives.Add(archive);
        foreach (var entry in archive.Entries)
        {
            var file = new ArchiveFile(archive, entry);
            _files.Add(file);
            if (!_byHash.TryGetValue(entry.NameHash, out var list))
                _byHash[entry.NameHash] = list = [];
            list.Add(file);
            _byPath.TryAdd(file.FullPath, file);
        }
    }

    public string NameOf(IArchiveEntry entry) =>
        entry.Name ?? (Names?.Lookup(entry.NameHash) is { } name ? name + entry.Extension : $"0x{entry.NameHash:x8}{entry.Extension}");

    public ArchiveFile? FindPath(string fullPath) => _byPath.GetValueOrDefault(fullPath);

    public IReadOnlyList<ArchiveFile> FindAll(uint nameHash, string? extension = null)
    {
        if (!_byHash.TryGetValue(nameHash, out var list))
            return [];
        return extension is null ? list : list.Where(f => string.Equals(f.Entry.Extension, extension, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public ArchiveFile? Find(string name)
    {
        string extension = Path.GetExtension(name);
        var found = FindAll(HashOf(name), extension.Length == 0 ? null : extension);
        return found.Count > 0 ? found[0] : null;
    }

    public IEnumerable<ArchiveFile> WithExtension(string extension) =>
        _files.Where(f => string.Equals(f.Entry.Extension, extension, StringComparison.OrdinalIgnoreCase));
}
