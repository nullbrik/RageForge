/* RAGEFORGE - Bink Container Header */

using System.Buffers.Binary;
using System.Text;

namespace RageForge.Core.Video;

public readonly record struct BinkAudioTrack(uint Id, uint SampleRate, bool Stereo, ushort Flags);

public sealed record BinkHeader(
    string Signature,
    ulong Size,
    uint Width,
    uint Height,
    uint Frames,
    uint LargestFrame,
    uint FpsNum,
    uint FpsDen,
    uint VideoFlags,
    IReadOnlyList<BinkAudioTrack> Audio,
    int FrameTableOffset,
    int Keyframes,
    bool FrameTableComplete)
{
    public bool IsBink2 => Signature.StartsWith("KB2", StringComparison.Ordinal);
    public double Fps => FpsDen == 0 ? 0 : (double)FpsNum / FpsDen;
    public double Seconds => Fps <= 0 ? 0 : Frames / Fps;

    public static BinkHeader? Parse(ReadOnlySpan<byte> b, ulong remaining)
    {
        if (b.Length < 48) return null;
        bool bink2 = b[..3].SequenceEqual("KB2"u8);
        if (!(bink2 || b[..3].SequenceEqual("BIK"u8)) || b[3] is < (byte)'a' or > (byte)'z') return null;
        ulong size = (ulong)U(b, 4) + 8;
        uint frames = U(b, 8), largest = U(b, 12), frames2 = U(b, 16), w = U(b, 20), h = U(b, 24), fn = U(b, 28), fd = U(b, 32), flags = U(b, 36);
        int tracks = (int)U(b, 40);
        if (size > remaining || size < 64 || frames == 0 || frames != frames2 || w is < 16 or > 8192 || h is < 16 or > 8192 || fn == 0 || fd == 0 || tracks is < 0 or > 16) return null;
        int start = bink2 ? 48 : 44;
        if (b.Length < start + tracks * 12 + 4) return null;
        var audio = new BinkAudioTrack[tracks];
        for (int i = 0; i < tracks; i++)
        {
            uint rateFlags = U(b, start + tracks * 4 + i * 4);
            ushort trackFlags = (ushort)(rateFlags >> 16);
            audio[i] = new BinkAudioTrack(U(b, start + tracks * 8 + i * 4), rateFlags & 0xffff, (trackFlags & 0x2000) != 0, trackFlags);
        }
        int table = start + tracks * 12;
        uint first = U(b, table) & ~1u;
        if (first < table || first > table + (frames + 1L) * 4 + 64) return null;
        uint previous = 0;
        bool ordered = true;
        int keyframes = 0;
        long lastIndex = -1;
        uint lastOffset = 0;
        for (long i = 0; i <= frames && table + i * 4 + 4 <= b.Length; i++)
        {
            uint v = U(b, table + (int)i * 4);
            uint o = v & ~1u;
            if (o < previous || o > size) { ordered = false; break; }
            if (i < frames && (v & 1) != 0) keyframes++;
            previous = o;
            lastIndex = i;
            lastOffset = o;
        }
        bool complete = ordered && lastIndex == frames && lastOffset == size;
        return new BinkHeader(Encoding.ASCII.GetString(b[..4]), size, w, h, frames, largest, fn, fd, flags, audio, table, keyframes, complete);
    }

    public static IEnumerable<(long Offset, BinkHeader Header)> Scan(Stream s, int align = 4096)
    {
        long length = s.Length;
        var probe = new byte[256 << 10];
        var head = new byte[4];
        long pos = 0;
        while (pos + 64 <= length)
        {
            s.Position = pos;
            s.ReadExactly(head);
            if (head.AsSpan(0, 3).SequenceEqual("KB2"u8) || head.AsSpan(0, 3).SequenceEqual("BIK"u8))
            {
                s.Position = pos;
                int n = s.ReadAtLeast(probe, probe.Length, throwOnEndOfStream: false);
                if (Parse(probe.AsSpan(0, n), (ulong)(length - pos)) is { } h)
                {
                    yield return (pos, h);
                    pos = (pos + (long)h.Size + align - 1) / align * align;
                    continue;
                }
            }
            pos += align;
        }
    }

    public static void Extract(Stream s, long offset, ulong size, Stream destination)
    {
        s.Position = offset;
        var buf = new byte[8 << 20];
        ulong left = size;
        while (left > 0)
        {
            int n = (int)Math.Min(left, (ulong)buf.Length);
            s.ReadExactly(buf, 0, n);
            destination.Write(buf, 0, n);
            left -= (ulong)n;
        }
    }

    private static uint U(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
}
