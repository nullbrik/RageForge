/* RAGEFORGE - RPF9 Table Of Contents */

using System.Buffers.Binary;
using ICSharpCode.SharpZipLib.Zip.Compression;

namespace RageForge.Gta6.Rpf9;

public sealed record Rpf9Column(ulong Hash, uint Count, uint Offset, ushort ElementSize, ushort Flags);

public sealed record Rpf9CryptoRecord(uint KeyId, ushort Kind, byte[] Iv, ulong First, ulong On, ulong Off, ulong Tail);

public sealed record Rpf9TocEntry(uint Row, ulong Offset, uint Flags, ulong Stored, ulong Unpacked, Rpf9CryptoRecord? Crypto, uint? ResourceType, ulong? FileId)
{
    public int DataStart => ResourceType is null ? 0 : Rpf9Toc.ResourcePrefix;
}

public sealed class Rpf9Toc
{
    public const ulong EntryColumn = 0x33f70dfaf2c50989;
    public const ulong ResourceColumn = 0xba180afb232d1b4b;
    public const ulong CryptoColumn = 0x286030a358a789fb;
    public const ulong FileIdColumn = 0x73bcb72dce74f11f;
    public const int ResourcePrefix = 16;
    public const uint RawDeflateFlag = 0x100;
    public const ushort StreamCipherKind = 0x11;
    private const int HeaderSize = 0x40;
    private const int Chunk = 0x10000;
    private const uint MaxToc = 1u << 28;
    private const int MaxPresize = 1 << 24;

    private readonly byte[] _raw;
    private readonly int[] _indexed;
    private readonly int[] _slots;
    private readonly int _rowIndex, _data, _direct;

    private Rpf9Toc(byte[] raw, IReadOnlyList<Rpf9Column> columns, int[] indexed, int rowIndex, int data, int direct)
    {
        _raw = raw;
        Columns = columns;
        _indexed = indexed;
        _slots = new int[columns.Count];
        Array.Fill(_slots, -1);
        for (int k = 0; k < indexed.Length; k++)
            _slots[indexed[k]] = k;
        _rowIndex = rowIndex;
        _data = data;
        _direct = direct;
    }

    public IReadOnlyList<Rpf9Column> Columns { get; }

    public uint Rows => U32(_raw, 0x24);

    public int IndexWidth => _raw[0x2C];

    private static int Round16(long x) => checked((int)((x + 15) & ~15L));

