/* RAGEFORGE - Gfx10 Texture Layout */

using System.Numerics;

namespace RageForge.Gta6.Ttpf;

public enum Swizzle
{
    S4K,
    D64K,
}

public readonly struct MipPlace
{
    public uint Width { get; init; }
    public uint Height { get; init; }
    public ulong Offset { get; init; }
    public bool IsTail { get; init; }
    public uint TailX { get; init; }
    public uint TailY { get; init; }
}

public sealed class Gfx10Layout
{
    private const int AxisX = 0, AxisY = 1, AxisZ = 2;

    private readonly (int Axis, int Bit)[] _eq;
    private readonly uint _bpe;

    public uint BlockWidth { get; }
    public uint BlockHeight { get; }
    public uint BlockDepth { get; }
    public ulong BlockBytes { get; }
    public MipPlace[] Mips { get; }
    public uint Slices { get; private set; }
    public bool SliceMajor { get; private set; }
    public ulong SliceBytes { get; }
    public ulong Base { get; private set; }
    public ulong Total { get; private set; }

    public bool IsVolume => BlockDepth > 1;

    private Gfx10Layout((int Axis, int Bit)[] eq, uint bpe, uint bw, uint bh, uint bd, ulong bs, MipPlace[] mips, ulong sliceBytes, uint slices, ulong total)
    {
        _eq = eq;
        _bpe = bpe;
        BlockWidth = bw;
        BlockHeight = bh;
        BlockDepth = bd;
        BlockBytes = bs;
        Mips = mips;
        Slices = slices;
        SliceBytes = sliceBytes;
        Total = total;
    }

    private static (int Axis, int Bit)[]? Equation(Swizzle sw, uint bpe)
    {
        const int X = AxisX, Y = AxisY;
        return (sw, bpe) switch
        {
            (Swizzle.S4K, 16) => [(Y, 0), (Y, 1), (X, 0), (X, 1), (Y, 2), (X, 2), (Y, 3), (X, 3)],
            (Swizzle.S4K, 8) => [(X, 0), (Y, 0), (Y, 1), (X, 1), (X, 2), (Y, 2), (X, 3), (Y, 3), (X, 4)],
            (Swizzle.S4K, 4) => [(X, 0), (X, 1), (Y, 0), (Y, 1), (Y, 2), (X, 2), (Y, 3), (X, 3), (Y, 4), (X, 4)],
            (Swizzle.S4K, 2) => [(X, 0), (X, 1), (X, 2), (Y, 0), (Y, 1), (Y, 2), (X, 3), (Y, 3), (X, 4), (Y, 4), (X, 5)],
            (Swizzle.S4K, 1) => [(X, 0), (X, 1), (X, 2), (X, 3), (Y, 0), (Y, 1), (Y, 2), (Y, 3), (Y, 4), (X, 4), (Y, 5), (X, 5)],
            (Swizzle.D64K, 16) => [(X, 0), (Y, 0), (X, 1), (Y, 1), (Y, 2), (X, 2), (Y, 3), (X, 3), (Y, 4), (X, 4), (Y, 5), (X, 5)],
            (Swizzle.D64K, 8) => [(X, 0), (Y, 0), (X, 1), (X, 2), (Y, 1), (Y, 2), (X, 3), (Y, 3), (X, 4), (Y, 4), (X, 5), (Y, 5), (X, 6)],
            (Swizzle.D64K, 4) => [(X, 0), (X, 1), (Y, 0), (Y, 1), (X, 2), (Y, 2), (Y, 3), (X, 3), (Y, 4), (X, 4), (Y, 5), (X, 5), (Y, 6), (X, 6)],
            (Swizzle.D64K, 2) => [(X, 0), (X, 1), (X, 2), (Y, 0), (Y, 1), (Y, 2), (X, 3), (Y, 3), (X, 4), (Y, 4), (X, 5), (Y, 5), (X, 6), (Y, 6), (X, 7)],
            (Swizzle.D64K, 1) => [(X, 0), (X, 1), (X, 2), (Y, 1), (Y, 0), (Y, 2), (X, 3), (Y, 3), (Y, 4), (X, 4), (Y, 5), (X, 5), (Y, 6), (X, 6), (Y, 7), (X, 7)],
            _ => null,
        };
    }

