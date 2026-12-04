/* RAGEFORGE - BCPack Formats */

using System.Buffers.Binary;
using T = RageForge.Gta6.Ttpf.BcPackTables;

namespace RageForge.Gta6.Ttpf;

public static class BcPackFormats
{
    public const int CodecBc3 = 0x0C;
    public const int CodecBc4 = 0x10;
    public const int CodecBc5 = 0x14;
    public const int CodecBc6H = 0x18;
    public const int CodecBc7 = 0x1C;

    private static readonly byte[] Bc3Bits = [3, 3, 7, 5, 5, 5, 5, 4, 5, 4, 7, 7];
    private static readonly byte[] Bc4Bits = [7, 7, 7, 7, 5, 5, 5, 5, 5, 5, 5, 5];
    private static readonly byte[] Bc5Bits = [3, 3, 7, 7, 5, 5, 5, 5, 5, 5, 5, 5];
    private static readonly byte[] Bc6Bits = [3, 3, 7, 7, 7, 4, 4, 4, 5, 5, 5, 7, 7, 7, 7, 4];
    private static readonly byte[] Bc7Bits = [3, 3, 7, 7, 7, 7, 7, 6, 6, 4, 5, 7, 7, 7, 7, 4];

    public static int BlockSize(int codec) => codec is BcPack.CodecBc1 or CodecBc4 ? 8 : 16;

    public static bool Supported(int codec) => codec is BcPack.CodecBc1 or CodecBc3 or CodecBc4 or CodecBc5 or CodecBc6H or CodecBc7;

    public static byte[]? Decode(int codec, ReadOnlySpan<byte> data, int blocks) => DecodeCounted(codec, data, blocks)?.Blocks;

    public static (byte[] Blocks, int Unfitted)? DecodeCounted(int codec, ReadOnlySpan<byte> data, int blocks) => blocks <= 0 ? null : codec switch
    {
        BcPack.CodecBc1 => BcPack.DecodeBc1(data, blocks) is { } b ? (b, 0) : null,
        CodecBc3 => BcPack.DecodeLanes(data, Bc3Bits, 2 * blocks) is { } l ? AssembleBc3(l, blocks) : null,
        CodecBc4 => BcPack.DecodeLanes(data, Bc4Bits, blocks) is { } l ? AssembleBc4(l, blocks) : null,
        CodecBc5 => BcPack.DecodeLanes(data, Bc5Bits, 2 * blocks) is { } l ? AssembleBc5(l, blocks) : null,
        CodecBc6H => BcPack.DecodeLanes(data, Bc6Bits, 2 * blocks) is { } l ? Bc6.Assemble(l, blocks) : null,
        CodecBc7 => BcPack.DecodeLanes(data, Bc7Bits, 2 * blocks) is { } l ? Bc7.Assemble(l, blocks) : null,
        _ => null,
    };

    internal static bool Tainted(bool[] tainted, int i, int d, byte[] known) => d != 0 && (d <= i ? tainted[i - d] : known[Slot(i, d)] == 0);

    internal static int Unzigzag(int v) => (v & 1) != 0 ? -((v + 1) >> 1) : v >> 1;

    internal static int Slot(int block, int distance) => ((block - distance) % 256 + 256) % 256;

    public static int PairedDistance(ushort even, ushort odd)
    {
        int x = 0;
        for (int k = 0; k < 4; k++) x |= ((odd >> k) & 1) << (2 * k);
        for (int k = 0; k < 3; k++) x |= ((even >> (k + 1)) & 1) << (2 * k + 1);
        return (even & 1) != 0 ? 255 - x : x;
    }

    private static ulong PairIndices(ReadOnlySpan<byte> pairs, ushort[][] lanes, int first, int i)
    {
        ulong word = 0;
        for (int k = 0; k < 4; k++)
            for (int h = 0; h < 2; h++)
            {
                int s = lanes[first + k][2 * i + h] & 63, p = 2 * (2 * k + h);
                word |= (ulong)pairs[2 * s] << (3 * p) | (ulong)pairs[2 * s + 1] << (3 * (p + 1));
            }
        return word;
    }

