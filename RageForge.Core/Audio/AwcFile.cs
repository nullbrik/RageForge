/* RAGEFORGE - AWC Container */

using System.Buffers.Binary;

namespace RageForge.Core.Audio;

public readonly record struct AwcChunk(byte Tag, int Offset, int Size);

public sealed class AwcFile
{
    public const byte TagData = 0x55;
    public const byte TagStreamFormat = 0x48;
    public const byte TagFormat = 0x76;

    public required ushort Flags { get; init; }
    public required List<List<AwcChunk>> Streams { get; init; }
    public required int Extent { get; init; }
    public IReadOnlyList<uint> Ids { get; init; } = [];

    public bool Multichannel => (Flags & 0x04) != 0;

    public static bool HasMagic(ReadOnlySpan<byte> b) => b.Length >= 16 && b[..4].SequenceEqual("ADAT"u8);

    public static int HeaderLength(ReadOnlySpan<byte> b) => HasMagic(b) ? (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(b[12..]), int.MaxValue) : 0;

    public static AwcFile? ParseStrict(ReadOnlySpan<byte> h)
    {
        if (!HasMagic(h)) return null;
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(h[4..]);
        int n = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(h[8..]), int.MaxValue);
        int hl = HeaderLength(h);
        if (flags >> 24 != 0xFF || (flags & 0xFFFF) != 1 || n <= 0 || n > 20000 || hl < 16 || hl > 4 << 20 || h.Length < hl)
            return null;
        int p = 16;
        if ((flags & 0x0040_0000) != 0) p += 4;
        int first = -1;
        if ((flags & 0x0001_0000) != 0) { first = p; p += 2 * n; }
        if ((flags & 0x0020_0000) != 0) p += 4 * (n + 1);
        if (p + 4L * n > hl) return null;
        var ids = new uint[n];
        var counts = new int[n];
        long total = 0;
        for (int i = 0; i < n; i++)
        {
            uint v = BinaryPrimitives.ReadUInt32LittleEndian(h[(p + 4 * i)..]);
            ids[i] = v & 0x1FFF_FFFF;
            counts[i] = (int)(v >> 29);
            total += counts[i];
        }
        if (first >= 0)
        {
            int acc = 0;
            for (int i = 0; i < n; i++)
            {
                if (BinaryPrimitives.ReadUInt16LittleEndian(h[(first + 2 * i)..]) != acc) return null;
                acc += counts[i];
            }
        }
        p += 4 * n;
        if (p + 8 * total != hl) return null;
        long extent = hl;
        var streams = new List<List<AwcChunk>>(n);
        foreach (int count in counts)
        {
            var chunks = new List<AwcChunk>(count);
            for (int k = 0; k < count; k++, p += 8)
            {
                ulong v = BinaryPrimitives.ReadUInt64LittleEndian(h[p..]);
                var c = new AwcChunk((byte)(v >> 56), (int)(v & 0x0FFF_FFFF), (int)((v >> 28) & 0x0FFF_FFFF));
                if (c.Size > 0 && c.Offset < hl) return null;
                extent = Math.Max(extent, (long)c.Offset + c.Size);
                chunks.Add(c);
            }
            streams.Add(chunks);
        }
        return new AwcFile { Flags = (ushort)(flags >> 16), Streams = streams, Extent = (int)extent, Ids = ids };
    }

    public static AwcFile? Parse(ReadOnlySpan<byte> b, long available = long.MaxValue)
    {
        if (!HasMagic(b))
            return null;
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(b[6..]);
        int sc = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[8..]);
        int doff = (int)BinaryPrimitives.ReadUInt32LittleEndian(b[12..]);
        if (sc <= 0 || sc > 4096 || doff < 16 || doff > b.Length)
            return null;

        var counts = new int[sc];
        for (int x = Math.Max(16, (doff - sc * 60) & ~1); x + sc * 4 <= doff; x += 2)
        {
            int total = 0;
            for (int i = 0; i < sc; i++)
            {
                counts[i] = (int)(BinaryPrimitives.ReadUInt32LittleEndian(b[(x + i * 4)..]) >> 29);
                total += counts[i];
            }
            if (total == 0 || x + sc * 4 + total * 8 != doff)
                continue;

            int off = x + sc * 4;
            int extent = doff;
            bool ok = true;
            var streams = new List<List<AwcChunk>>(sc);
            var ids = new uint[sc];
            for (int i = 0; i < sc; i++)
                ids[i] = BinaryPrimitives.ReadUInt32LittleEndian(b[(x + i * 4)..]) & 0x1FFF_FFFF;
            foreach (int n in counts)
            {
                var chunks = new List<AwcChunk>(n);
                for (int k = 0; k < n; k++)
                {
                    ulong v = BinaryPrimitives.ReadUInt64LittleEndian(b[off..]);
                    off += 8;
                    var c = new AwcChunk((byte)(v >> 56), (int)(v & 0x0FFF_FFFF), (int)((v >> 28) & 0x0FFF_FFFF));
                    if ((long)c.Offset + c.Size > available) ok = false;
                    extent = Math.Max(extent, c.Offset + c.Size);
                    chunks.Add(c);
                }
                streams.Add(chunks);
            }
            if (ok)
                return new AwcFile { Flags = flags, Streams = streams, Extent = extent, Ids = ids };
        }
        return null;
    }
}