    private static (int Axis, int Bit)[]? VolumeEquation(Swizzle sw, uint bpe)
    {
        const int X = AxisX, Y = AxisY, Z = AxisZ;
        return (sw, bpe) switch
        {
            (Swizzle.S4K, 16) => [(Z, 0), (Y, 0), (X, 0), (Z, 1), (Y, 1), (X, 1), (Z, 2), (Y, 2)],
            (Swizzle.S4K, 8) => [(X, 0), (Z, 0), (Y, 0), (X, 1), (Z, 1), (Y, 1), (X, 2), (Z, 2), (Y, 2)],
            (Swizzle.S4K, 4) => [(X, 0), (Y, 0), (Z, 0), (Y, 1), (X, 1), (Z, 1), (Y, 2), (X, 2), (Z, 2), (Y, 3)],
            (Swizzle.S4K, 2) => [(X, 0), (Z, 0), (Y, 0), (Z, 1), (Y, 1), (X, 1), (Z, 2), (Y, 2), (X, 2), (Z, 3), (Y, 3)],
            (Swizzle.S4K, 1) => [(X, 0), (X, 1), (Z, 0), (Y, 0), (Z, 1), (Y, 1), (X, 2), (Z, 2), (Y, 2), (X, 3), (Z, 3), (Y, 3)],
            _ => null,
        };
    }

    private static uint DivCeil(uint a, uint b) => (a + b - 1) / b;

    private static uint AxisBits((int Axis, int Bit)[] eq, int axis) => (uint)eq.Count(e => e.Axis == axis);

    public static Gfx10Layout? Create(Swizzle sw, uint w, uint h, uint mips, uint bpe) => Create(sw, w, h, 1, mips, bpe);

    public static Gfx10Layout? Create(Swizzle sw, uint w, uint h, uint blockDim, uint mips, uint bpe)
    {
        var eq = Equation(sw, bpe);
        if (eq is null)
            return null;

        uint bw = 1u << (int)AxisBits(eq, AxisX);
        uint bh = 1u << (int)AxisBits(eq, AxisY);
        ulong bs = (ulong)bw * bh * bpe;
        int log2 = BitOperations.Log2(bs);
        uint maxTail = log2 <= 11 ? (uint)(1 + (1 << (log2 - 9))) : (uint)(log2 - 4);
        uint tw = bw / 2, th = bh;
        uint nm = Math.Max(mips, 1);
        uint bd = Math.Max(blockDim, 1);

        var dims = new (uint W, uint H)[nm];
        for (int i = 0; i < nm; i++)
            dims[i] = (DivCeil(Math.Max(w >> i, 1), bd), DivCeil(Math.Max(h >> i, 1), bd));

        int first = (int)nm;
        if (nm > 1)
        {
            for (int i = 0; i < nm; i++)
            {
                if (dims[i].W <= tw && dims[i].H <= th && nm - (uint)i <= maxTail)
                {
                    first = i;
                    break;
                }
            }
        }

        var place = new MipPlace[nm];
        for (int i = 0; i < nm; i++)
            place[i] = new MipPlace { Width = dims[i].W, Height = dims[i].H };

        ulong off = first < nm ? bs : 0;
        for (int i = first - 1; i >= 0; i--)
        {
            var (mw, mh) = dims[i];
            place[i] = place[i] with { Offset = off };
            off += (ulong)(DivCeil(mw, bw) * bw) * (DivCeil(mh, bh) * bh) * bpe;
        }

        (uint X, uint Y) b256 = bpe switch
        {
            16 => (4u, 4u),
            8 => (8u, 4u),
            4 => (8u, 8u),
            2 => (16u, 8u),
            _ => (16u, 16u),
        };
        for (int k = first; k < nm; k++)
        {
            uint m = maxTail - 1 - (uint)(k - first);
            uint mo = m > 6 ? (16u << (int)m) : (m << 8);
            uint mx = 0, my = 0;
            for (int b = 0; b < 6; b++)
            {
                mx |= ((mo >> (9 + 2 * b)) & 1) << b;
                my |= ((mo >> (8 + 2 * b)) & 1) << b;
            }
            place[k] = place[k] with { Offset = 0, IsTail = true, TailX = mx * b256.X, TailY = my * b256.Y };
        }

        return new Gfx10Layout(eq, bpe, bw, bh, 1, bs, place, off, 1, off);
    }

