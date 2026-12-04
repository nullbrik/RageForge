/* RAGEFORGE - Face Solvers */

using System.Buffers.Binary;
using System.Numerics;

namespace RageForge.Gta6.Peds;

public sealed record SchemeInput(uint Hash, uint Track, ushort[] Slots);

public sealed record SchemeAuxInput(uint Hash, uint Track, ushort Slot, byte Kind);

public sealed record SchemeBoneChannel(uint Hash, uint Track, byte Mask, ushort?[] Slots);

public sealed record ComputeScheme(
    uint Id,
    IReadOnlyList<SchemeInput> FacialInputs,
    IReadOnlyList<SchemeBoneChannel> BoneInputs,
    IReadOnlyList<SchemeAuxInput> AuxInputs,
    IReadOnlyList<SchemeBoneChannel> BoneOutputs,
    int TotalInputs)
{
    public const uint ResourceType = 99;

    private static uint U32(ReadOnlySpan<byte> b, int o) => o >= 0 && o + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b[o..]) : 0;
    private static ulong U64(ReadOnlySpan<byte> b, int o) => o >= 0 && o + 8 <= b.Length ? BinaryPrimitives.ReadUInt64LittleEndian(b[o..]) : 0;
    private static ushort U16(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt16LittleEndian(b[o..]);

    public static int? Pointer(ulong v) => v >> 28 == 5 ? (int)(v & 0x0fff_ffff) : null;

    public float[] Pack(IReadOnlyDictionary<uint, Vector2> controls, int length)
    {
        var buf = new float[Math.Max(length, TotalInputs)];
        foreach (var input in FacialInputs)
        {
            if (input.Track != FacialControls.FacialTranslation || !controls.TryGetValue(input.Hash, out var v)) continue;
            for (int c = 0; c < input.Slots.Length && c < 2; c++)
                if (input.Slots[c] < buf.Length) buf[input.Slots[c]] = c == 0 ? v.X : v.Y;
        }
        return buf;
    }

    public IEnumerable<uint> FacialControlHashes => FacialInputs.Where(i => i.Track == FacialControls.FacialTranslation).Select(i => i.Hash);

    private static (List<SchemeBoneChannel> Channels, int Max)? Bones(ReadOnlySpan<byte> sys, int at)
    {
        int n = (int)U32(sys, at);
        if (n == 0) return ([], 0);
        int nf = (int)U32(sys, at + 0x10), no = (int)U32(sys, at + 0x20), nd = (int)U32(sys, at + 0x30);
        if (no != n || nd != n) return null;
        if (Pointer(U64(sys, at + 0x08)) is not { } pk || Pointer(U64(sys, at + 0x18)) is not { } pi
            || Pointer(U64(sys, at + 0x28)) is not { } po || Pointer(U64(sys, at + 0x38)) is not { } pd) return null;
        if (pk + 8L * n > sys.Length || pi + 2L * nf > sys.Length || po + 2L * n > sys.Length || pd + (long)n > sys.Length) return null;
        var list = new List<SchemeBoneChannel>(n);
        int max = 0;
        for (int i = 0; i < n; i++)
        {
            int off = U16(sys, po + 2 * i), c = 0;
            byte mask = sys[pd + i];
            var slots = new ushort?[3];
            for (int ax = 0; ax < 3; ax++)
            {
                if ((mask & (1 << ax)) == 0) continue;
                if (off + c >= nf) return null;
                ushort s = U16(sys, pi + 2 * (off + c));
                max = Math.Max(max, s + 1);
                slots[ax] = s;
                c++;
            }
            list.Add(new SchemeBoneChannel(U32(sys, pk + 8 * i), U32(sys, pk + 8 * i + 4), mask, slots));
        }
        return (list, max);
    }

    public static ComputeScheme? Parse(ReadOnlySpan<byte> sys)
    {
        if (sys.Length < 0x1c0 || U64(sys, 0) != 0 || Pointer(U64(sys, 0x08)) is not { } tail || tail >= sys.Length) return null;
        uint id = U32(sys, 0x10);
        if (id == 0 || U32(sys, 0x14) != id) return null;
        int nCtrl = (int)U32(sys, 0x18), cap = (int)U32(sys, 0x1c), nFloats = (int)U32(sys, 0x28), nDims = (int)U32(sys, 0x38);
        if (nCtrl == 0 || nCtrl != cap || nDims != nCtrl) return null;
        if (Pointer(U64(sys, 0x20)) is not { } pKeys || Pointer(U64(sys, 0x30)) is not { } pIdx || Pointer(U64(sys, 0x40)) is not { } pDims) return null;
        if (pKeys + 8L * nCtrl > sys.Length || pIdx + 2L * nFloats > sys.Length || pDims + (long)nCtrl > sys.Length) return null;
        var facial = new List<SchemeInput>(nCtrl);
        int k = 0, maxSlot = 0;
        bool facialTrack = false;
        for (int i = 0; i < nCtrl; i++)
        {
            uint hash = U32(sys, pKeys + 8 * i), track = U32(sys, pKeys + 8 * i + 4);
            facialTrack |= track == FacialControls.FacialTranslation || track == FacialControls.FacialRotation;
            int dim = sys[pDims + i];
            if (dim == 0 || k + dim > nFloats) return null;
            var slots = new ushort[dim];
            for (int c = 0; c < dim; c++)
            {
                slots[c] = U16(sys, pIdx + 2 * (k + c));
                maxSlot = Math.Max(maxSlot, slots[c] + 1);
            }
            k += dim;
            facial.Add(new SchemeInput(hash, track, slots));
        }
        if (!facialTrack || k != nFloats) return null;
        var (boneIn, boneInMax) = Bones(sys, 0x58) ?? ([], 0);
        var (boneOut, _) = Bones(sys, 0x128) ?? ([], 0);
        var aux = new List<SchemeAuxInput>();
        int auxMax = 0;
        int nAux = (int)U32(sys, 0x98), nSlots = (int)U32(sys, 0xa8), nKinds = (int)U32(sys, 0xb8);
        if (nAux > 0 && nAux == nSlots && Pointer(U64(sys, 0xa0)) is { } ak && Pointer(U64(sys, 0xb0)) is { } ai && ak + 8L * nAux <= sys.Length && ai + 2L * nAux <= sys.Length)
        {
            var ad = Pointer(U64(sys, 0xc0));
            for (int i = 0; i < nAux; i++)
            {
                ushort slot = U16(sys, ai + 2 * i);
                byte kind = ad is { } p && i < nKinds && p + i < sys.Length ? sys[p + i] : (byte)0;
                auxMax = Math.Max(auxMax, slot + 1);
                aux.Add(new SchemeAuxInput(U32(sys, ak + 8 * i), U32(sys, ak + 8 * i + 4), slot, kind));
            }
        }
        int total = Math.Max(Math.Max(maxSlot, nFloats), Math.Max(boneInMax, auxMax));
        foreach (int off in new[] { 0x68, 0xa8, 0xd8 })
        {
            int count = (int)U32(sys, off);
            if (count <= 0 || Pointer(U64(sys, off + 8)) is not { } p || p + 2L * count > sys.Length) continue;
            for (int i = 0; i < count; i++) total = Math.Max(total, U16(sys, p + 2 * i) + 1);
        }
        return new ComputeScheme(id, facial, boneIn, aux, boneOut, total);
    }
}

