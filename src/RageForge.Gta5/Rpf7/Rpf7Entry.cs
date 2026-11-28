/* RAGEFORGE - RPF7 Entry */

namespace RageForge.Gta5.Rpf7;

public enum Rpf7EntryKind
{
    Directory,
    Binary,
    Resource,
}

public sealed class Rpf7Entry
{
    private readonly List<Rpf7Entry> _children = [];

    internal Rpf7Entry(Rpf7EntryKind kind, int index, string name)
    {
        Kind = kind;
        Index = index;
        Name = name;
    }

    public Rpf7EntryKind Kind { get; }
    public int Index { get; }
    public string Name { get; }
    public string Path { get; internal set; } = "";
    public Rpf7Entry? Parent { get; internal set; }
    public IReadOnlyList<Rpf7Entry> Children => _children;

    public uint BlockOffset { get; internal init; }
    public uint StoredSize { get; internal set; }
    public uint UncompressedSize { get; internal init; }
    public bool IsEncrypted { get; internal init; }
    public uint SystemFlags { get; internal init; }
    public uint GraphicsFlags { get; internal init; }
    public int FirstChild { get; internal init; }
    public int ChildCount { get; internal init; }

    public bool IsDirectory => Kind == Rpf7EntryKind.Directory;
    public bool IsResource => Kind == Rpf7EntryKind.Resource;
    public bool IsArchive => Kind == Rpf7EntryKind.Binary && Name.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase);
    public bool IsCompressed => Kind == Rpf7EntryKind.Resource || StoredSize > 0;

    public long DataOffset => BlockOffset * 512L;

    public long SizeInArchive => Kind switch
    {
        Rpf7EntryKind.Binary => StoredSize == 0 ? UncompressedSize : StoredSize,
        Rpf7EntryKind.Resource => StoredSize == 0 ? SystemSize + (long)GraphicsSize : StoredSize,
        _ => 0,
    };

    public long Size => Kind switch
    {
        Rpf7EntryKind.Binary => UncompressedSize,
        Rpf7EntryKind.Resource => SystemSize + (long)GraphicsSize,
        _ => 0,
    };

    public int SystemSize => Rpf7ResourceFlags.PageSize(SystemFlags);
    public int GraphicsSize => Rpf7ResourceFlags.PageSize(GraphicsFlags);
    public int ResourceVersion => Rpf7ResourceFlags.Version(SystemFlags, GraphicsFlags);

    public string Extension => System.IO.Path.GetExtension(Name).ToLowerInvariant();

    internal void AddChild(Rpf7Entry child) => _children.Add(child);

    public override string ToString() => Path;
}
