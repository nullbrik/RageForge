/* RAGEFORGE - RPF7 Archive */

using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using Microsoft.Win32.SafeHandles;
using RageForge.Core.Compression;
using RageForge.Gta5.Crypto;

namespace RageForge.Gta5.Rpf7;

public sealed class Rpf7Archive : IDisposable
{
    public const uint Magic = 0x52504637;
    public const int HeaderSize = 16;
    public const int EntrySize = 16;
    private const uint DirectoryMarker = 0x7FFFFF00;
    private const int MaxNameLength = 256;

    private readonly SafeFileHandle _handle;
    private readonly bool _ownsHandle;
    private readonly Gta5Keys? _keys;
    private readonly List<Rpf7Entry> _entries;

    private Rpf7Archive(SafeFileHandle handle, bool ownsHandle, Gta5Keys? keys, string name, string path,
        long baseOffset, long length, Rpf7Archive? parent, Rpf7Entry? parentEntry)
    {
        _handle = handle;
        _ownsHandle = ownsHandle;
        _keys = keys;
        Name = name;
        Path = path;
        BaseOffset = baseOffset;
        Length = length;
        Parent = parent;
        ParentEntry = parentEntry;

        Span<byte> header = stackalloc byte[HeaderSize];
        ReadAt(0, header);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic)
            throw new InvalidDataException($"{path}: not an RPF7 archive.");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        uint namesLength = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        Encryption = (Rpf7Encryption)BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);

        long tocLength = (long)count * EntrySize + namesLength;
        if (count == 0 || HeaderSize + tocLength > length)
            throw new InvalidDataException($"{path}: table of contents runs past the end of the archive.");

        var entries = new byte[count * EntrySize];
        var names = new byte[namesLength];
        ReadAt(HeaderSize, entries);
        ReadAt(HeaderSize + entries.Length, names);
        DecryptToc(entries);
        DecryptToc(names);

        _entries = ParseEntries(entries, names);
        BuildTree();
    }

    public string Name { get; }
    public string Path { get; }
    public long BaseOffset { get; }
    public long Length { get; }
    public Rpf7Encryption Encryption { get; }
    public Rpf7Archive? Parent { get; }
    public Rpf7Entry? ParentEntry { get; }
    public IReadOnlyList<Rpf7Entry> Entries => _entries;
    public Rpf7Entry Root => _entries[0];

    public static Rpf7Archive Open(string filePath, Gta5Keys? keys, string? displayPath = null)
    {
        var handle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, FileOptions.RandomAccess);
        try
        {
            long length = RandomAccess.GetLength(handle);
            return new Rpf7Archive(handle, true, keys, System.IO.Path.GetFileName(filePath),
                displayPath ?? System.IO.Path.GetFileName(filePath), 0, length, null, null);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public static bool IsRpf7(string filePath)
    {
        using var handle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> magic = stackalloc byte[4];
        return RandomAccess.Read(handle, magic, 0) == 4 && BinaryPrimitives.ReadUInt32LittleEndian(magic) == Magic;
    }

    public Rpf7Archive OpenNested(Rpf7Entry entry)
    {
        if (!entry.IsArchive)
            throw new ArgumentException($"{entry.Path} is not a nested archive.", nameof(entry));
        if (entry.IsCompressed || entry.IsEncrypted)
            throw new NotSupportedException($"{entry.Path}: compressed or encrypted nested archives are not supported.");
        if (entry.DataOffset + entry.SizeInArchive > Length)
            throw new InvalidDataException($"{Path}\\{entry.Path}: nested archive runs past its parent.");
        return new Rpf7Archive(_handle, false, _keys, entry.Name, Path + "\\" + entry.Path,
            BaseOffset + entry.DataOffset, entry.SizeInArchive, this, entry);
    }

    public byte[] ReadStored(Rpf7Entry entry)
    {
        RequireFile(entry);
        var data = new byte[entry.SizeInArchive];
        ReadAt(entry.DataOffset, data);
        return data;
    }

    public byte[] ReadFile(Rpf7Entry entry)
    {
        RequireFile(entry);
        if (entry.Kind == Rpf7EntryKind.Binary)
        {
            var stored = ReadStored(entry);
            if (entry.IsEncrypted)
                DecryptPayload(stored, entry.Name, entry.UncompressedSize);
            return entry.StoredSize > 0 ? Inflate(entry, stored, (int)entry.UncompressedSize) : stored;
        }

        var payload = ReadResourcePayload(entry);
        var file = new byte[Rpf7ResourceFlags.HeaderSize + payload.Length];
        Rpf7ResourceFlags.WriteHeader(file, entry.SystemFlags, entry.GraphicsFlags);
        payload.CopyTo(file, Rpf7ResourceFlags.HeaderSize);
        return file;
    }

    public byte[] ReadResourceData(Rpf7Entry entry)
    {
        RequireFile(entry);
        if (entry.Kind != Rpf7EntryKind.Resource)
            throw new ArgumentException($"{entry.Path} is not a resource.", nameof(entry));
        long length = entry.SizeInArchive - Rpf7ResourceFlags.HeaderSize;
        if (length < 0)
            throw new InvalidDataException($"{entry.Path}: resource smaller than its header.");
        var payload = ArrayPool<byte>.Shared.Rent((int)length);
        try
        {
            var span = payload.AsSpan(0, (int)length);
            ReadAt(entry.DataOffset + Rpf7ResourceFlags.HeaderSize, span);
            if (entry.IsEncrypted)
                DecryptPayload(span, entry.Name, entry.StoredSize);
            return Inflate(entry, payload, (int)length, (int)entry.Size);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(payload);
        }
    }

    public void Dispose()
    {
        if (_ownsHandle)
            _handle.Dispose();
    }

    private byte[] ReadResourcePayload(Rpf7Entry entry)
    {
        long length = entry.SizeInArchive - Rpf7ResourceFlags.HeaderSize;
        if (length < 0)
            throw new InvalidDataException($"{entry.Path}: resource smaller than its header.");
        var payload = new byte[length];
        ReadAt(entry.DataOffset + Rpf7ResourceFlags.HeaderSize, payload);
        if (entry.IsEncrypted)
            DecryptPayload(payload, entry.Name, entry.StoredSize);
        return payload;
    }

    private byte[] Inflate(Rpf7Entry entry, byte[] compressed, int expected) => Inflate(entry, compressed, compressed.Length, expected);

    private byte[] Inflate(Rpf7Entry entry, byte[] compressed, int count, int expected)
    {
        try
        {
            return Deflate.Inflate(compressed, 0, count, expected);
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException($"{Path}\\{entry.Path}: stored data is not a valid deflate stream.", e);
        }
    }

    private void DecryptToc(Span<byte> data)
    {
        switch (Encryption)
        {
            case Rpf7Encryption.None:
            case Rpf7Encryption.Open:
                return;
            case Rpf7Encryption.Aes:
                Gta5Keys.AesEcbInPlace(data, RequireKeys().AesKey);
                return;
            default:
                var keys = RequireKeys();
                NgCipher.DecryptInPlace(data, keys.NgKeyFor(Name, (uint)Length), keys.NgTables);
                return;
        }
    }

    private void DecryptPayload(Span<byte> data, string name, uint length)
    {
        var keys = RequireKeys();
        if (Encryption == Rpf7Encryption.Aes)
            Gta5Keys.AesEcbInPlace(data, keys.AesKey);
        else
            NgCipher.DecryptInPlace(data, keys.NgKeyFor(name, length), keys.NgTables);
    }

    private Gta5Keys RequireKeys() =>
        _keys ?? throw new InvalidOperationException($"{Path} is encrypted ({Encryption}) and no GTA V keys are loaded.");

    private static void RequireFile(Rpf7Entry entry)
    {
        if (entry.IsDirectory)
            throw new ArgumentException($"{entry.Path} is a directory.", nameof(entry));
    }

    private List<Rpf7Entry> ParseEntries(ReadOnlySpan<byte> table, ReadOnlySpan<byte> names)
    {
        int count = table.Length / EntrySize;
        var list = new List<Rpf7Entry>(count);
        Span<byte> resHeader = stackalloc byte[Rpf7ResourceFlags.HeaderSize];
        for (int i = 0; i < count; i++)
        {
            var e = table.Slice(i * EntrySize, EntrySize);
            uint w1 = BinaryPrimitives.ReadUInt32LittleEndian(e[4..]);
            Rpf7Entry entry;
            if (w1 == DirectoryMarker)
            {
                entry = new Rpf7Entry(Rpf7EntryKind.Directory, i, NameAt(names, BinaryPrimitives.ReadUInt32LittleEndian(e)))
                {
                    FirstChild = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[8..]),
                    ChildCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[12..]),
                };
            }
            else if ((w1 & 0x80000000) == 0)
            {
                ulong packed = BinaryPrimitives.ReadUInt64LittleEndian(e);
                uint encType = BinaryPrimitives.ReadUInt32LittleEndian(e[12..]);
                if (encType > 1)
                    throw new InvalidDataException($"{Path}: entry {i} has an unknown encryption flag {encType}.");
                entry = new Rpf7Entry(Rpf7EntryKind.Binary, i, NameAt(names, (uint)(packed & 0xFFFF)))
                {
                    StoredSize = (uint)(packed >> 16) & 0xFFFFFF,
                    BlockOffset = (uint)(packed >> 40) & 0xFFFFFF,
                    UncompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(e[8..]),
                    IsEncrypted = encType == 1,
                };
            }
            else
            {
                string name = NameAt(names, BinaryPrimitives.ReadUInt16LittleEndian(e));
                entry = new Rpf7Entry(Rpf7EntryKind.Resource, i, name)
                {
                    StoredSize = (uint)(e[2] | e[3] << 8 | e[4] << 16),
                    BlockOffset = (uint)(e[5] | e[6] << 8 | e[7] << 16) & 0x7FFFFF,
                    SystemFlags = BinaryPrimitives.ReadUInt32LittleEndian(e[8..]),
                    GraphicsFlags = BinaryPrimitives.ReadUInt32LittleEndian(e[12..]),
                    IsEncrypted = name.EndsWith(".ysc", StringComparison.OrdinalIgnoreCase),
                };
                if (entry.StoredSize == 0xFFFFFF)
                {
                    ReadAt(entry.DataOffset, resHeader);
                    entry.StoredSize = Rpf7ResourceFlags.LargeSize(resHeader);
                }
            }
            list.Add(entry);
        }
        if (!list[0].IsDirectory)
            throw new InvalidDataException($"{Path}: root entry is not a directory (wrong key or corrupt TOC).");
        return list;
    }

    private void BuildTree()
    {
        var stack = new Stack<Rpf7Entry>();
        stack.Push(Root);
        var visited = new bool[_entries.Count];
        visited[0] = true;
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            int end = dir.FirstChild + dir.ChildCount;
            if (dir.FirstChild < 0 || end > _entries.Count)
                throw new InvalidDataException($"{Path}: directory '{dir.Name}' points outside the entry table.");
            for (int i = dir.FirstChild; i < end; i++)
            {
                if (visited[i])
                    throw new InvalidDataException($"{Path}: entry {i} is listed twice.");
                visited[i] = true;
                var child = _entries[i];
                child.Parent = dir;
                child.Path = dir.Path.Length == 0 ? child.Name : dir.Path + "\\" + child.Name;
                dir.AddChild(child);
                if (child.IsDirectory)
                    stack.Push(child);
            }
        }
    }

    private static string NameAt(ReadOnlySpan<byte> names, uint offset)
    {
        if (offset >= names.Length)
            return "";
        var tail = names[(int)offset..];
        int end = tail.IndexOf((byte)0);
        if (end < 0)
            end = tail.Length;
        return Encoding.UTF8.GetString(tail[..Math.Min(end, MaxNameLength)]);
    }

    private void ReadAt(long offset, Span<byte> buffer)
    {
        if (offset < 0 || offset + buffer.Length > Length)
            throw new InvalidDataException($"{Path}: read of {buffer.Length} bytes at 0x{offset:X} is outside the archive.");
        long position = BaseOffset + offset;
        int done = 0;
        while (done < buffer.Length)
        {
            int n = RandomAccess.Read(_handle, buffer[done..], position + done);
            if (n <= 0)
                throw new EndOfStreamException($"{Path}: unexpected end of file.");
            done += n;
        }
    }
}
