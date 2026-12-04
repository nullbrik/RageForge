/* RAGEFORGE - GTA VI Archive Adapter */

using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Rage.Archives;
using RageForge.Rage.Resources;
using SharedIndex = RageForge.Rage.Archives.ArchiveIndex;

namespace RageForge.Gta6.Adapters;

public sealed class Gta6ArchiveEntry : IArchiveEntry
{
    internal Gta6ArchiveEntry(IndexEntry entry)
    {
        Entry = entry;
        Path = entry.Display;
        Extension = entry.Tag is not null ? System.IO.Path.GetExtension(entry.Display) : "." + Classify.Describe(entry.Kind, 0).Ext;
        NameHash = SharedIndex.HashOf(entry.Name);
    }

    public IndexEntry Entry { get; }
    public string Path { get; }
    public string? Name => Entry.Name;
    public uint NameHash { get; }
    public string Extension { get; }
    public long Size => (long)Math.Min(Entry.Size, long.MaxValue);
    public bool IsResource => Entry.Kind is ResourceKind.Resource or ResourceKind.RageObj || Entry.Toc?.Entry.ResourceType is not null;
    public bool IsArchive => false;
}

public sealed class Gta6Resource(RageResource inner) : IResource
{
    public RageResource Inner { get; } = inner;
    public int? Version => null;
    public ReadOnlyMemory<byte> System => Inner.Sys;
    public ReadOnlyMemory<byte> Graphics => Inner.Gfx;
}

public sealed class Gta6Archive : IArchive
{
    private readonly HashSet<IndexEntry> _own;

    public Gta6Archive(string archivePath, IEnumerable<IndexEntry> entries)
    {
        Path = archivePath;
        var list = entries.Select(e => new Gta6ArchiveEntry(e)).ToList();
        _own = new HashSet<IndexEntry>(list.Select(e => e.Entry), ReferenceEqualityComparer.Instance);
        Entries = list;
    }

    public string Path { get; }
    public IReadOnlyList<IArchiveEntry> Entries { get; }

    public static List<Gta6Archive> Group(string gameRoot, IEnumerable<IndexEntry> index) =>
        index.GroupBy(e => e.Archive, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Gta6Archive(System.IO.Path.Combine(gameRoot, g.Key), g))
            .ToList();

    public byte[] ReadFile(IArchiveEntry entry) => Own(entry).ReadAll(Path);

    public IResource ReadResource(IArchiveEntry entry) => new Gta6Resource(Own(entry).Load(Path));

    public IArchive OpenNested(IArchiveEntry entry) =>
        throw new NotSupportedException("GTA VI nested archives are flattened into the index.");

    public void Dispose()
    {
    }

    private IndexEntry Own(IArchiveEntry entry) =>
        entry is Gta6ArchiveEntry e && _own.Contains(e.Entry)
            ? e.Entry
            : throw new ArgumentException($"{entry.Path} does not belong to {Path}.", nameof(entry));
}

public static class Gta6Adapters
{
    public static RageResource Rage(IResource resource) => resource switch
    {
        Gta6Resource g => g.Inner,
        _ => RageResource.FromPages(resource.System.ToArray(), resource.Graphics.ToArray()),
    };
}
