/* RAGEFORGE - Ogg Opus Writer */

using System.Buffers.Binary;
using System.Text;

namespace RageForge.Core.Audio;

public static class OggOpusWriter
{
    public const int DefaultPreSkip = 312;

    private static readonly uint[] CrcTable = BuildCrc();

    private static uint[] BuildCrc()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint r = i << 24;
            for (int k = 0; k < 8; k++) r = (r & 0x8000_0000) != 0 ? (r << 1) ^ 0x04C1_1DB7 : r << 1;
            t[i] = r;
        }
        return t;
    }

    public static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = 0;
        foreach (byte b in data) crc = (crc << 8) ^ CrcTable[(crc >> 24) ^ b];
        return crc;
    }

    public static int PacketSamples(ReadOnlySpan<byte> packet)
    {
        if (packet.Length == 0) return 0;
        int config = packet[0] >> 3;
        int frame = config switch
        {
            < 12 => (config & 3) switch { 0 => 480, 1 => 960, 2 => 1920, _ => 2880 },
            < 16 => (config & 1) == 0 ? 480 : 960,
            _ => (config & 3) switch { 0 => 120, 1 => 240, 2 => 480, _ => 960 },
        };
        int frames = (packet[0] & 3) switch
        {
            0 => 1,
            1 or 2 => 2,
            _ => packet.Length > 1 ? packet[1] & 0x3f : 0,
        };
        return frame * frames;
    }

    public static byte[] Write(IReadOnlyList<ReadOnlyMemory<byte>> packets, int channels, uint serial = 0x52464f47, int preSkip = DefaultPreSkip, int inputRate = 48000)
    {
        var o = new MemoryStream();
        int sequence = 0;
        var head = new byte[19];
        "OpusHead"u8.CopyTo(head);
        head[8] = 1;
        head[9] = (byte)channels;
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(10), (ushort)preSkip);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), (uint)inputRate);
        Page(o, [head], 0x02, 0, serial, sequence++);
        var vendor = Encoding.ASCII.GetBytes("RageForge");
        var tags = new byte[8 + 4 + vendor.Length + 4];
        "OpusTags"u8.CopyTo(tags);
        BinaryPrimitives.WriteUInt32LittleEndian(tags.AsSpan(8), (uint)vendor.Length);
        vendor.CopyTo(tags, 12);
        Page(o, [tags], 0, 0, serial, sequence++);

        long granule = 0;
        var pending = new List<byte[]>();
        int segments = 0;
        for (int i = 0; i < packets.Count; i++)
        {
            var p = packets[i].ToArray();
            int need = p.Length / 255 + 1;
            if (segments + need > 255 && pending.Count > 0)
            {
                Page(o, pending, 0, granule, serial, sequence++);
                pending.Clear();
                segments = 0;
            }
            pending.Add(p);
            segments += need;
            granule += PacketSamples(p);
        }
        Page(o, pending, 0x04, granule, serial, sequence);
        return o.ToArray();
    }

    private static void Page(Stream o, List<byte[]> packets, byte type, long granule, uint serial, int sequence)
    {
        var lacing = new List<byte>();
        foreach (var p in packets)
        {
            int n = p.Length;
            while (n >= 255) { lacing.Add(255); n -= 255; }
            lacing.Add((byte)n);
        }
        int bodyLength = packets.Sum(p => p.Length);
        var page = new byte[27 + lacing.Count + bodyLength];
        "OggS"u8.CopyTo(page);
        page[5] = type;
        BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), granule);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(14), serial);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(18), (uint)sequence);
        page[26] = (byte)lacing.Count;
        lacing.CopyTo(page, 27);
        int at = 27 + lacing.Count;
        foreach (var p in packets)
        {
            p.CopyTo(page, at);
            at += p.Length;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22), Crc(page));
        o.Write(page);
    }
}
