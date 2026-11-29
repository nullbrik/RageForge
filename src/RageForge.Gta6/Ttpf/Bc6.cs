/* RAGEFORGE - BCPack BC6H */

using static RageForge.Gta6.Ttpf.BcPackFormats;
using T = RageForge.Gta6.Ttpf.BcPackTables;

namespace RageForge.Gta6.Ttpf;

public static class Bc6
{
    private readonly record struct Mode(int Code, int EndpointBits, int DeltaR, int DeltaG, int DeltaB, bool Transformed, bool TwoRegions)
    {
        public int CodeBits => Code < 2 ? 2 : 5;
        public int Delta(int channel) => channel switch { 0 => DeltaR, 1 => DeltaG, _ => DeltaB };
    }

    private static readonly Mode[] Modes =
    [
        new(0, 10, 5, 5, 5, true, true),
        new(1, 7, 6, 6, 6, true, true),
        new(2, 11, 5, 4, 4, true, true),
        new(6, 11, 4, 5, 4, true, true),
        new(10, 11, 4, 4, 5, true, true),
        new(14, 9, 5, 5, 5, true, true),
        new(18, 8, 6, 5, 5, true, true),
        new(22, 8, 5, 6, 5, true, true),
        new(26, 8, 5, 5, 6, true, true),
        new(30, 6, 6, 6, 6, false, true),
        new(3, 10, 10, 10, 10, false, false),
        new(7, 11, 9, 9, 9, true, false),
        new(11, 12, 8, 8, 8, true, false),
        new(15, 16, 4, 4, 4, true, false),
    ];

    private static int ReverseHigh(int v, int bits)
    {
        if (bits <= 11) return v;
        int k = bits - 10, high = (v >> 10) & ((1 << k) - 1), r = 0;
        for (int j = 0; j < k; j++) r |= ((high >> j) & 1) << (k - 1 - j);
        return (v & 1023) | (r << 10);
    }

    public static (byte[], int) Assemble(ushort[][] l, int blocks)
    {
        var taintEp = new bool[blocks];
        var taintIx = new bool[blocks];
        int unfitted = 0;
        var endpoints = new ushort[blocks * 12];
        var indices = new byte[blocks * 16];
        var output = new byte[blocks * 16];
        var pe = new ushort[12];
        var pq = new byte[16];
        var fields = new ushort[12];
        var idx = new byte[16];
        for (int i = 0; i < blocks; i++)
        {
            int e = 2 * i, o = e + 1;
            int di = Interleave(l[1][e], l[1][o], 8);
            int de = (di + Unzigzag(Interleave(l[0][e], l[0][o], 8))) & 255;
            taintEp[i] = Tainted(taintEp, i, de, T.Bc6HistEndpointsKnown);
            taintIx[i] = Tainted(taintIx, i, di, T.Bc6HistIndicesKnown);
            if (de == 0) Array.Fill(pe, (ushort)0x8000);
            else if (de <= i) Array.Copy(endpoints, (i - de) * 12, pe, 0, 12);
            else if (T.Bc6HistEndpointsKnown[Slot(i, de)] != 0) Array.Copy(T.Bc6HistEndpoints, Slot(i, de) * 12, pe, 0, 12);
            else Array.Fill(pe, (ushort)0x8000);
            if (di == 0) Array.Fill(pq, (byte)8);
            else if (di <= i) Array.Copy(indices, (i - di) * 16, pq, 0, 16);
            else if (T.Bc6HistIndicesKnown[Slot(i, di)] != 0) Array.Copy(T.Bc6HistIndices, Slot(i, di) * 16, pq, 0, 16);
            else Array.Fill(pq, (byte)8);
            var st = endpoints.AsSpan(i * 12, 12);
            var q = indices.AsSpan(i * 16, 16);
            pe.CopyTo(st);
            pq.CopyTo(q);
            int mode = l[15][e];
            if (mode >= Modes.Length)
            {
                taintEp[i] = taintIx[i] = true;
                unfitted++;
                continue;
            }
            if (taintEp[i] || taintIx[i]) unfitted++;
            var m = Modes[mode];
            int partition = m.TwoRegions ? l[15][o] & 31 : 0;
            int b = m.EndpointBits;
            Array.Clear(fields);
            for (int ep = 0; ep < (m.TwoRegions ? 4 : 2); ep++)
                for (int c = 0; c < 3; c++)
                {
                    int w = ep == 0 || !m.Transformed ? b : m.Delta(c);
                    int raw = ep < 2 ? Interleave(l[2 + 3 * ep + c][e], l[2 + 3 * ep + c][o], 8) : l[8 + c][e + ep - 2];
                    int v = Wrap((pe[ep * 3 + c] >> (16 - w)) + Unzigzag(raw), w);
                    st[ep * 3 + c] = (ushort)(v << (16 - w));
                    fields[ep * 3 + c] = (ushort)(ep == 0 ? ReverseHigh(v, b) : v);
                }
            if (!m.TwoRegions)
            {
                for (int c = 0; c < 3; c++)
                {
                    st[6 + c] = m.Transformed ? (ushort)((ushort)((st[c] >> (16 - b)) << (16 - m.Delta(c))) ^ 0x8000) : st[c];
                    st[9 + c] = st[3 + c];
                }
            }
            int ib = m.TwoRegions ? 3 : 4;
            for (int k = 0; k < 4; k++)
                for (int h = 0; h < 2; h++)
                {
                    var (left, right) = IndexDeltas(l[11 + k][e + h], ib, k);
                    int p0 = 4 * k + 2 * h;
                    idx[p0] = (byte)Wrap((pq[p0] >> (4 - ib)) + Unzigzag(left), ib);
                    idx[p0 + 1] = (byte)Wrap((pq[p0 + 1] >> (4 - ib)) + Unzigzag(right), ib);
                    q[p0] = (byte)(idx[p0] << (4 - ib));
                    q[p0 + 1] = (byte)(idx[p0 + 1] << (4 - ib));
                }
            var writer = new BitWriter();
            writer.Put((uint)m.Code, m.CodeBits);
            var layout = T.Bc6Layouts[mode];
            for (int k = 0; k + 3 < layout.Length; k += 4)
                writer.Put((uint)(fields[layout[k + 2] * 3 + layout[k + 1]] >> layout[k + 3]), layout[k]);
            int anchor = 99;
            if (m.TwoRegions)
            {
                writer.Put((uint)partition, 5);
                anchor = T.Anchor2[partition];
            }
            for (int p = 0; p < 16; p++) writer.Put(idx[p], p == 0 || p == anchor ? ib - 1 : ib);
            writer.Write(output.AsSpan(i * 16, 16));
        }
        return (output, unfitted);
    }
}
