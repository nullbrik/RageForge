/* RAGEFORGE - BCPack BC7 */

using static RageForge.Gta6.Ttpf.BcPackFormats;
using T = RageForge.Gta6.Ttpf.BcPackTables;

namespace RageForge.Gta6.Ttpf;

public static class Bc7
{
    private readonly record struct Mode(int Subsets, int PartitionBits, int RotationBits, int SelectionBits, int ColourBits, int AlphaBits, int PBits, int IndexBits, int SecondaryBits);

    private static readonly Mode[] Modes =
    [
        new(3, 4, 0, 0, 4, 0, 1, 3, 0),
        new(2, 6, 0, 0, 6, 0, 2, 3, 0),
        new(3, 6, 0, 0, 5, 0, 0, 2, 0),
        new(2, 6, 0, 0, 7, 0, 1, 2, 0),
        new(1, 0, 2, 1, 5, 6, 0, 2, 3),
        new(1, 0, 2, 0, 7, 8, 0, 2, 2),
        new(1, 0, 0, 0, 7, 7, 1, 4, 0),
        new(2, 6, 0, 0, 5, 5, 1, 2, 0),
    ];

    private static readonly (byte Mode, byte Rotation, byte Selection, byte Partition)?[] Headers = BuildHeaders();

    private static (byte, byte, byte, byte)?[] BuildHeaders()
    {
        var h = new (byte, byte, byte, byte)?[32 * 32];
        for (int k = 0; k + 5 < T.Bc7Headers.Length; k += 6)
            h[T.Bc7Headers[k] * 32 + T.Bc7Headers[k + 1]] = (T.Bc7Headers[k + 2], T.Bc7Headers[k + 3], T.Bc7Headers[k + 4], T.Bc7Headers[k + 5]);
        return h;
    }

    private sealed class Block
    {
        public int Mode, Partition, Rotation, Selection;
        public readonly byte[,,] Endpoints = new byte[3, 2, 4];
        public readonly byte[,] P = new byte[3, 2];
        public readonly byte[,] Indices = new byte[2, 16];
    }

    private static int RotatedChannel(int rotation) => (rotation & 3) switch { 0 => 3, 1 => 0, 2 => 1, _ => 2 };

    private static int[] Widths(int mode, int rotation)
    {
        switch (mode)
        {
            case 0: return [5, 4, 4, 0];
            case 1: return [7, 6, 6, 0];
            case 2: return [5, 5, 5, 0];
            case 3: return [8, 7, 7, 0];
            case 6: return [8, 7, 7, 7];
            case 7: return [6, 5, 5, 5];
        }
        int[] w = mode == 5 ? [7, 7, 7, 7] : [5, 5, 5, 5];
        w[RotatedChannel(rotation)] = mode == 5 ? 8 : 6;
        return w;
    }

    private static (int Primary, int Secondary) LaneIndexBits(int mode) => mode switch { 6 => (4, 0), 5 => (2, 2), 4 => (3, 2), 0 or 1 => (3, 0), _ => (2, 0) };

    private static int EndpointLane(int subsets, int subset, int channel) =>
        subsets == 3 && subset == 2 ? channel switch { 0 => 10, 1 => 5, _ => 9 } : subset == 0 ? 2 + channel : 6 + channel;

    private static int Anchor(int subsets, int partition, int subset) => subset == 0 ? 0 : subsets == 2 ? T.Anchor2[partition] : T.Anchor3[(subset - 1) * 64 + partition];

    private static int SubsetOf(int subsets, int partition, int pixel) => subsets switch
    {
        1 => 0,
        2 => (int)(T.Partition2[partition] >> (2 * pixel) & 3),
        _ => (int)(T.Partition3[partition] >> (2 * pixel) & 3),
    };

