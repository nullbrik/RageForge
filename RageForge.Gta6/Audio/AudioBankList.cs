/* RAGEFORGE - Audio Bank List And Containers */

using System.Buffers.Binary;

namespace RageForge.Gta6.Audio;

public readonly record struct BankListEntry(uint Container, uint Size, uint Group);

public static class AudioBankList
{
    public const int Lookahead = 128;

    public static List<BankListEntry>? Read(AudioMetaFile m)
    {
        if (m.Schema != AudioSchema.Config) return null;
        foreach (var o in m.Objects)
        {
            if (o.Class != 27) continue;
            var d = m.Body(o);
            if (d.Length < 12) continue;
            int n = (int)BinaryPrimitives.ReadUInt32LittleEndian(d[8..]);
            if (n <= 0 || d.Length != 12 + 24L * n) continue;
            var list = new List<BankListEntry>(n);
            for (int k = 0; k < n; k++)
            {
                var e = d[(12 + 24 * k)..];
                list.Add(new BankListEntry(BinaryPrimitives.ReadUInt32LittleEndian(e), BinaryPrimitives.ReadUInt32LittleEndian(e[4..]), BinaryPrimitives.ReadUInt32LittleEndian(e[16..])));
            }
            return list;
        }
        return null;
    }

    public static void AddContainers(AudioMetaFile m, SortedDictionary<ulong, Dictionary<uint, int>> output)
    {
        foreach (var o in m.Objects)
        {
            if (o.Wave is not { Bank: { } bank } w) continue;
            if (!output.TryGetValue(bank, out var map)) output[bank] = map = [];
            map[w.Container] = map.GetValueOrDefault(w.Container) + 1;
        }
    }

    public static SortedDictionary<ulong, uint> Pick(SortedDictionary<ulong, Dictionary<uint, int>> containers)
    {
        var result = new SortedDictionary<ulong, uint>();
        foreach (var (bank, map) in containers)
        {
            uint best = 0;
            int count = -1;
            foreach (var (h, n) in map)
                if (n > count || (n == count && h < best)) { best = h; count = n; }
            if (count >= 0) result[bank] = best;
        }
        return result;
    }

    public static SortedDictionary<ulong, BankListEntry> Align(IReadOnlyList<BankListEntry> list, IEnumerable<(ulong Offset, ulong Size)> bankSizes, IReadOnlyDictionary<ulong, uint> anchors)
    {
        var banks = bankSizes.OrderBy(b => b.Offset).ToList();
        var position = new Dictionary<ulong, int>();
        for (int i = 0; i < banks.Count; i++) position[banks[i].Offset] = i;
        var byContainer = new Dictionary<uint, List<int>>();
        foreach (var (off, c) in anchors)
            if (position.TryGetValue(off, out int i))
            {
                if (!byContainer.TryGetValue(c, out var l)) byContainer[c] = l = [];
                l.Add(i);
            }
        var anc = new List<(int K, int I)>();
        for (int k = 0; k < list.Count; k++)
            if (byContainer.TryGetValue(list[k].Container, out var l))
                foreach (int i in l)
                    if (banks[i].Size == list[k].Size) anc.Add((k, i));

        var tails = new List<int>();
        var tailAt = new List<int>();
        var prev = new int[anc.Count];
        for (int j = 0; j < anc.Count; j++)
        {
            int i = anc[j].I;
            int p = LowerBound(tails, i);
            if (p == tails.Count) { tails.Add(i); tailAt.Add(j); }
            else { tails[p] = i; tailAt[p] = j; }
            prev[j] = p > 0 ? tailAt[p - 1] : -1;
        }
        var chain = new List<(int K, int I)>();
        for (int j = tailAt.Count > 0 ? tailAt[^1] : -1; j >= 0; j = prev[j]) chain.Add(anc[j]);
        chain.Reverse();

        var result = new SortedDictionary<ulong, BankListEntry>();
        var points = new List<(int K, int I)> { (-1, -1) };
        points.AddRange(chain);
        points.Add((list.Count, banks.Count));
        for (int w = 0; w + 1 < points.Count; w++)
        {
            var (k0, i0) = points[w];
            var (k1, i1) = points[w + 1];
            if (k1 < list.Count) result[banks[i1].Offset] = list[k1];
            int i = i0 + 1;
            for (int k = k0 + 1; k < k1; k++)
            {
                int limit = Math.Min(i1, i + Lookahead);
                int j = i;
                while (j < limit && banks[j].Size != list[k].Size) j++;
                if (j < limit)
                {
                    result[banks[j].Offset] = list[k];
                    i = j + 1;
                }
            }
        }
        return result;
    }

    private static int LowerBound(List<int> sorted, int value)
    {
        int lo = 0, hi = sorted.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (sorted[mid] < value) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
