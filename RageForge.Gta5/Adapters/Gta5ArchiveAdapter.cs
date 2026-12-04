/* RAGEFORGE - GTA V Archive Adapter */

using RageForge.Gta5.Resources;
using RageForge.Gta5.Rpf7;
using RageForge.Rage.Archives;
using RageForge.Rage.Resources;

namespace RageForge.Gta5.Adapters;

public sealed class Gta5ArchiveEntry : IArchiveEntry
{
    internal Gta5ArchiveEntry(Rpf7Entry entry)
    {
        Entry = entry;
        NameHash = ArchiveIndex.HashOf(entry.Name);
    }

    public Rpf7Entry Entry { get; }
    public string Path => Entry.Path;
    public string? Name => Entry.Name;
    public uint NameHash { get; }
    public string Extension => Entry.Extension;
    public long Size => Entry.Size;
    public bool IsResource => Entry.IsResource;
    public bool IsArchive => Entry.IsArchive;
}

public sealed class Gta5Resource(Rsc7Resource inner) : IResource
{
    public Rsc7Resource Inner { get; } = inner;
    public int? Version => Inner.Version;
    public ReadOnlyMemory<byte> System => Inner.System;
    public ReadOnlyMemory<byte> Graphics => Inner.Graphics;
}

public sealed class Gta5Archive : IArchive
{
    private readonly bool _owns;

    public Gta5Archive(Rpf7Archive archive, bool owns = true)
    {
        Inner = archive;
        _owns = owns;
        Entries = archive.Entries.Where(e => !e.IsDirectory).Select(e => (IArchiveEntry)new Gta5ArchiveEntry(e)).ToList();
    }

    public Rpf7Archive Inner { get; }
    public string Path => Inner.Path;
    public IReadOnlyList<IArchiveEntry> Entries { get; }

    public byte[] ReadFile(IArchiveEntry entry) => Inner.ReadFile(Own(entry));

    public IResource ReadResource(IArchiveEntry entry) => new Gta5Resource(Rsc7Resource.FromEntry(Inner, Own(entry)));

    public IArchive OpenNested(IArchiveEntry entry) => new Gta5Archive(Inner.OpenNested(Own(entry)));

    public void Dispose()
    {
        if (_owns)
            Inner.Dispose();
    }

    private Rpf7Entry Own(IArchiveEntry entry) =>
        entry is Gta5ArchiveEntry e && e.Entry.Index < Inner.Entries.Count && ReferenceEquals(Inner.Entries[e.Entry.Index], e.Entry)
            ? e.Entry
            : throw new ArgumentException($"{entry.Path} does not belong to {Path}.", nameof(entry));
}