    public static (byte[], int) Assemble(ushort[][] l, int blocks)
    {
        var taintEp = new bool[blocks];
        var taintIx = new bool[blocks];
        int unfitted = 0;
        var endpoints = new byte[blocks * 24];
        var indices = new byte[blocks * 32];
        var output = new byte[blocks * 16];
        var pe = new byte[24];
        var pq = new byte[32];
        Span<byte> v = stackalloc byte[4];
        for (int i = 0; i < blocks; i++)
        {
            int e = 2 * i, o = e + 1;
            int di = Interleave(l[1][e], l[1][o], 4);
            int de = (di + Unzigzag(Interleave(l[0][e], l[0][o], 4))) & 255;
            taintEp[i] = de != 0 && (de <= i ? taintEp[i - de] : T.Bc7HistEndpointsKnown[256 + i - de] == 0);
            taintIx[i] = di != 0 && (di <= i ? taintIx[i - di] : T.Bc7HistIndicesKnown[256 + i - di] == 0);
            Load(pe, endpoints, 24, T.Bc7HistEndpoints, T.Bc7HistEndpointsKnown, i, de);
            Load(pq, indices, 32, T.Bc7HistIndices, T.Bc7HistIndicesKnown, i, di);
            var st = endpoints.AsSpan(i * 24, 24);
            var q = indices.AsSpan(i * 32, 32);
            if (Headers[(l[15][e] & 31) * 32 + (l[15][o] & 31)] is not { } header)
            {
                pe.CopyTo(st);
                pq.CopyTo(q);
                taintEp[i] = taintIx[i] = true;
                unfitted++;
                continue;
            }
            var (mode, rotation, selection, partition) = header;
            if (taintEp[i] || taintIx[i]) unfitted++;
            var m = Modes[mode];
            int channels = mode <= 3 ? 3 : 4;
            var w = Widths(mode, rotation);
            pe.CopyTo(st);
            for (int s = 0; s < m.Subsets; s++)
                for (int ch = 0; ch < channels; ch++)
                {
                    int lane = EndpointLane(m.Subsets, s, ch);
                    for (int ep = 0; ep < 2; ep++)
                    {
                        int at = s * 8 + ep * 4 + ch;
                        st[at] = (byte)(Wrap((pe[at] >> (8 - w[ch])) + Unzigzag(l[lane][e + ep]), w[ch]) << (8 - w[ch]));
                    }
                }
            if (channels == 3)
                for (int k = 3; k < 24; k += 4) st[k] = 0;
            for (int s = m.Subsets; s < 3; s++) st[..8].CopyTo(st[(s * 8)..]);

            var (b1, b2) = LaneIndexBits(mode);
            pq.CopyTo(q);
            ReadOnlySpan<int> primary = [11, 12, 13, 14];
            ReadOnlySpan<int> secondary = [6, 7, 8, 10];
            for (int set = 0; set < 2; set++)
            {
                int b = set == 0 ? b1 : b2;
                if (b == 0)
                {
                    q.Slice(16 * set, 16).Clear();
                    continue;
                }
                var lanes = set == 0 ? primary : secondary;
                for (int k = 0; k < 4; k++)
                    for (int h = 0; h < 2; h++)
                    {
                        var (left, right) = IndexDeltas(l[lanes[k]][e + h], b, k);
                        int p0 = 16 * set + 4 * k + 2 * h;
                        q[p0] = (byte)(Wrap((pq[p0] >> (4 - b)) + Unzigzag(left), b) << (4 - b));
                        q[p0 + 1] = (byte)(Wrap((pq[p0 + 1] >> (4 - b)) + Unzigzag(right), b) << (4 - b));
                    }
            }

            var f = new Block { Mode = mode, Partition = partition, Rotation = rotation, Selection = selection };
            int rc = RotatedChannel(rotation);
            for (int s = 0; s < m.Subsets; s++)
                for (int ep = 0; ep < 2; ep++)
                {
                    v.Clear();
                    for (int ch = 0; ch < channels; ch++) v[ch] = (byte)(st[s * 8 + ep * 4 + ch] >> (8 - w[ch]));
                    if (m.PBits != 0)
                    {
                        f.P[s, ep] = (byte)(v[0] & 1);
                        v[0] >>= 1;
                    }
                    if (mode is 4 or 5 && rc != 3) (v[rc], v[3]) = (v[3], v[rc]);
                    for (int ch = 0; ch < 4; ch++) f.Endpoints[s, ep, ch] = v[ch];
                }
            for (int p = 0; p < 16; p++)
                if (mode == 4)
                {
                    f.Indices[0, p] = (byte)(q[16 + p] >> 2);
                    f.Indices[1, p] = (byte)(q[p] >> 1);
                }
                else
                {
                    f.Indices[0, p] = (byte)(q[p] >> (4 - b1));
                    if (b2 > 0) f.Indices[1, p] = (byte)(q[16 + p] >> (4 - b2));
                }
            Normalise(f);
            if (!Pack(f, output.AsSpan(i * 16, 16)))
            {
                for (int s = 0; s < m.Subsets; s++) f.Indices[0, Anchor(m.Subsets, partition, s)] &= (byte)((1 << (m.IndexBits - 1)) - 1);
                if (m.SecondaryBits > 0) f.Indices[1, 0] &= (byte)((1 << (m.SecondaryBits - 1)) - 1);
                Pack(f, output.AsSpan(i * 16, 16));
            }
        }
        return (output, unfitted);
    }

