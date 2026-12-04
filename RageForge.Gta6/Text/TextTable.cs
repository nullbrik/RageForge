/* RAGEFORGE - Localised Text Tables */

using System.Text;
using RageForge.Gta6.Carve;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Text;

public static class TextTable
{
    public const uint StringRefs = 0xa8478889;
    public const uint HashMap = 0x101;
    public const uint Blob = 0x10;

    public static SortedDictionary<uint, string>? Parse(byte[] wholeResource) => Parse(RageResource.FromPages(wholeResource, []));

    public static bool Is(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        return blocks.Exists(b => b.Hash == StringRefs) && blocks.Exists(b => b.Hash == HashMap) && blocks.Exists(b => b.Hash == Blob);
    }

    public static SortedDictionary<uint, string>? Parse(RageResource r)
    {
        var blocks = MapPlacement.Blocks(r);
        int refsIndex = blocks.FindIndex(b => b.Hash == StringRefs);
        int mapIndex = blocks.FindIndex(b => b.Hash == HashMap);
        if (refsIndex < 0 || mapIndex < 0 || !blocks.Exists(b => b.Hash == Blob)) return null;
        if (Span(r, blocks[refsIndex]) is not var (refsAt, refsSize) || Span(r, blocks[mapIndex]) is not var (mapAt, mapSize)) return null;
        int count = refsSize / 16;
        var result = new SortedDictionary<uint, string>();
        for (int o = mapAt; o + 16 <= mapAt + mapSize; o += 16)
        {
            uint hash = r.U32(o);
            ulong v = r.U64(o + 8);
            if (hash == 0 || r.U32(o + 4) != 0 || (v & 0xff_ffff) != 1) continue;
            ulong index = v >> 24;
            if (index >= (ulong)count) continue;
            ulong reference = r.U64(refsAt + 16 * (int)index + 8);
            int at = (int)(reference >> 20);
            int block = (int)(reference & 0xf_ffff) - 1;
            if (block < 0 || block >= blocks.Count || blocks[block].Hash != Blob || Span(r, blocks[block]) is not var (blobAt, blobSize) || at > blobSize) return null;
            var s = r.Sys.AsSpan(blobAt + at, blobSize - at);
            int end = s.IndexOf((byte)0);
            result[hash] = Encoding.UTF8.GetString(end < 0 ? s : s[..end]);
        }
        return result.Count == 0 && count > 0 ? null : result;
    }

    private static (int At, int Size)? Span(RageResource r, (uint Hash, uint Size, ulong Ptr) block) =>
        r.SysOff(block.Ptr) is { } at && at + (long)block.Size <= r.Sys.Length ? (at, (int)block.Size) : null;

    public static string Plain(string s)
    {
        var sb = new StringBuilder(s.Length);
        int i = 0;
        while (i < s.Length)
        {
            int open = s.IndexOf('~', i);
            if (open < 0) { sb.Append(s, i, s.Length - i); break; }
            sb.Append(s, i, open - i);
            int close = s.IndexOf('~', open + 1);
            if (close < 0) { sb.Append(s, open, s.Length - open); break; }
            var code = s.AsSpan(open + 1, close - open - 1);
            if (code is "n" || code.StartsWith("sl:")) sb.Append(' ');
            i = close + 1;
        }
        return string.Join(' ', sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