public sealed class FaceFormula
{
    public const byte Opcode = 0x4e;
    public const byte ClampOpcode = 0x0c;

    private readonly record struct Step(byte Op, ushort Dst, ushort A, ushort B);

    public ulong Id { get; }
    public int Inputs { get; }
    public int Outputs { get; }
    private readonly int _constBase;
    private readonly float[] _consts;
    private readonly int _scratch;
    private readonly (float Lo, float Hi)? _clamp;
    private readonly Step[] _steps;

    private FaceFormula(ulong id, int inputs, int outputs, int constBase, float[] consts, int scratch, (float, float)? clamp, Step[] steps)
    {
        Id = id;
        Inputs = inputs;
        Outputs = outputs;
        _constBase = constBase;
        _consts = consts;
        _scratch = scratch;
        _clamp = clamp;
        _steps = steps;
    }

    public static int? Arity(byte op) => op switch
    {
        0 or 1 => 0,
        2 or 3 or 4 or 5 or 6 or 9 or 10 => 2,
        7 or 8 or 11 or 12 or 13 or 14 => 1,
        _ => null,
    };

    private static uint U32(ReadOnlySpan<byte> b, int o) => o >= 0 && o + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b[o..]) : 0;
    private static ulong U64(ReadOnlySpan<byte> b, int o) => o >= 0 && o + 8 <= b.Length ? BinaryPrimitives.ReadUInt64LittleEndian(b[o..]) : 0;

    public static bool IsFormula(ReadOnlySpan<byte> sys) =>
        sys.Length >= 0x78 && U64(sys, 0x18) == FaceGraphs.FirstRecordPointer && (byte)U32(sys, 0x60) == Opcode;

    public static FaceFormula? Parse(ReadOnlySpan<byte> sys, ReadOnlySpan<byte> constants)
    {
        if (!IsFormula(sys)) return null;
        int end = (int)Math.Min(0x60L + U32(sys, 0x10), sys.Length);
        if (end < 0x78) return null;
        ulong id = U64(sys, 0x48);
        int f16Off = FaceGraphs.ConstantOffset(U32(sys, 0x6c)), progOff = FaceGraphs.ConstantOffset(U32(sys, 0x70));
        (float, float)? clamp = end >= 0x90 && (byte)U32(sys, 0x78) == ClampOpcode
            ? (BitConverter.UInt32BitsToSingle(U32(sys, 0x88)), BitConverter.UInt32BitsToSingle(U32(sys, 0x8c))) : null;
        if (progOff < 0 || progOff + 8 > constants.Length) return null;
        var prog = constants[progOff..].ToArray();
        int words = prog.Length / 2;
        ushort W(int i) => i >= 0 && i < words ? BinaryPrimitives.ReadUInt16LittleEndian(prog.AsSpan(2 * i)) : throw new InvalidDataException("Formula program truncated.");
        int nIn = W(0), nConst = W(1), nLanes = W(2), nPasses = W(3);
        if (nLanes == 0 || f16Off < 0 || f16Off + 2L * nConst > constants.Length || words < 8 + nLanes) return null;
        var consts = new float[nConst];
        for (int i = 0; i < nConst; i++) consts[i] = (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(constants[(f16Off + 2 * i)..]));
        int constBase = (nIn + 3) & ~3;
        try
        {
            var cursors = new int[nLanes];
            var waves = new int[nLanes];
            for (int w = 0; w < nLanes; w++)
            {
                int o = W(8 + w);
                waves[w] = W(o);
                cursors[w] = o + 1;
            }
            ushort Rd(int i) => (ushort)((W(i) >> 8) | ((W(i + 1) & 0xff) << 8));
            var steps = new List<Step>();
            int maxOut = 0, maxScratch = constBase + nConst;
            for (int pass = 0; pass < nPasses; pass++)
                for (int w = 0; w < nLanes; w++)
                {
                    if (pass >= waves[w]) continue;
                    int at = cursors[w];
                    int n = W(at++);
                    for (int s = 0; s < n; s++)
                    {
                        at = (at + 7) & ~7;
                        ushort u0 = W(at), u1 = W(at + 1), u2 = W(at + 2);
                        byte op = (byte)u0;
                        int dst = (u0 >> 8) | ((u1 & 0xff) << 8);
                        int cnt = (u1 >> 8) | ((u2 & 0xff) << 8);
                        if (Arity(op) is not { } ar) return null;
                        int bas = at | 2;
                        if (op == 2)
                            for (int lane = 0; lane < cnt; lane++)
                            {
                                ushort o = Rd(bas + 2 * lane), src = Rd(bas + 2 * lane + 1);
                                maxOut = Math.Max(maxOut, o + 1);
                                maxScratch = Math.Max(maxScratch, src + 1);
                                steps.Add(new Step(2, o, src, 0));
                            }
                        else if (op > 2)
                            for (int lane = 0; lane < cnt; lane++)
                            {
                                int d = dst + 4 * lane;
                                if (d > ushort.MaxValue) return null;
                                ushort a = ar == 1 ? Rd(bas + lane) : Rd(bas + 2 * lane), b = ar == 1 ? (ushort)0 : Rd(bas + 2 * lane + 1);
                                maxScratch = Math.Max(maxScratch, Math.Max(Math.Max(a, b) + 1, d + 4));
                                steps.Add(new Step(op, (ushort)d, a, b));
                            }
                        at = (at | 3) + ar * cnt;
                    }
                    cursors[w] = at;
                }
            return new FaceFormula(id, nIn, maxOut, constBase, consts, maxScratch, clamp, [.. steps]);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    public float[] Evaluate(ReadOnlySpan<float> inputs)
    {
        var s = new float[_scratch];
        int n = Math.Min(Math.Min(inputs.Length, Inputs), s.Length);
        inputs[..n].CopyTo(s);
        for (int i = 0; i < _consts.Length && _constBase + i < s.Length; i++) s[_constBase + i] = _consts[i];
        var outs = new float[Outputs];
        float At(int i) => i < s.Length ? s[i] : 0;
        foreach (var st in _steps)
        {
            if (st.Op == 2)
            {
                if (st.Dst < outs.Length) outs[st.Dst] = At(st.A);
                continue;
            }
            float a = At(st.A), b = At(st.B);
            float r = st.Op switch
            {
                3 => a + b,
                4 => a - b,
                5 => a * b,
                6 => b != 0 ? a / b : 0,
                7 => MathF.Abs(a),
                8 => -a,
                9 => MathF.Min(a, b),
                10 => MathF.Max(a, b),
                11 => MathF.Sin(a),
                12 => MathF.Cos(a),
                13 => MathF.Tan(a),
                14 => MathF.Sqrt(MathF.Max(a, 0)),
                _ => 0,
            };
            for (int k = st.Dst; k < st.Dst + 4 && k < s.Length; k++) s[k] = r;
        }
        for (int i = 0; i < outs.Length; i++)
            outs[i] = !float.IsFinite(outs[i]) ? 0 : _clamp is { } c ? Math.Clamp(outs[i], c.Lo, c.Hi) : outs[i];
        return outs;
    }

    public List<int>[] Dependencies()
    {
        var deps = new List<int>[_scratch];
        for (int i = 0; i < deps.Length; i++) deps[i] = i < Inputs ? [i] : [];
        var outs = new List<int>[Outputs];
        for (int i = 0; i < outs.Length; i++) outs[i] = [];
        List<int> At(int i) => i < deps.Length ? deps[i] : [];
        foreach (var st in _steps)
        {
            if (st.Op == 2)
            {
                if (st.Dst < outs.Length) outs[st.Dst] = [.. At(st.A)];
                continue;
            }
            List<int> merged = Arity(st.Op) == 1 ? [.. At(st.A)] : [.. At(st.A).Union(At(st.B)).Order()];
            for (int k = st.Dst; k < st.Dst + 4 && k < deps.Length; k++) deps[k] = merged;
        }
        return outs;
    }
}

public sealed class FaceMlp
{
    public const byte FirstOpcode = 0x2e;

    private enum Space : byte { Input, Constant, Work, Output }

    private readonly record struct Loc(Space Space, int Offset);

    private sealed record Op(byte Code, Loc Dst, Loc A, Loc B, int N0, int N1, int N2, uint[]? Indices);

    public ulong Id { get; }
    public int Inputs { get; }
    public int Vertices { get; }
    private readonly int _work;
    private readonly float[] _consts;
    private readonly Op[] _ops;

    private FaceMlp(ulong id, int inputs, int vertices, int work, float[] consts, Op[] ops)
    {
        Id = id;
        Inputs = inputs;
        Vertices = vertices;
        _work = work;
        _consts = consts;
        _ops = ops;
    }

    public static int? RecordLength(byte op) => op switch
    {
        0x0a => 4,
        0x11 or 0x13 => 5,
        0x19 => 15,
        0x2e => 24,
        0x35 => 12,
        0x3c => 25,
        0x3d => 20,
        _ => null,
    };

    private static Loc? Locate(uint handle)
    {
        int bytes = (int)(handle >> 3);
        if ((bytes & 1) != 0) return null;
        Space? s = (handle & 7) switch { 0 => Space.Input, 2 => Space.Constant, 3 => Space.Work, 5 => Space.Output, _ => null };
        return s is { } sp ? new Loc(sp, bytes / 2) : null;
    }

    private static uint U32(ReadOnlySpan<byte> b, int o) => o >= 0 && o + 4 <= b.Length ? BinaryPrimitives.ReadUInt32LittleEndian(b[o..]) : 0;
    private static ulong U64(ReadOnlySpan<byte> b, int o) => o >= 0 && o + 8 <= b.Length ? BinaryPrimitives.ReadUInt64LittleEndian(b[o..]) : 0;

    public static bool IsMlp(ReadOnlySpan<byte> sys) =>
        sys.Length >= 0xc0 && U64(sys, 0x18) == FaceGraphs.FirstRecordPointer && (byte)U32(sys, 0x60) == FirstOpcode;

    public static FaceMlp? Parse(ReadOnlySpan<byte> sys, ReadOnlySpan<byte> constants)
    {
        if (!IsMlp(sys)) return null;
        int end = (int)Math.Min(0x60L + U32(sys, 0x10), sys.Length);
        if (end < 0xc0) return null;
        ulong id = U64(sys, 0x48);
        int workBytes = (int)U32(sys, 0x34), inBytes = (int)U32(sys, 0x38), outBytes = (int)U32(sys, 0x40);
        if (inBytes <= 0 || inBytes % 2 != 0 || outBytes <= 0 || outBytes % 6 != 0) return null;
        int inputs = inBytes / 2, outputs = outBytes / 2, constLen = constants.Length / 2;
        byte[] cb = constants.ToArray();
        var records = new List<uint[]>();
        for (int o = 0x60; o + 4 <= end;)
        {
            byte op = (byte)U32(sys, o);
            if (op == 0) break;
            if (RecordLength(op) is not { } len || o + 4 * len > end) return null;
            var w = new uint[len];
            for (int k = 0; k < len; k++) w[k] = U32(sys, o + 4 * k);
            records.Add(w);
            o += 4 * len;
        }
        if (records.Count == 0) return null;
        long work = workBytes / 2;
        bool Bump(uint handle, long count)
        {
            if (Locate(handle) is not { } l) return false;
            if (l.Space == Space.Work) work = Math.Max(work, l.Offset + count);
            return true;
        }
        foreach (var w in records)
        {
            bool ok = (byte)w[0] switch
            {
                0x0a => Bump(w[1], w[3]) && Bump(w[2], w[3]),
                0x11 or 0x13 => Bump(w[1], w[4]) && Bump(w[2], w[4]) && Bump(w[3], w[4]),
                0x19 => Bump(w[1], (long)(w[13] >> 16) * w[14]) && Bump(w[2], (long)(w[13] >> 16) * w[14]) && Bump(w[3], w[14]),
                0x2e => Bump(w[1], (long)w[4] * w[6]) && Bump(w[2], (long)w[4] * w[5]) && Bump(w[3], (long)w[5] * w[6]),
                0x35 => Bump(w[1], (long)(w[10] + w[11]) * w[9]) && Bump(w[6], (long)w[10] * w[9]) && Bump(w[7], (long)w[11] * w[9]),
                0x3c => Bump(w[1], (long)w[11] * w[24]) && Bump(w[2], (long)w[5] * w[24]),
                0x3d => Bump(w[1], (long)w[6] * w[7]) && Bump(w[2], (long)w[6] * w[7]) && Bump(w[4], w[18]),
                _ => false,
            };
            if (!ok) return null;
        }
        if (work > 4 << 20) return null;
        int workLen = (int)work;
        bool Read(Loc l, long n) => l.Offset + n <= l.Space switch { Space.Input => inputs, Space.Constant => constLen, Space.Work => workLen, _ => outputs };
        bool Write(Loc l, long n) => l.Space is Space.Work or Space.Output && Read(l, n);
        uint[]? Indices(uint handle, long count)
        {
            if ((handle & 7) != 2) return null;
            long off = handle >> 3;
            if (count < 0 || off + 4 * count > cb.Length) return null;
            var r = new uint[count];
            for (int i = 0; i < count; i++) r[i] = BinaryPrimitives.ReadUInt32LittleEndian(cb.AsSpan((int)(off + 4 * i)));
            return r;
        }
        var ops = new List<Op>(records.Count);
        foreach (var w in records)
        {
            byte code = (byte)w[0];
            Loc L(int i) => Locate(w[i])!.Value;
            switch (code)
            {
                case 0x0a:
                {
                    int n = (int)w[3];
                    if (!Write(L(1), n) || !Read(L(2), n)) return null;
                    ops.Add(new Op(code, L(1), L(2), default, n, 0, 0, null));
                    break;
                }
                case 0x11 or 0x13:
                {
                    int n = (int)w[4];
                    if (!Write(L(1), n) || !Read(L(2), n) || !Read(L(3), n)) return null;
                    ops.Add(new Op(code, L(1), L(2), L(3), n, 0, 0, null));
                    break;
                }
                case 0x19:
                {
                    int rows = (int)(w[13] >> 16), cols = (int)w[14];
                    long tot = (long)rows * cols;
                    if (tot == 0 || !Write(L(1), tot) || !Read(L(2), tot) || !Read(L(3), cols)) return null;
                    ops.Add(new Op(code, L(1), L(2), L(3), rows, cols, 0, null));
                    break;
                }
                case 0x2e:
                {
                    int m = (int)w[4], k = (int)w[5], n = (int)w[6];
                    if (m == 0 || k == 0 || n == 0 || !Write(L(1), (long)m * n) || !Read(L(2), (long)m * k) || !Read(L(3), (long)k * n)) return null;
                    ops.Add(new Op(code, L(1), L(2), L(3), m, k, n, null));
                    break;
                }
                case 0x35:
                {
                    long ae = (long)w[10] * w[9], be = (long)w[11] * w[9];
                    if (!Write(L(1), ae + be) || !Read(L(6), ae) || !Read(L(7), be)) return null;
                    ops.Add(new Op(code, L(1), L(6), L(7), (int)ae, (int)be, 0, null));
                    break;
                }
                case 0x3c:
                {
                    int srcRows = (int)w[5], dstRows = (int)w[11], rowW = (int)w[24];
                    if (rowW == 0 || Indices(w[3], dstRows) is not { } idx || idx.Any(i => i >= srcRows)) return null;
                    if (!Write(L(1), (long)dstRows * rowW) || !Read(L(2), (long)srcRows * rowW)) return null;
                    ops.Add(new Op(code, L(1), L(2), default, rowW, 0, 0, idx));
                    break;
                }
                case 0x3d:
                {
                    int dstRows = (int)w[6], rowW = (int)w[7], total = (int)w[18];
                    if (rowW == 0 || total % rowW != 0 || Indices(w[3], total) is not { } idx || idx.Any(i => i >= dstRows)) return null;
                    long de = (long)dstRows * rowW;
                    if (!Write(L(1), de) || !Read(L(2), de) || !Read(L(4), total)) return null;
                    ops.Add(new Op(code, L(1), L(2), L(4), dstRows, rowW, total, idx));
                    break;
                }
                default:
                    return null;
            }
        }
        var consts = new float[constLen];
        for (int i = 0; i < constLen; i++) consts[i] = (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(constants[(2 * i)..]));
        return new FaceMlp(id, inputs, outputs / 3, workLen, consts, [.. ops]);
    }

    public Vector3[] Evaluate(ReadOnlySpan<float> inputs)
    {
        var inp = new float[Inputs];
        inputs[..Math.Min(inputs.Length, Inputs)].CopyTo(inp);
        var work = new float[_work];
        var outs = new float[Vertices * 3];
        ReadOnlySpan<float> R(Loc l, int n) => l.Space switch
        {
            Space.Input => inp.AsSpan(l.Offset, n),
            Space.Constant => _consts.AsSpan(l.Offset, n),
            Space.Work => work.AsSpan(l.Offset, n),
            _ => outs.AsSpan(l.Offset, n),
        };
        void Put(Loc l, float[] v) => v.CopyTo(l.Space == Space.Work ? work.AsSpan(l.Offset) : outs.AsSpan(l.Offset));
        foreach (var op in _ops)
        {
            float[] t;
            switch (op.Code)
            {
                case 0x0a:
                {
                    var s = R(op.A, op.N0);
                    t = new float[op.N0];
                    for (int i = 0; i < t.Length; i++) t[i] = s[i] / (1 + MathF.Exp(-Math.Clamp(s[i], -20f, 20f)));
                    break;
                }
                case 0x11 or 0x13:
                {
                    var a = R(op.A, op.N0);
                    var b = R(op.B, op.N0);
                    t = new float[op.N0];
                    for (int i = 0; i < t.Length; i++) t[i] = op.Code == 0x11 ? a[i] + b[i] : a[i] * b[i];
                    break;
                }
                case 0x19:
                {
                    int rows = op.N0, cols = op.N1;
                    var a = R(op.A, rows * cols);
                    var b = R(op.B, cols);
                    t = new float[rows * cols];
                    for (int r = 0; r < rows; r++)
                        for (int c = 0; c < cols; c++) t[r * cols + c] = a[r * cols + c] + b[c];
                    break;
                }
                case 0x2e:
                {
                    int m = op.N0, k = op.N1, n = op.N2;
                    var a = R(op.A, m * k);
                    var b = R(op.B, k * n);
                    t = new float[m * n];
                    for (int r = 0; r < m; r++)
                        for (int j = 0; j < k; j++)
                        {
                            float x = a[r * k + j];
                            if (x == 0) continue;
                            for (int c = 0; c < n; c++) t[r * n + c] += x * b[j * n + c];
                        }
                    break;
                }
                case 0x35:
                {
                    t = new float[op.N0 + op.N1];
                    R(op.A, op.N0).CopyTo(t);
                    R(op.B, op.N1).CopyTo(t.AsSpan(op.N0));
                    break;
                }
                case 0x3c:
                {
                    var idx = op.Indices!;
                    int rowW = op.N0, rows = (int)(idx.Max() + 1);
                    var s = R(op.A, rows * rowW);
                    t = new float[idx.Length * rowW];
                    for (int i = 0; i < idx.Length; i++) s.Slice((int)idx[i] * rowW, rowW).CopyTo(t.AsSpan(i * rowW));
                    break;
                }
                default:
                {
                    int rowW = op.N1;
                    t = R(op.A, op.N0 * rowW).ToArray();
                    var v = R(op.B, op.N2);
                    for (int e = 0; e < op.Indices!.Length; e++) t[op.Indices[e] * rowW + e % rowW] = v[e];
                    break;
                }
            }
            Put(op.Dst, t);
        }
        var result = new Vector3[Vertices];
        static float F(float x) => float.IsFinite(x) ? x : 0;
        for (int v = 0; v < result.Length; v++) result[v] = new Vector3(F(outs[3 * v]), F(outs[3 * v + 1]), F(outs[3 * v + 2]));
        return result;
    }
}

public sealed record FaceSolver(ComputeScheme Scheme, FaceFormula Formula)
{
    public float[] Evaluate(IReadOnlyDictionary<uint, Vector2> controls) => Formula.Evaluate(Scheme.Pack(controls, Formula.Inputs));

    public string?[] OutputLabels()
    {
        var slots = new Dictionary<int, string>();
        foreach (var input in Scheme.FacialInputs)
        {
            string name = FacialControls.Label(input.Hash);
            for (int c = 0; c < input.Slots.Length; c++) slots[input.Slots[c]] = input.Slots.Length > 1 ? $"{name}[{c}]" : name;
        }
        return [.. Formula.Dependencies().Select(d =>
        {
            var names = d.Where(slots.ContainsKey).Select(i => slots[i]).ToList();
            return names.Count == 0 ? null : names.Count <= 3 ? string.Join(" + ", names) : $"{names[0]} + {names[1]} (+{names.Count - 2} more)";
        })];
    }
}

public sealed record MlpSolver(ComputeScheme Scheme, FaceMlp Mlp)
{
    public Vector3[] Evaluate(IReadOnlyDictionary<uint, Vector2> controls) => Mlp.Evaluate(Scheme.Pack(controls, Mlp.Inputs).AsSpan(0, Mlp.Inputs));
}

public readonly record struct HeadPipelineLod(uint Network, uint Primary, uint Secondary, uint Neural);

public sealed record HeadPipeline(HeadPipelineLod Lod0, HeadPipelineLod? Lod1)
{
    public const uint Struct = 0x051c6b17;
    public const uint NetworkField = 0xa280e9bd;
    public const uint PrimaryField = 0x5d3ccc68;
    public const uint SecondaryField = 0xe61e77fb;
    public const uint NeuralField = 0xc88c1a0e;
    public const uint BaseFemaleLod0 = 0xb2dd5c49;
    public const uint BaseFemaleLod1 = 0x4e31c9e5;
    public const uint BaseMaleLod0 = 0x264d9057;
    public const uint BaseMaleLod1 = 0x1a556ee2;
    public const ulong BaseFemaleFile0 = 0xb2a7a1452715bb91;
    public const ulong BaseFemaleFile1 = 0x839d3f5ce168df4d;
    public const ulong BaseMaleFile0 = 0x6937777aae91877d;
    public const ulong BaseMaleFile1 = 0x40fe3bd85d7d8c5b;
    public const uint BaseFormulaLod0 = 0x52be2943;
    public const uint BaseFormulaLod1 = 0xd6dccab4;

    public HeadPipelineLod For(bool lod1) => lod1 && Lod1 is { } l ? l : Lod0;

    public bool? BaseFemale =>
        Lod0.Network == BaseFemaleLod0 || Lod1?.Network == BaseFemaleLod1 ? true
        : Lod0.Network == BaseMaleLod0 || Lod1?.Network == BaseMaleLod1 ? false : null;

    public static HeadPipeline? Parse(World.PsoFile pso)
    {
        if (!pso.Structs.TryGetValue(Struct, out var def)) return null;
        uint Field(int o, uint name) => def.OffsetOf(name) is { } at ? pso.U32(o + at) : 0;
        var lods = new List<HeadPipelineLod>();
        foreach (int o in pso.Objects(Struct))
        {
            uint net = Field(o, NetworkField);
            if (net != 0) lods.Add(new HeadPipelineLod(net, Field(o, PrimaryField), Field(o, SecondaryField), Field(o, NeuralField)));
        }
        return lods.Count == 0 ? null : new HeadPipeline(lods[0], lods.Count > 1 ? lods[1] : null);
    }

    public static bool? Gender(string head)
    {
        string h = head.ToLowerInvariant();
        string? tail = h.StartsWith("head_", StringComparison.Ordinal) ? h[5..] : h.IndexOf("_head_", StringComparison.Ordinal) is int i and >= 0 ? h[(i + 6)..] : null;
        if (tail is null) return null;
        if (tail.StartsWith("base_", StringComparison.Ordinal)) tail = tail[5..];
        return tail.Length == 0 ? null : tail[0] == 'f' ? true : tail[0] == 'm' ? false : null;
    }
}