    private static void Load(byte[] into, byte[] states, int size, byte[] history, byte[] known, int i, int d)
    {
        if (d == 0) Array.Clear(into);
        else if (d <= i) Array.Copy(states, (i - d) * size, into, 0, size);
        else if (known[256 + i - d] != 0) Array.Copy(history, (256 + i - d) * size, into, 0, size);
        else Array.Clear(into);
    }

    private static void Normalise(Block f)
    {
        var m = Modes[f.Mode];
        if (m.SecondaryBits > 0)
        {
            for (int set = 0; set < 2; set++)
            {
                int b = set == 0 ? m.IndexBits : m.SecondaryBits;
                if ((f.Indices[set, 0] & (1 << (b - 1))) == 0) continue;
                bool alpha = set == 0 == (f.Selection == 1);
                for (int c = alpha ? 3 : 0; c < (alpha ? 4 : 3); c++)
                    (f.Endpoints[0, 0, c], f.Endpoints[0, 1, c]) = (f.Endpoints[0, 1, c], f.Endpoints[0, 0, c]);
                for (int p = 0; p < 16; p++) f.Indices[set, p] = (byte)((1 << b) - 1 - f.Indices[set, p]);
            }
            return;
        }
        for (int s = 0; s < m.Subsets; s++)
        {
            if ((f.Indices[0, Anchor(m.Subsets, f.Partition, s)] & (1 << (m.IndexBits - 1))) == 0) continue;
            for (int c = 0; c < 4; c++) (f.Endpoints[s, 0, c], f.Endpoints[s, 1, c]) = (f.Endpoints[s, 1, c], f.Endpoints[s, 0, c]);
            if (m.PBits == 1) (f.P[s, 0], f.P[s, 1]) = (f.P[s, 1], f.P[s, 0]);
            for (int p = 0; p < 16; p++)
                if (SubsetOf(m.Subsets, f.Partition, p) == s) f.Indices[0, p] = (byte)((1 << m.IndexBits) - 1 - f.Indices[0, p]);
        }
    }

    private static bool Pack(Block f, Span<byte> block)
    {
        var m = Modes[f.Mode];
        var w = new BitWriter();
        w.Put(1u << f.Mode, f.Mode + 1);
        w.Put((uint)f.Partition, m.PartitionBits);
        w.Put((uint)f.Rotation, m.RotationBits);
        w.Put((uint)f.Selection, m.SelectionBits);
        for (int ch = 0; ch < 3; ch++)
            for (int s = 0; s < m.Subsets; s++)
                for (int ep = 0; ep < 2; ep++) w.Put(f.Endpoints[s, ep, ch], m.ColourBits);
        if (m.AlphaBits > 0)
            for (int s = 0; s < m.Subsets; s++)
                for (int ep = 0; ep < 2; ep++) w.Put(f.Endpoints[s, ep, 3], m.AlphaBits);
        if (m.PBits == 1)
            for (int s = 0; s < m.Subsets; s++)
                for (int ep = 0; ep < 2; ep++) w.Put(f.P[s, ep], 1);
        else if (m.PBits == 2)
            for (int s = 0; s < m.Subsets; s++) w.Put(f.P[s, 0], 1);
        for (int set = 0; set < 2; set++)
        {
            int bits = set == 0 ? m.IndexBits : m.SecondaryBits;
            if (bits == 0) continue;
            for (int p = 0; p < 16; p++)
            {
                bool anchor = set == 0 ? Enumerable.Range(0, m.Subsets).Any(s => Anchor(m.Subsets, f.Partition, s) == p) : p == 0;
                if (anchor)
                {
                    if (f.Indices[set, p] >> (bits - 1) != 0) return false;
                    w.Put(f.Indices[set, p], bits - 1);
                }
                else
                {
                    w.Put(f.Indices[set, p], bits);
                }
            }
        }
        w.Write(block);
        return true;
    }
}
