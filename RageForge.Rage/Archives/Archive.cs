/* RAGEFORGE - Archive */

using RageForge.Rage.Resources;

namespace RageForge.Rage.Archives;

public interface IArchiveEntry
{
    string Path { get; }
    string? Name { get; }
    uint NameHash { get; }
    string Extension { get; }
    long Size { get; }
    bool IsResource { get; }
    bool IsArchive { get; }
}

public interface IArchive : IDisposable
{
    string Path { get; }
    IReadOnlyList<IArchiveEntry> Entries { get; }
    byte[] ReadFile(IArchiveEntry entry);
    IResource ReadResource(IArchiveEntry entry);
    IArchive OpenNested(IArchiveEntry entry);
}