    private static void PutBc4(Span<byte> b, byte e0, byte e1, ulong indices)
    {
        b[0] = e0;
        b[1] = e1;
        for (int k = 0; k < 6; k++) b[2 + k] = (byte)(indices >> (8 * k));
    }

    private static (byte[], int) AssembleBc3(ushort[][] l, int blocks)
    {
        var tainted = new bool[blocks];
        int unfitted = 0;
        var fields = new byte[blocks * 8];
        var output = new byte[blocks * 16];
        Span<byte> pred = stackalloc byte[8];
        ReadOnlySpan<int> widths = [5, 6, 5, 5, 6, 5];
        ReadOnlySpan<int> quadX = [0, 2, 0, 2];
        ReadOnlySpan<int> quadY = [0, 0, 2, 2];
        for (int i = 0; i < blocks; i++)
        {
            int e = 2 * i, o = e + 1;
            int d = PairedDistance(l[0][e], l[0][o]);
            unfitted += (tainted[i] = Tainted(tainted, i, d, T.Bc3PresetKnown)) ? 1 : 0;
            if (d == 0) { pred.Clear(); pred[6] = pred[7] = 128; }
            else if (d <= i) fields.AsSpan((i - d) * 8, 8).CopyTo(pred);
            else if (T.Bc3PresetKnown[Slot(i, d)] != 0) T.Bc3Preset.AsSpan(Slot(i, d) * 8, 8).CopyTo(pred);
            else pred.Clear();
            var f = fields.AsSpan(i * 8, 8);
            ReadOnlySpan<ushort> residual = [l[7][e], l[8][e], l[9][e], l[7][o], l[8][o], l[9][o]];
            for (int k = 0; k < 6; k++) f[k] = (byte)((pred[k] + Unzigzag(residual[k])) & ((1 << widths[k]) - 1));
            f[6] = (byte)(pred[6] + Unzigzag(l[2][e]));
            f[7] = (byte)(pred[7] + Unzigzag(l[2][o]));
            var b = output.AsSpan(i * 16, 16);
            PutBc4(b, f[6], f[7], PairIndices(T.Bc3AlphaPairs, l, 3, i));
            BinaryPrimitives.WriteUInt16LittleEndian(b[8..], (ushort)(f[0] << 11 | f[1] << 5 | f[2]));
            BinaryPrimitives.WriteUInt16LittleEndian(b[10..], (ushort)(f[3] << 11 | f[4] << 5 | f[5]));
            ReadOnlySpan<ushort> quads = [l[10][e], l[10][o], l[11][e], l[11][o]];
            uint word = 0;
            for (int q = 0; q < 4; q++)
            {
                var codes = T.Bc3ColourQuads.AsSpan((quads[q] & 0xFF) * 4, 4);
                for (int k = 0; k < 4; k++)
                    word |= (uint)(codes[k] & 3) << (2 * (4 * (quadY[q] + (k >> 1)) + quadX[q] + (k & 1)));
            }
            BinaryPrimitives.WriteUInt32LittleEndian(b[12..], word);
        }
        return (output, unfitted);
    }