    private static readonly ulong[] VolumeTailSlots = [2048, 768, 512, 256, 0];

    public static Gfx10Layout? CreateVolume(Swizzle sw, uint w, uint h, uint depth, uint mips, uint bpe)
    {
        var eq = VolumeEquation(sw, bpe);
        if (eq is null)
            return null;

        uint bw = 1u << (int)AxisBits(eq, AxisX);
        uint bh = 1u << (int)AxisBits(eq, AxisY);
        uint bd = 1u << (int)AxisBits(eq, AxisZ);
        ulong bs = (ulong)bw * bh * bd * bpe;
        int nm = (int)Math.Max(mips, 1);
        uint d = Math.Max(depth, 1);
        if (nm > 1 && bpe != 1 && bpe != 16)
            return null;

        var dims = new (uint W, uint H)[nm];
        for (int i = 0; i < nm; i++)
            dims[i] = (Math.Max(w >> i, 1), Math.Max(h >> i, 1));

        int first = nm;
        if (nm > 1)
            first = Array.FindIndex(dims, p => p.W <= bw && p.H <= bh / 2) is var f and >= 0 ? f : nm;
        if (nm - first > VolumeTailSlots.Length)
            return null;

        var place = new MipPlace[nm];
        for (int i = 0; i < nm; i++)
            place[i] = new MipPlace { Width = dims[i].W, Height = dims[i].H };

        ulong off = first < nm ? bs : 0;
        for (int i = first - 1; i >= 0; i--)
        {
            place[i] = place[i] with { Offset = off };
            off += DivCeil(dims[i].W, bw) * (ulong)DivCeil(dims[i].H, bh) * bs;
        }

        for (int k = first; k < nm; k++)
        {
            ulong e = VolumeTailSlots[k - first] / bpe;
            var c = new uint[3];
            for (int bit = 0; bit < eq.Length; bit++)
                c[eq[bit].Axis] |= (uint)((e >> bit) & 1) << eq[bit].Bit;
            if (c[AxisZ] != 0)
                return null;
            place[k] = place[k] with { Offset = 0, IsTail = true, TailX = c[AxisX], TailY = c[AxisY] };
        }

        return new Gfx10Layout(eq, bpe, bw, bh, bd, bs, place, off, d, off * DivCeil(d, bd));
    }

    public Gfx10Layout WithSlices(uint n)
    {
        if (IsVolume)
            return this;
        n = Math.Max(n, 1);
        Total = SliceBytes * n;
        Slices = n;
        return this;
    }

    public Gfx10Layout? WithCubeCopies(uint slices, uint copies, ulong? baseOverride)
    {
        if (IsVolume)
            return null;
        int first = Array.FindIndex(Mips, p => p.IsTail);
        bool tail = first >= 0;
        if (first < 0)
            first = Mips.Length;
        int units = first + (tail ? 1 : 0);
        int n = (int)copies;
        if (n == 0 || n > units)
            return null;

        ulong Chain(int j)
        {
            if (tail && j == 0)
                return BlockBytes;
            int m = first - (j + 1 - (tail ? 1 : 0));
            return Mips[m].Offset + LevelBytes(m);
        }

        ulong s = Math.Max(slices, 1);
        ulong Pad(ulong b) => b > (128ul << 10) ? ((b + (64ul << 10) - 1) / (64ul << 10)) * (64ul << 10) : b;

        ulong computedBase = 0;
        if (baseOverride is null)
            for (int c = 0; c < n - 1; c++)
                computedBase += Pad(s * Chain(units - n + c));

        Slices = Math.Max(slices, 1);
        SliceMajor = true;
        Base = baseOverride ?? computedBase;
        Total = Base + s * SliceBytes;
        return this;
    }

    public uint SlicesAt(int m) => IsVolume ? Math.Max(Slices >> m, 1) : Slices;