    private static ushort U16(byte[] b, int o) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o));

    private static uint U32(byte[] b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o));

    private static ulong U64(byte[] b, int o) => BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(o));

    private static Span<byte> Range(byte[] b, int from, int to) =>
        from >= 0 && from <= to && to <= b.Length ? b.AsSpan(from, to - from) : throw new InvalidDataException($"Table of contents span 0x{from:x}..0x{to:x} is outside the table.");

    public static Rpf9Toc Read(Stream stream, long archiveBase, IRpf9Cipher cipher)
    {
        var head = new byte[HeaderSize];
        stream.Seek(archiveBase, SeekOrigin.Begin);
        stream.ReadExactly(head);
        if (!head.AsSpan(0, 4).SequenceEqual(Rpf9Header.Magic))
            throw new InvalidDataException($"No RPF9 archive at 0x{archiveBase:x}.");
        uint tocEnd = U32(head, 0x04);
        int indexEnd = checked((int)U32(head, 0x08));
        if (tocEnd < HeaderSize || tocEnd > MaxToc)
            throw new InvalidDataException($"Table of contents size 0x{tocEnd:x} is not plausible.");
        var raw = new byte[tocEnd];
        head.CopyTo(raw, 0);
        stream.ReadExactly(raw.AsSpan(HeaderSize));

        int sections = U16(raw, 0x1A);
        int block = checked((int)U32(raw, 0x1C));
        int tail = checked((int)U32(raw, 0x30));
        byte selector = raw[0x2E];
        int a = HeaderSize;
        int b = a + Round16(sections * 8L);
        if (tail > block || (long)b + block > raw.Length || indexEnd > raw.Length)
            throw new InvalidDataException("Table of contents header does not add up.");
        if (selector != 0)
        {
            if ((selector & 1) + 1 != 2)
                throw new NotSupportedException($"Header cipher mode {(selector & 1) + 1} is not supported.");
            ulong header = cipher.HeaderKey((byte)(selector >> 1));
            cipher.BlockDecrypt(header, Range(raw, a, b));
            cipher.BlockDecrypt(header, Range(raw, b, b + block - tail));
        }

        long found = -1;
        for (int i = 0; i < sections; i++)
            if (U16(raw, a + i * 8) == 1)
                found = b + (long)U32(raw, a + i * 8 + 4);
        if (found >= 0)
        {
            if (found + 22 > raw.Length)
                throw new InvalidDataException("Key descriptor is outside the table of contents.");
            int descriptor = (int)found;
            uint keyId = U32(raw, descriptor);
            ushort kind = U16(raw, descriptor + 4);
            var iv = raw.AsSpan(descriptor + 6, 16).ToArray();
            ulong context = cipher.BlockKey(keyId, iv);
            int start = b + block - tail;
            if (tail != 0)
            {
                cipher.BlockDecrypt(context, Range(raw, start, start + tail));
                if (kind is >= 3 and <= 5)
                    cipher.BlockReset(context, iv);
            }
            cipher.BlockDecrypt(context, Range(raw, b + block, indexEnd));
        }
        return Parse(raw, sections, block, indexEnd);
    }

    private static Rpf9Toc Parse(byte[] raw, int sections, int block, int indexEnd)
    {
        int count = U16(raw, 0x20);
        int direct = U16(raw, 0x22);
        uint rows = U32(raw, 0x24);
        int width = raw[0x2C];
        int c = Round16(HeaderSize + Round16(sections * 8L) + block);
        int d = c + count * 24;
        if (d > raw.Length)
            throw new InvalidDataException("Column table is outside the table of contents.");
        var columns = new Rpf9Column[count];
        for (int i = 0; i < count; i++)
        {
            int o = c + i * 24;
            columns[i] = new Rpf9Column(U64(raw, o), U32(raw, o + 8), U32(raw, o + 12), U16(raw, o + 16), U16(raw, o + 18));
        }
        var indexed = Enumerable.Range(0, count).Where(i => columns[i].Flags == 0).ToArray();
        if (count > 0 && width is < 1 or > 4)
            throw new InvalidDataException($"Row index width {width} is not supported.");
        if (indexed.Length + direct != count)
            throw new InvalidDataException("Column flags do not match the header: wrong key or unknown layout.");
        long data = (d + (long)indexed.Length * rows * width + 7) & ~7L;
        if (data > raw.Length)
            throw new InvalidDataException("Row index is outside the table of contents.");
        return new Rpf9Toc(raw, columns, indexed, d, (int)data, indexEnd);
    }

    public int Column(ulong hash)
    {
        for (int i = 0; i < Columns.Count; i++)
            if (Columns[i].Hash == hash)
                return i;
        return -1;
    }

    public long? Element(int column, uint row)
    {
        if (column < 0 || row >= Rows) return null;
        if (Columns[column].Flags != 0) return row;
        int slot = _slots[column];
        if (slot < 0) return null;
        int width = IndexWidth;
        long at = _rowIndex + ((long)row * _indexed.Length + slot) * width;
        if (at + width > _raw.Length) return null;
        uint value = 0;
        for (int k = 0; k < width; k++)
            value |= (uint)_raw[at + k] << (8 * k);
        uint none = width == 4 ? uint.MaxValue : (1u << (8 * width)) - 1;
        return value == none ? null : value;
    }

    public ReadOnlySpan<byte> Cell(int column, long element)
    {
        var c = Columns[column];
        long at = (c.Flags != 0 ? _direct : _data + c.Offset) + element * c.ElementSize;
        return at >= 0 && at + c.ElementSize <= _raw.Length ? _raw.AsSpan((int)at, c.ElementSize) : [];
    }

    public bool HasEntries => Column(EntryColumn) >= 0 || Column(ResourceColumn) >= 0;

    public List<Rpf9TocEntry> Entries()
    {
        int files = Column(EntryColumn), resources = Column(ResourceColumn);
        if (files >= 0 && Columns[files].ElementSize != 24) files = -1;
        if (resources >= 0 && Columns[resources].ElementSize != 20) resources = -1;
        int crypto = Column(CryptoColumn);
        if (crypto >= 0 && Columns[crypto].ElementSize != 64) crypto = -1;
        int ids = Column(FileIdColumn);
        if (ids >= 0 && Columns[ids].ElementSize != 8) ids = -1;
        var entries = new List<Rpf9TocEntry>();
        uint rows = Rows;
        for (uint row = 0; row < rows; row++)
        {
            long? file = files >= 0 ? Element(files, row) : null;
            long? resource = file is null && resources >= 0 ? Element(resources, row) : null;
            if (file is null && resource is null) continue;
            var e = file is { } f ? Cell(files, f) : Cell(resources, resource!.Value);
            if (e.IsEmpty) throw new InvalidDataException($"Row {row}: entry is outside the table of contents.");
            Rpf9CryptoRecord? record = null;
            if (crypto >= 0 && Element(crypto, row) is { } ci && Cell(crypto, ci) is { IsEmpty: false } r)
                record = new Rpf9CryptoRecord(BinaryPrimitives.ReadUInt32LittleEndian(r), BinaryPrimitives.ReadUInt16LittleEndian(r[4..]), r.Slice(6, 16).ToArray(),
                    BinaryPrimitives.ReadUInt64LittleEndian(r[0x18..]), BinaryPrimitives.ReadUInt64LittleEndian(r[0x20..]),
                    BinaryPrimitives.ReadUInt64LittleEndian(r[0x28..]), BinaryPrimitives.ReadUInt64LittleEndian(r[0x30..]));
            ulong? id = ids >= 0 && Element(ids, row) is { } ii && Cell(ids, ii) is { IsEmpty: false } idCell ? BinaryPrimitives.ReadUInt64LittleEndian(idCell) : null;
            ulong q = BinaryPrimitives.ReadUInt64LittleEndian(e);
            entries.Add(file is not null
                ? new Rpf9TocEntry(row, (q & 0xFF_FFFF_FFFF) << 4, (uint)(q >> 40), checked(BinaryPrimitives.ReadUInt64LittleEndian(e[8..]) * 16), BinaryPrimitives.ReadUInt64LittleEndian(e[16..]), record, null, id)
                : new Rpf9TocEntry(row, (ulong)BinaryPrimitives.ReadUInt32LittleEndian(e[12..]) << 4, 0, (ulong)BinaryPrimitives.ReadUInt32LittleEndian(e[8..]) << 4, q & 0xFFFF_FFF0, record, BinaryPrimitives.ReadUInt32LittleEndian(e[16..]), id));
        }
        return entries;
    }

    public static List<long> NestedArchives(Stream stream, long archiveBase, IEnumerable<Rpf9TocEntry> entries)
    {
        var nested = new List<long>();
        Span<byte> magic = stackalloc byte[4];
        foreach (var e in entries)
        {
            if (e.Stored < HeaderSize || e.Offset == 0 || e.ResourceType is not null) continue;
            stream.Seek(archiveBase + (long)e.Offset, SeekOrigin.Begin);
            if (stream.Read(magic) == 4 && magic.SequenceEqual(Rpf9Header.Magic))
                nested.Add((long)e.Offset);
        }
        return nested;
    }

    public static List<(long Offset, long Length)> EncryptedSpans(long size, Rpf9CryptoRecord record)
    {
        long first = (long)record.First, on = (long)record.On, off = (long)record.Off, tail = (long)record.Tail;
        if (off == 0 || on == 0) return [(0, size)];
        if (first < 0 || on < 0 || off < 0 || tail < 0) throw new InvalidDataException("Encryption pattern is out of range.");
        var spans = new List<(long Offset, long Length)> { (0, Math.Min(first + on, size)) };
        for (long p = first + on + off; p < size; p += on + off)
            spans.Add((p, Math.Min(on, size - p)));
        if (tail == 0) return spans;
        long from = Math.Max(size - tail, 0);
        while (spans.Count > 0 && spans[^1].Offset >= from)
            spans.RemoveAt(spans.Count - 1);
        if (spans.Count > 0 && spans[^1].Offset + spans[^1].Length >= from)
            spans[^1] = (spans[^1].Offset, size - spans[^1].Offset);
        else
            spans.Add((from, size - from));
        return spans;
    }

    public static void Decrypt(IRpf9Cipher cipher, Span<byte> stored, int start, Rpf9CryptoRecord record)
    {
        if (record.Kind != StreamCipherKind)
            throw new NotSupportedException($"Crypto record type 0x{record.Kind:x} is not supported.");
        if (start > stored.Length) return;
        var data = stored[start..];
        var spans = EncryptedSpans(data.Length, record);
        if (spans is [(0, var whole)] && whole == data.Length)
        {
            cipher.StreamDecrypt(record.KeyId, record.Iv, data);
            return;
        }
        var (lastOffset, lastLength) = spans[^1];
        var plain = data[..(int)(lastOffset + lastLength)].ToArray();
        cipher.StreamDecrypt(record.KeyId, record.Iv, plain);
        foreach (var (offset, length) in spans)
            plain.AsSpan((int)offset, (int)length).CopyTo(data.Slice((int)offset, (int)length));
    }

    public static byte[] Unpack(ReadOnlySpan<byte> stored, int start, long unpacked, uint flags) => UnpackParts(stored, start, unpacked, flags, false).First;

    public static (byte[] First, byte[] Second) UnpackParts(ReadOnlySpan<byte> stored, int start, long unpacked, uint flags, bool second = true)
    {
        if (start > stored.Length) throw new InvalidDataException("Stored bytes are shorter than their prefix.");
        return UnpackParts(stored.ToArray(), start, unpacked, flags, second);
    }

    private static (byte[] First, byte[] Second) UnpackParts(byte[] source, int start, long unpacked, uint flags, bool second)
    {
        if (start > source.Length) throw new InvalidDataException("Stored bytes are shorter than their prefix.");
        int want = checked((int)unpacked);
        if ((flags & RawDeflateFlag) != 0)
        {
            var (whole, used) = Inflate(source, 0, true, want) ?? throw new InvalidDataException("The deflate stream is damaged.");
            if (whole.Length != want || source.Length - used >= 16)
                throw new InvalidDataException($"Unpacked to {whole.Length} bytes, the table says {want}.");
            return (whole, []);
        }
        int p = start;
        var inflater = new Inflater(false);
        byte[] buffer = [];
        var first = Chunks(source, ref p, want, true, inflater, ref buffer);
        if (first.Length != want) throw new InvalidDataException($"Unpacked to {first.Length} bytes, the table says {want}.");
        return (first, second ? Chunks(source, ref p, int.MaxValue, false, inflater, ref buffer) : []);
    }

    private static byte[] Chunks(byte[] source, ref int p, int want, bool exact, Inflater inflater, ref byte[] buffer)
    {
        var output = new MemoryStream(exact ? Math.Min(want, MaxPresize) : 0);
        while (p < source.Length && output.Length < want)
        {
            if (!exact && source.AsSpan(p).IndexOfAnyExcept((byte)0) < 0) break;
            int left = (int)Math.Min(want - output.Length, int.MaxValue);
            if (source.Length - p >= 2 && source[p] == 0x78 && source[p + 1] == 0xDA && Inflate(inflater, source, p, exact ? left : Array.MaxLength - 1, ref buffer) is var (written, used))
            {
                output.Write(buffer, 0, written);
                p = Round16(p + (long)used);
                continue;
            }
            int n = Math.Min(Math.Min(left, Chunk), source.Length - p);
            if (exact && n < Math.Min(left, Chunk)) throw new InvalidDataException($"Stored bytes end inside a chunk at 0x{p:x}.");
            output.Write(source, p, n);
            p = Round16(p + (long)n);
        }
        return output.Length == output.Capacity ? output.GetBuffer() : output.ToArray();
    }

    private static (byte[] Data, int Used)? Inflate(byte[] source, int offset, bool raw, int limit)
    {
        byte[] buffer = [];
        if (Inflate(new Inflater(raw), source, offset, limit, ref buffer) is not var (written, used)) return null;
        Array.Resize(ref buffer, written);
        return (buffer, used);
    }

    private static (int Written, int Used)? Inflate(Inflater inflater, byte[] source, int offset, int limit, ref byte[] buffer)
    {
        inflater.Reset();
        inflater.SetInput(source, offset, source.Length - offset);
        int capacity = Math.Min(limit, Chunk) + 1;
        if (buffer.Length < capacity) buffer = new byte[capacity];
        int written = 0;
        try
        {
            while (!inflater.IsFinished)
            {
                if (written == capacity)
                {
                    if (written > limit) return null;
                    capacity = Math.Min(capacity * 2, limit + 1);
                    if (buffer.Length < capacity) Array.Resize(ref buffer, capacity);
                }
                int n = inflater.Inflate(buffer, written, capacity - written);
                if (n == 0 && (inflater.IsNeedingInput || inflater.IsNeedingDictionary)) return null;
                written += n;
            }
        }
        catch (ICSharpCode.SharpZipLib.SharpZipBaseException)
        {
            return null;
        }
        if (written > limit) return null;
        return (written, source.Length - offset - inflater.RemainingInput);
    }

    public static byte[] ReadFile(Stream stream, long archiveBase, Rpf9TocEntry entry, IRpf9Cipher? cipher) =>
        ReadParts(stream, archiveBase, entry, cipher, false).First;

    public static (byte[] First, byte[] Second) ReadParts(Stream stream, long archiveBase, Rpf9TocEntry entry, IRpf9Cipher? cipher, bool second = true)
    {
        if (entry.Stored > int.MaxValue) throw new InvalidDataException($"Stored size 0x{entry.Stored:x} is not plausible.");
        var stored = new byte[entry.Stored];
        stream.Seek(archiveBase + (long)entry.Offset, SeekOrigin.Begin);
        stream.ReadExactly(stored);
        if (entry.Crypto is { } record)
            Decrypt(cipher ?? throw new InvalidOperationException("This file is encrypted and the game executable is not available."), stored, entry.DataStart, record);
        return UnpackParts(stored, entry.DataStart, (long)entry.Unpacked, entry.Flags, second);
    }
}