    private static (byte[], int) AssembleBc4(ushort[][] l, int blocks)
    {
        var tainted = new bool[blocks];
        int unfitted = 0;
        var endpoints = new byte[blocks * 2];
        var output = new byte[blocks * 8];
        for (int i = 0; i < blocks; i++)
        {
            int d = ((Unzigzag(l[0][i]) % 256) + 256) % 256;
            byte p0, p1;
            unfitted += (tainted[i] = Tainted(tainted, i, d, T.Bc4PresetKnown)) ? 1 : 0;
            if (d == 0) p0 = p1 = 128;
            else if (d <= i) (p0, p1) = (endpoints[2 * (i - d)], endpoints[2 * (i - d) + 1]);
            else if (T.Bc4PresetKnown[Slot(i, d)] != 0) (p0, p1) = (T.Bc4Preset[2 * Slot(i, d)], T.Bc4Preset[2 * Slot(i, d) + 1]);
            else p0 = p1 = 0;
            byte e0 = (byte)(p0 + Unzigzag(l[2][i])), e1 = (byte)(p1 + Unzigzag(l[3][i]));
            endpoints[2 * i] = e0;
            endpoints[2 * i + 1] = e1;
            ulong word = 0;
            for (int k = 0; k < 8; k++)
            {
                int s = l[4 + k][i] & 63;
                word |= (ulong)T.Bc4Pairs[2 * s] << (6 * k) | (ulong)T.Bc4Pairs[2 * s + 1] << (6 * k + 3);
            }
            PutBc4(output.AsSpan(i * 8, 8), e0, e1, word);
        }
        return (output, unfitted);
    }

    private static (byte[], int) AssembleBc5(ushort[][] l, int blocks)
    {
        var tainted = new bool[blocks];
        int unfitted = 0;
        var endpoints = new byte[blocks * 4];
        var output = new byte[blocks * 16];
        Span<byte> pred = stackalloc byte[4];
        for (int i = 0; i < blocks; i++)
        {
            int e = 2 * i, o = e + 1;
            int d = PairedDistance(l[0][e], l[0][o]);
            unfitted += (tainted[i] = Tainted(tainted, i, d, T.Bc5PresetKnown)) ? 1 : 0;
            if (d == 0) pred.Fill(128);
            else if (d <= i) endpoints.AsSpan((i - d) * 4, 4).CopyTo(pred);
            else if (T.Bc5PresetKnown[Slot(i, d)] != 0) T.Bc5Preset.AsSpan(Slot(i, d) * 4, 4).CopyTo(pred);
            else pred.Clear();
            for (int ch = 0; ch < 2; ch++)
            {
                byte v0 = (byte)(pred[2 * ch] + Unzigzag(l[2 + ch][e])), v1 = (byte)(pred[2 * ch + 1] + Unzigzag(l[2 + ch][o]));
                endpoints[4 * i + 2 * ch] = v0;
                endpoints[4 * i + 2 * ch + 1] = v1;
                PutBc4(output.AsSpan(i * 16 + 8 * ch, 8), v0, v1, PairIndices(T.Bc5Pairs, l, 4 + 4 * ch, i));
            }
        }
        return (output, unfitted);
    }

    internal static int Interleave(int even, int odd, int bits)
    {
        int v = 0;
        for (int k = 0; k < bits; k++) v |= ((even >> k) & 1) << (2 * k) | ((odd >> k) & 1) << (2 * k + 1);
        return v;
    }

    internal static (int Left, int Right) IndexDeltas(int symbol, int bits, int row)
    {
        int a = 0, c = 0;
        for (int j = 0; j < bits; j++)
        {
            a |= ((symbol >> (2 * j)) & 1) << j;
            c |= ((symbol >> (2 * j + 1)) & 1) << j;
        }
        return row < 3 ? (c, a) : (a, c);
    }

    internal static int Wrap(int value, int bits) => value & ((1 << bits) - 1);

    internal struct BitWriter
    {
        private UInt128 _value;
        private int _count;

        public readonly int Count => _count;

        public void Put(uint x, int bits)
        {
            if (bits <= 0) return;
            _value |= (UInt128)(x & (uint)((1UL << bits) - 1)) << _count;
            _count += bits;
        }

        public readonly void Write(Span<byte> block)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(block, (ulong)_value);
            BinaryPrimitives.WriteUInt64LittleEndian(block[8..], (ulong)(_value >> 64));
        }
    }
}
