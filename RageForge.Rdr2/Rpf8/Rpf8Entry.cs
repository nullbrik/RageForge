/* RAGEFORGE - RPF8 Entry */

using System.Buffers.Binary;

namespace RageForge.Rdr2.Rpf8;

public enum Rpf8EntryKind
{
    Directory,
    Binary,
    Resource,
}

public sealed class Rpf8Entry
{
    public const int Size = 24;
    public const byte PlainKey = 0xFF;
    public const byte RawExtension = 0xFF;

    private readonly List<Rpf8Entry> _children = [];
    private string _name;
    private string? _extension;

    internal Rpf8Entry(Rpf8EntryKind kind, int index, string name)
    {
        Kind = kind;
        Index = index;
        _name = name;
    }

    public Rpf8EntryKind Kind { get; }
    public int Index { get; }
    public string Name
    {
        get => _name;
        internal set
        {
            _name = value;
            _extension = null;
        }
    }
    public string Path { get; internal set; } = "";
    public Rpf8Entry? Parent { get; internal set; }
    public IReadOnlyList<Rpf8Entry> Children => _children;

    public uint Hash { get; internal init; }
    public byte Config { get; internal init; }
    public byte KeyId { get; internal init; }
    public byte ExtensionId { get; internal init; }
    public byte Flags { get; internal init; }
    public long PackedSize { get; internal init; }
    public long Offset { get; internal init; }
    public byte Compressor { get; internal init; }
    public uint VirtualFlags { get; internal init; }
    public uint PhysicalFlags { get; internal init; }
    public bool NameResolved { get; internal set; }

    public bool IsDirectory => Kind == Rpf8EntryKind.Directory;
    public bool IsResource => Kind == Rpf8EntryKind.Resource;
    public bool IsSignatureProtected => (Flags & 2) != 0;
    public bool IsEncrypted => !IsDirectory && KeyId != PlainKey;
    public bool IsCompressed => Compressor != 0;
    public bool IsArchive => Kind == Rpf8EntryKind.Binary && Extension == ".rpf";

    public uint VirtualSize => VirtualFlags & ~0xFu;
    public uint PhysicalSize => PhysicalFlags & ~0xFu;
    public int ResourceVersion => (int)((VirtualFlags & 0xF) << 4 | PhysicalFlags & 0xF);

    public long DecompressedSize => IsResource ? (long)VirtualSize + PhysicalSize : (long)VirtualFlags + PhysicalFlags;

    public long StoredSize => IsResource
        ? (PackedSize != 0 ? PackedSize : (long)VirtualSize + PhysicalSize + Rsc8Header.Size)
        : Compressor == 0 ? (long)VirtualFlags + PhysicalFlags : PackedSize != 0 ? PackedSize : (long)VirtualSize + PhysicalSize;

    public long Length => IsDirectory ? 0 : DecompressedSize;

    public string Extension => _extension ??= System.IO.Path.GetExtension(_name).ToLowerInvariant();

    public string TypeExtension => Rpf8Extensions.Of(this);

    internal void AddChild(Rpf8Entry child) => _children.Add(child);

    internal void SortChildren() => _children.Sort((a, b) => a.IsDirectory != b.IsDirectory
        ? (a.IsDirectory ? -1 : 1)
        : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

    public static Rpf8Entry Parse(ReadOnlySpan<byte> e, int index)
    {
        byte flags = e[7];
        ulong packed = BinaryPrimitives.ReadUInt64LittleEndian(e[8..]);
        return new Rpf8Entry((flags & 1) != 0 ? Rpf8EntryKind.Resource : Rpf8EntryKind.Binary, index, "")
        {
            Hash = BinaryPrimitives.ReadUInt32LittleEndian(e),
            Config = e[4],
            KeyId = e[5],
            ExtensionId = e[6],
            Flags = flags,
            PackedSize = (long)(packed & 0x0FFFFFFFUL) << 4,
            Offset = (long)((packed >> 28) & 0x7FFFFFFFUL) << 4,
            Compressor = (byte)(packed >> 59),
            VirtualFlags = BinaryPrimitives.ReadUInt32LittleEndian(e[16..]),
            PhysicalFlags = BinaryPrimitives.ReadUInt32LittleEndian(e[20..]),
        };
    }

    internal static Rpf8Entry Directory(string name) => new(Rpf8EntryKind.Directory, -1, name);

    internal static Rpf8Entry ForLooseFile(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        long length = new FileInfo(path).Length;
        Span<byte> header = stackalloc byte[Rsc8Header.Size];
        using (var stream = File.OpenRead(path))
            header = header[..stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false)];
        if (Rsc8Header.TryRead(header, out var h))
            return new Rpf8Entry(Rpf8EntryKind.Resource, 0, name)
            {
                Path = name,
                VirtualFlags = h.VirtualFlags,
                PhysicalFlags = h.PhysicalFlags,
                PackedSize = length,
                KeyId = PlainKey,
                NameResolved = true,
            };
        return new Rpf8Entry(Rpf8EntryKind.Binary, 0, name)
        {
            Path = name,
            VirtualFlags = (uint)Math.Min(length, uint.MaxValue),
            KeyId = PlainKey,
            ExtensionId = RawExtension,
            NameResolved = true,
        };
    }

    public override string ToString() => Path;
}

public readonly record struct Rsc8Header(int Version, uint VirtualFlags, uint PhysicalFlags)
{
    public const uint Magic = 0x38435352;
    public const int Size = 16;

    public static bool TryRead(ReadOnlySpan<byte> data, out Rsc8Header header)
    {
        header = default;
        if (data.Length < Size || BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic)
            return false;
        header = new Rsc8Header(data[4], BinaryPrimitives.ReadUInt32LittleEndian(data[8..]), BinaryPrimitives.ReadUInt32LittleEndian(data[12..]));
        return true;
    }

    public static void Write(Span<byte> target, int version, uint virtualFlags, uint physicalFlags)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(target, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(target[4..], (uint)(version & 0xFF));
        BinaryPrimitives.WriteUInt32LittleEndian(target[8..], virtualFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(target[12..], physicalFlags);
    }
}
