/* RAGEFORGE - RPF8 Archive */

using System.Buffers.Binary;
using System.IO.Compression;
using Microsoft.Win32.SafeHandles;
using RageForge.Rdr2.Compression;
using RageForge.Rdr2.Crypto;
using RageForge.Rdr2.Names;

namespace RageForge.Rdr2.Rpf8;

public sealed record Rpf8Context(Rdr2Keys? Keys, Oodle? Oodle, Rdr2Names Names);

public sealed class Rpf8Archive : IDisposable
{
    public const uint Magic = 0x52504638;
    public const int HeaderSize = 272;
    public const int SignatureSize = 0x100;
    public const ushort PlainTag = 0xFF;

    private readonly SafeFileHandle _handle;
    private readonly bool _ownsHandle;
    private readonly Rpf8Context _context;
    private readonly List<Rpf8Entry> _entries;

    private Rpf8Archive(SafeFileHandle handle, bool ownsHandle, Rpf8Context context, string name, string path,
        long baseOffset, long length, Rpf8Archive? parent, Rpf8Entry? parentEntry)
    {
        _handle = handle;
        _ownsHandle = ownsHandle;
        _context = context;
        Name = name;
        Path = path;
        BaseOffset = baseOffset;
        Length = length;
        Parent = parent;
        ParentEntry = parentEntry;

        Span<byte> header = stackalloc byte[HeaderSize];
        ReadAt(0, header);
        var info = ReadHeader(header);
        EntryCount = info.EntryCount;
        NamesLength = info.NamesLength;
        DecryptionTag = info.DecryptionTag;
        Platform = info.Platform;

        long tocLength = (long)EntryCount * Rpf8Entry.Size;
        if (HeaderSize + tocLength > length)
            throw new InvalidDataException($"{path}: table of contents runs past the end of the archive.");
        var table = new byte[tocLength];
        ReadAt(HeaderSize, table);
        if (DecryptionTag != PlainTag)
            RequireKeys().Cipher(Platform, DecryptionTag).Decrypt(table);

        _entries = new List<Rpf8Entry>(EntryCount);
        for (int i = 0; i < EntryCount; i++)
        {
            var entry = Rpf8Entry.Parse(table.AsSpan(i * Rpf8Entry.Size, Rpf8Entry.Size), i);
            if (entry.Offset + entry.StoredSize > length || entry.Offset < HeaderSize + tocLength && entry.StoredSize > 0)
                throw new InvalidDataException($"{path}: entry {i} lies outside the archive (wrong key or corrupt table).");
            _entries.Add(entry);
        }
        Root = Rpf8Entry.Directory("");
        BuildTree(context.Names);
    }

    public string Name { get; }
    public string Path { get; }
    public long BaseOffset { get; }
    public long Length { get; }
    public int EntryCount { get; }
    public uint NamesLength { get; }
    public ushort DecryptionTag { get; }
    public ushort Platform { get; }
    public Rpf8Archive? Parent { get; }
    public Rpf8Entry? ParentEntry { get; }
    public IReadOnlyList<Rpf8Entry> Entries => _entries;
    public Rpf8Entry Root { get; }
    public bool IsEncrypted => DecryptionTag != PlainTag;
    public int Resolved => _entries.Count(e => e.NameResolved);

    public readonly record struct HeaderInfo(int EntryCount, uint NamesLength, ushort DecryptionTag, ushort Platform);