    private ulong LevelBytes(int m)
    {
        var p = Mips[m];
        if (p.IsTail)
            return BlockBytes;
        if (IsVolume)
            return DivCeil(p.Width, BlockWidth) * (ulong)DivCeil(p.Height, BlockHeight) * BlockBytes;
        return (ulong)(DivCeil(p.Width, BlockWidth) * BlockWidth) * (DivCeil(p.Height, BlockHeight) * BlockHeight) * _bpe;
    }

    private ulong LevelStart(int m, uint s)
    {
        if (IsVolume)
            return (s / BlockDepth) * SliceBytes + Mips[m].Offset;
        if (SliceMajor)
        {
            ulong off = Mips[m].IsTail ? 0 : Mips[m].Offset;
            return Base + (ulong)s * SliceBytes + off;
        }
        ulong b = Mips[m].IsTail ? 0 : Mips[m].Offset * Slices;
        return b + (ulong)s * LevelBytes(m);
    }

    private ulong InBlock(uint x, uint y, uint z)
    {
        ulong a = 0;
        for (int k = 0; k < _eq.Length; k++)
        {
            var (axis, bit) = _eq[k];
            uint v = axis switch { AxisX => x, AxisY => y, _ => z };
            a |= (ulong)((v >> bit) & 1) << k;
        }
        return a;
    }

    public (ulong Start, ulong End) MipSpan(int m)
    {
        ulong a = LevelStart(m, 0);
        return (a, a + LevelBytes(m));
    }

    public ulong Addr(int m, uint s, uint x, uint y)
    {
        var p = Mips[m];
        ulong baseAddr = LevelStart(m, s);
        uint z = IsVolume ? s % BlockDepth : 0;
        if (p.IsTail)
            return baseAddr + InBlock(x + p.TailX, y + p.TailY, z) * _bpe;

        ulong pitch = DivCeil(p.Width, BlockWidth);
        ulong blk = (ulong)(y / BlockHeight) * pitch + x / BlockWidth;
        return baseAddr + blk * BlockBytes + InBlock(x % BlockWidth, y % BlockHeight, z) * _bpe;
    }

    private ulong AxisPart(int axis, uint v)
    {
        ulong a = 0;
        for (int k = 0; k < _eq.Length; k++)
        {
            var (ax, bit) = _eq[k];
            bool match = axis == AxisZ ? ax != AxisX && ax != AxisY : ax == axis;
            if (match)
                a |= (ulong)((v >> bit) & 1) << k;
        }
        return a;
    }

    public byte[] UntileSlice(ReadOnlySpan<byte> src, int m, uint slice)
    {
        var p = Mips[m];
        int b = (int)_bpe;
        var outBuf = new byte[(int)(p.Width * p.Height) * b];
        ulong baseAddr = LevelStart(m, slice);
        uint z = IsVolume ? slice % BlockDepth : 0;
        ulong origin = baseAddr + AxisPart(AxisZ, z) * _bpe;
        var xs = new ulong[p.Width];
        var ys = new ulong[p.Height];
        if (p.IsTail)
        {
            for (uint x = 0; x < p.Width; x++)
                xs[x] = AxisPart(AxisX, x + p.TailX) * _bpe;
            for (uint y = 0; y < p.Height; y++)
                ys[y] = AxisPart(AxisY, y + p.TailY) * _bpe;
        }
        else
        {
            ulong pitch = DivCeil(p.Width, BlockWidth);
            for (uint x = 0; x < p.Width; x++)
                xs[x] = (x / BlockWidth) * BlockBytes + AxisPart(AxisX, x % BlockWidth) * _bpe;
            for (uint y = 0; y < p.Height; y++)
                ys[y] = (ulong)(y / BlockHeight) * pitch * BlockBytes + AxisPart(AxisY, y % BlockHeight) * _bpe;
        }
        ulong length = (ulong)src.Length;
        for (uint y = 0; y < p.Height; y++)
        {
            ulong row = origin + ys[y];
            for (uint x = 0; x < p.Width; x++)
            {
                ulong s = row + xs[x];
                if (s + (ulong)b <= length)
                {
                    int d = (int)(y * p.Width + x) * b;
                    src.Slice((int)s, b).CopyTo(outBuf.AsSpan(d, b));
                }
            }
        }
        return outBuf;
    }
}