    public static HeaderInfo ReadHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic)
            throw new InvalidDataException("Not an RPF8 archive.");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        if (count > 0x1000000)
            throw new InvalidDataException($"RPF8 header claims {count} entries.");
        return new HeaderInfo((int)count, BinaryPrimitives.ReadUInt32LittleEndian(header[8..]),
            BinaryPrimitives.ReadUInt16LittleEndian(header[12..]), BinaryPrimitives.ReadUInt16LittleEndian(header[14..]));
    }

    public static Rpf8Archive Open(string filePath, Rpf8Context context, string? displayPath = null)
    {
        var handle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, FileOptions.RandomAccess);
        try
        {
            long length = RandomAccess.GetLength(handle);
            return new Rpf8Archive(handle, true, context, System.IO.Path.GetFileName(filePath),
                displayPath ?? System.IO.Path.GetFileName(filePath), 0, length, null, null);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public static bool IsRpf8(string filePath)
    {
        using var handle = File.OpenHandle(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> magic = stackalloc byte[4];
        return RandomAccess.Read(handle, magic, 0) == 4 && BinaryPrimitives.ReadUInt32LittleEndian(magic) == Magic;
    }

    public Rpf8Archive OpenNested(Rpf8Entry entry)
    {
        if (!entry.IsArchive)
            throw new ArgumentException($"{entry.Path} is not a nested archive.", nameof(entry));
        if (entry.IsCompressed || entry.IsEncrypted)
            throw new NotSupportedException($"{entry.Path}: compressed or encrypted nested archives are not supported.");
        return new Rpf8Archive(_handle, false, _context, entry.Name, Path + "\\" + entry.Path,
            BaseOffset + entry.Offset, entry.StoredSize, this, entry);
    }

    public byte[] ReadStored(Rpf8Entry entry)
    {
        RequireFile(entry);
        var data = new byte[entry.StoredSize];
        ReadAt(entry.Offset, data);
        return data;
    }

    public byte[] ReadFile(Rpf8Entry entry)
    {
        RequireFile(entry);
        if (!entry.IsResource)
            return Decode(entry, ReadStored(entry));
        var payload = ReadResourceData(entry);
        var file = new byte[Rsc8Header.Size + payload.Length];
        Rsc8Header.Write(file, entry.ResourceVersion, entry.VirtualFlags, entry.PhysicalFlags);
        payload.CopyTo(file, Rsc8Header.Size);
        return file;
    }

    public byte[] ReadResourceData(Rpf8Entry entry)
    {
        RequireFile(entry);
        if (!entry.IsResource)
            throw new ArgumentException($"{entry.Path} is not a resource.", nameof(entry));
        long length = entry.StoredSize - Rsc8Header.Size;
        if (length < 0)
            throw new InvalidDataException($"{Path}\\{entry.Path}: resource smaller than its header.");
        var payload = new byte[length];
        ReadAt(entry.Offset + Rsc8Header.Size, payload);
        return Decode(entry, payload);
    }

    private byte[] Decode(Rpf8Entry entry, byte[] stored)
    {
        long output = entry.DecompressedSize;
        if (entry.IsEncrypted)
        {
            if (entry.IsSignatureProtected && stored.Length > SignatureSize)
                Array.Resize(ref stored, stored.Length - SignatureSize);
            var cipher = RequireKeys().Cipher(Platform, entry.KeyId);
            Rpf8Bands.Decrypt(cipher, stored, entry.Config, Rpf8Bands.ChunkSize(entry.IsResource, entry.IsCompressed, output),
                entry.IsResource ? Rsc8Header.Size : 0);
        }
        return entry.Compressor switch
        {
            0 => stored,
            1 => Inflate(entry, stored, output),
            2 => RequireOodle().Decompress(stored, checked((int)output)),
            _ => throw new NotSupportedException($"{Path}\\{entry.Path}: unknown compressor {entry.Compressor}."),
        };
    }

    private byte[] Inflate(Rpf8Entry entry, byte[] compressed, long expected)
    {
        try
        {
            using var inflater = new DeflateStream(new MemoryStream(compressed), CompressionMode.Decompress);
            using var result = new MemoryStream((int)Math.Max(expected, 0));
            inflater.CopyTo(result);
            return result.ToArray();
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException($"{Path}\\{entry.Path}: stored data is not a valid deflate stream.", e);
        }
    }

    public void Dispose()
    {
        if (_ownsHandle)
            _handle.Dispose();
    }

    private Rdr2Keys RequireKeys() =>
        _context.Keys ?? throw new InvalidOperationException($"{Path} is encrypted and no RDR2 keys are loaded.");

    private Oodle RequireOodle() =>
        _context.Oodle ?? throw new InvalidOperationException($"{Path}: Oodle is not loaded ({Oodle.LibraryName} from the game folder).");

    private static void RequireFile(Rpf8Entry entry)
    {
        if (entry.IsDirectory)
            throw new ArgumentException($"{entry.Path} is a directory.", nameof(entry));
    }

    private void BuildTree(Rdr2Names names)
    {
        var dirs = new Dictionary<string, Rpf8Entry>(StringComparer.OrdinalIgnoreCase) { [""] = Root };

        Rpf8Entry DirectoryFor(string path)
        {
            if (dirs.TryGetValue(path, out var existing))
                return existing;
            int slash = path.LastIndexOf('\\');
            var parent = DirectoryFor(slash < 0 ? "" : path[..slash]);
            var dir = Rpf8Entry.Directory(path[(slash + 1)..]);
            dir.Path = path;
            dir.Parent = parent;
            parent.AddChild(dir);
            dirs[path] = dir;
            return dir;
        }

        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _entries)
        {
            var (path, resolved) = PathOf(entry, names);
            if (!taken.Add(path))
            {
                path = $"{path}.{entry.Index}";
                taken.Add(path);
            }
            int slash = path.LastIndexOf('\\');
            var parent = DirectoryFor(slash < 0 ? "" : path[..slash]);
            entry.Name = path[(slash + 1)..];
            entry.Path = path;
            entry.Parent = parent;
            entry.NameResolved = resolved;
            parent.AddChild(entry);
        }
        foreach (var dir in dirs.Values)
            dir.SortChildren();
    }

    public static (string Path, bool Resolved) PathOf(Rpf8Entry entry, Rdr2Names names)
    {
        var ext = entry.TypeExtension;
        if (names.Find(entry.Hash) is { } name)
        {
            var path = name.Replace('/', '\\').TrimStart('\\');
            int slash = path.LastIndexOf('\\');
            int dot = path.LastIndexOf('.');
            if (dot <= slash)
                path = path + "." + ext;
            return (path, true);
        }
        return ($"0x{entry.Hash:X8}.{ext}", false);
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
