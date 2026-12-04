/* RAGEFORGE - Rig Program */

using System.Buffers.Binary;
using System.Numerics;

namespace RageForge.Gta6.Anim;

public readonly record struct RigChannel(byte Kind, ushort Register, uint Hash);

public readonly record struct BoneLocal(Vector3 Translation, Quaternion Rotation, Vector3 Scale);

public sealed class RigProgram
{
    public const uint BlocksSection = 0xe636c3e9;
    public const uint InputsSection = 0x2316833f;
    public const uint OutputsSection = 0x7224f987;
    public const uint ProgramSection = 0xb00f0959;
    public const byte FloatInput = 1;
    public const byte BoneInput = 3;
    public const byte ControlAxisX = 4;
    public const byte ControlAxisY = 5;

    private static readonly HashSet<byte> KnownBlocks =
    [
        0x20, 0x21, 0x22, 0x24, 0x25, 0x40, 0x41, 0x42, 0x43, 0x45, 0x46, 0x48, 0x4b, 0x50, 0x51, 0x52, 0x53, 0x54, 0x55, 0x56,
        0x60, 0x61, 0x62, 0x70, 0x71, 0x81, 0x82, 0x83, 0x84, 0x85, 0x86,
    ];

    public int Registers { get; }
    public IReadOnlyDictionary<uint, ushort> Inputs { get; }
    public IReadOnlyList<RigChannel> BoneInputs { get; }
    public IReadOnlyList<RigChannel> BoneOutputs { get; }
    public IEnumerable<uint> FacialControls => BoneInputs.Where(c => c.Kind is ControlAxisX or ControlAxisY).Select(c => c.Hash).Distinct();
    private readonly byte[] _code;
    private readonly (byte Type, int Start)[] _blocks;

    private RigProgram(int registers, Dictionary<uint, ushort> inputs, List<RigChannel> boneIn, List<RigChannel> boneOut, byte[] code, (byte, int)[] blocks)
    {
        Registers = registers;
        Inputs = inputs;
        BoneInputs = boneIn;
        BoneOutputs = boneOut;
        _code = code;
        _blocks = blocks;
    }

    private static uint U32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);

    private static int Section(ReadOnlySpan<byte> b, int[] offsets, uint tag)
    {
        foreach (int o in offsets)
            if (o >= 0 && o + 4 <= b.Length && U32(b, o) == tag) return o;
        return -1;
    }

    public static RigProgram? Parse(ReadOnlySpan<byte> b)
    {
        if (b.Length < 0x18 || !b[..4].SequenceEqual("RIG0"u8)) return null;
        int n = (int)U32(b, 0x10);
        if (n is <= 0 or > 64 || 0x14 + 4 * n > b.Length) return null;
        var offsets = new int[n];
        for (int i = 0; i < n; i++) offsets[i] = (int)U32(b, 0x14 + 4 * i);
        int blocks = Section(b, offsets, BlocksSection), inputs = Section(b, offsets, InputsSection), program = Section(b, offsets, ProgramSection), outputs = Section(b, offsets, OutputsSection);
        if (blocks < 0 || inputs < 0 || program < 0 || blocks + 16 > b.Length || program + 8 > b.Length) return null;
        List<(byte Kind, byte Type, ushort Reg, uint Hash)>? List(ReadOnlySpan<byte> s, int at)
        {
            if (at + 12 > s.Length) return null;
            int count = (int)U32(s, at + 8);
            if (count < 0 || at + 12 + 8L * count > s.Length) return null;
            var l = new List<(byte, byte, ushort, uint)>(count);
            for (int i = 0; i < count; i++)
            {
                int o = at + 12 + 8 * i;
                l.Add((s[o], s[o + 1], BinaryPrimitives.ReadUInt16LittleEndian(s[(o + 2)..]), U32(s, o + 4)));
            }
            return l;
        }
        if (List(b, inputs) is not { } inList) return null;
        var floats = new Dictionary<uint, ushort>();
        var boneIn = new List<RigChannel>();
        foreach (var (kind, type, reg, hash) in inList)
            if (type == FloatInput) floats[hash] = reg;
            else if (type == BoneInput) boneIn.Add(new RigChannel(kind, reg, hash));
        var boneOut = new List<RigChannel>();
        if (outputs >= 0)
        {
            if (List(b, outputs) is not { } outList) return null;
            foreach (var (kind, type, reg, hash) in outList)
                if (type == BoneInput) boneOut.Add(new RigChannel(kind, reg, hash));
        }
        int count = (int)U32(b, blocks + 8), registers = (int)U32(b, blocks + 12);
        int body = program + 8, end = (int)Math.Min((long)program + U32(b, program + 4), b.Length);
        if (end < body || registers < 0 || registers > 1 << 22) return null;
        var list = new List<(byte, int)>();
        for (int i = 0; i < count; i++)
        {
            if (blocks + 16 + 4 * i + 4 > b.Length) return null;
            uint e = U32(b, blocks + 16 + 4 * i);
            if (e >> 24 == 0xff) break;
            byte t = (byte)(e >> 24);
            if (!KnownBlocks.Contains(t)) return null;
            list.Add((t, (int)(e & 0xff_ffff)));
        }
        return new RigProgram(registers, floats, boneIn, boneOut, b[body..end].ToArray(), [.. list]);
    }

    private sealed class Regs(int n)
    {
        private readonly float[] _r = new float[n];

        public float S(int i) => (uint)i < _r.Length ? _r[i] : 0;

        public Vector3 V(int i) => new(S(i), S(i + 1), S(i + 2));

        public Quaternion Q(int i) => new(S(i), S(i + 1), S(i + 2), S(i + 3));

        public void Put(int i, ReadOnlySpan<float> v)
        {
            for (int k = 0; k < v.Length; k++)
                if ((uint)(i + k) < _r.Length) _r[i + k] = v[k];
        }

        public void Put(int i, float v) => Put(i, [v]);

        public void Put(int i, Vector3 v) => Put(i, [v.X, v.Y, v.Z]);

        public void Put(int i, Quaternion q) => Put(i, [q.X, q.Y, q.Z, q.W]);
    }

    public static Quaternion Mul(Quaternion a, Quaternion b) => new(
        a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
        a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
        a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
        a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

    public static Vector3 Rotate(Quaternion q, Vector3 v)
    {
        var u = new Vector3(q.X, q.Y, q.Z);
        var t = 2 * Vector3.Cross(u, v);
        return v + q.W * t + Vector3.Cross(u, t);
    }

    private static Quaternion Conj(Quaternion q) => new(-q.X, -q.Y, -q.Z, q.W);

    private static Quaternion Norm(Quaternion q)
    {
        float l = q.Length();
        return l > 0 ? Quaternion.Multiply(q, 1 / l) : q;
    }

    private static Vector3 Norm(Vector3 v)
    {
        float l = v.Length();
        return l > 0 ? v / l : v;
    }

    public static Quaternion Pow(Quaternion q, float w)
    {
        float a = MathF.Acos(Math.Clamp(q.W, -1f, 1f));
        float s = MathF.Sin(a);
        if (MathF.Abs(s) < 1e-8f) return Quaternion.Identity;
        float k = MathF.Sin(a * w) / s;
        return new Quaternion(q.X * k, q.Y * k, q.Z * k, MathF.Cos(a * w));
    }

    public static Quaternion FromBasis(Vector3 x, Vector3 y, Vector3 z)
    {
        float[,] r = { { x.X, y.X, z.X }, { x.Y, y.Y, z.Y }, { x.Z, y.Z, z.Z } };
        float t = r[0, 0] + r[1, 1] + r[2, 2];
        if (t > 0)
        {
            float k = 0.5f / MathF.Sqrt(t + 1);
            return new Quaternion((r[2, 1] - r[1, 2]) * k, (r[0, 2] - r[2, 0]) * k, (r[1, 0] - r[0, 1]) * k, 0.25f / k);
        }
        int i = r[0, 0] >= r[1, 1] && r[0, 0] >= r[2, 2] ? 0 : r[1, 1] >= r[2, 2] ? 1 : 2;
        int j = (i + 1) % 3, m = (i + 2) % 3;
        float s = 2 * MathF.Sqrt(1 + r[i, i] - r[j, j] - r[m, m]);
        Span<float> q = stackalloc float[4];
        q[i] = 0.25f * s;
        q[j] = (r[j, i] + r[i, j]) / s;
        q[m] = (r[m, i] + r[i, m]) / s;
        q[3] = (r[m, j] - r[j, m]) / s;
        return new Quaternion(q[0], q[1], q[2], q[3]);
    }

    public List<(RigChannel Channel, Vector4 Value)> Run(IReadOnlyDictionary<uint, BoneLocal> locals, IReadOnlyDictionary<uint, float> floats, IReadOnlyDictionary<uint, Vector2>? controls = null)
    {
        var r = new Regs(Registers + 8);
        foreach (var (h, reg) in Inputs) r.Put(reg, floats.GetValueOrDefault(h));
        foreach (var c in BoneInputs)
            if (c.Kind <= 2 && locals.TryGetValue(c.Hash, out var l))
            {
                if (c.Kind == 0) r.Put(c.Register, l.Translation);
                else if (c.Kind == 1) r.Put(c.Register, l.Rotation);
                else r.Put(c.Register, l.Scale);
            }
            else if (c.Kind is ControlAxisX or ControlAxisY)
            {
                var v = controls is not null && controls.TryGetValue(c.Hash, out var x) ? x : Vector2.Zero;
                r.Put(c.Register, c.Kind == ControlAxisX ? v.X : v.Y);
            }
        var p = _code;
        int H(int o) => o >= 0 && o + 2 <= p.Length ? BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(o)) : 0;
        int W(int o) => o >= 0 && o + 4 <= p.Length ? (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(o)), 1 << 20) : 0;
        float F(int o) => o >= 0 && o + 4 <= p.Length ? BinaryPrimitives.ReadSingleLittleEndian(p.AsSpan(o)) : 0;
        foreach (var (t, o) in _blocks)
        {
            switch (t)
            {
                case 0x20: r.Put(H(o), F(o + 2)); break;
                case 0x21: r.Put(H(o), new Vector3(F(o + 2), F(o + 6), F(o + 10))); break;
                case 0x22: r.Put(H(o), new Quaternion(F(o + 2), F(o + 6), F(o + 10), F(o + 14))); break;
                case 0x24: r.Put(H(o + 2), r.V(H(o))); break;
                case 0x25: r.Put(H(o + 2), r.Q(H(o))); break;
                case 0x85:
                {
                    int first = H(o), n = H(o + 2);
                    for (int i = 0; i < n; i++) r.Put(first + i, F(o + 4 + 4 * i));
                    break;
                }
                case 0x40: r.Put(H(o + 4), r.S(H(o)) + r.S(H(o + 2))); break;
                case 0x46: r.Put(H(o + 4), r.S(H(o)) * r.S(H(o + 2))); break;
                case 0x42: r.Put(H(o + 6), r.S(H(o)) + r.S(H(o + 2)) * r.S(H(o + 4))); break;
                case 0x41 or 0x45 or 0x48 or 0x4b:
                {
                    var a = r.V(H(o));
                    var b = r.V(H(o + 2));
                    var v = t switch
                    {
                        0x41 => a + b,
                        0x45 => a - b,
                        0x48 => a * b,
                        _ => new Vector3(b.X != 0 ? a.X / b.X : 0, b.Y != 0 ? a.Y / b.Y : 0, b.Z != 0 ? a.Z / b.Z : 0),
                    };
                    r.Put(H(o + 4), v);
                    break;
                }
                case 0x43: r.Put(H(o + 6), r.V(H(o)) + r.V(H(o + 2)) * r.S(H(o + 4))); break;
                case 0x55:
                {
                    var a = r.V(H(o));
                    r.Put(H(o + 6), a + (r.V(H(o + 2)) - a) * r.S(H(o + 4)));
                    break;
                }
                case 0x50 or 0x53:
                {
                    var q = r.Q(H(o));
                    r.Put(H(o + 4), Rotate(t == 0x53 ? Conj(q) : q, r.V(H(o + 2))));
                    break;
                }
                case 0x51 or 0x54:
                {
                    var a = r.Q(H(o));
                    r.Put(H(o + 4), Mul(t == 0x54 ? Conj(a) : a, r.Q(H(o + 2))));
                    break;
                }
                case 0x52:
                {
                    var a = r.Q(H(o));
                    var b = r.Q(H(o + 2));
                    float k = r.S(H(o + 4));
                    if (b.W < 0) b = -b;
                    r.Put(H(o + 6), Mul(a, Norm(new Quaternion(k * b.X, k * b.Y, k * b.Z, k * (b.W - 1) + 1))));
                    break;
                }
                case 0x56:
                {
                    var a = r.Q(H(o));
                    var b = r.Q(H(o + 2));
                    float k = r.S(H(o + 4));
                    if (Quaternion.Dot(a, b) < 0) b = -b;
                    r.Put(H(o + 6), Norm(a + (b - a) * k));
                    break;
                }
                case 0x60:
                {
                    var v = r.V(H(o + 2)) - r.V(H(o));
                    r.Put(H(o + 4), v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : Vector3.UnitX);
                    break;
                }
                case 0x61:
                {
                    var a = Norm(r.V(H(o)));
                    var b = Norm(r.V(H(o + 2)));
                    float d = Vector3.Dot(a, b);
                    Quaternion q;
                    if (MathF.Abs(d + 1) < 1e-6f)
                    {
                        var c = Norm(Vector3.Cross(a, MathF.Abs(a.X) < 0.9f ? Vector3.UnitZ : Vector3.UnitY));
                        q = new Quaternion(c, 0);
                    }
                    else
                    {
                        q = Norm(new Quaternion(Vector3.Cross(a, b), 1 + d));
                    }
                    r.Put(H(o + 4), q);
                    break;
                }
                case 0x62:
                {
                    var a = r.V(H(o));
                    var x = Norm(r.V(H(o + 2)) - a);
                    var v = r.V(H(o + 4)) - a;
                    var y = Norm(v - Vector3.Dot(x, v) * x);
                    r.Put(H(o + 6), Norm(FromBasis(x, y, Vector3.Cross(x, y))));
                    break;
                }
                case 0x70 or 0x71:
                {
                    var v = r.V(H(o));
                    int n = W(o + 0x12);
                    for (int i = 0; i < n; i++)
                    {
                        int e = o + 0x16 + 0x12 * i;
                        float d = Vector3.Dot(v, new Vector3(F(e + 2), F(e + 6), F(e + 10)));
                        float k = F(e + 14);
                        float x;
                        if (t == 0x70)
                        {
                            x = (1 - d) * k + 1;
                        }
                        else
                        {
                            float s = MathF.Abs(2 * d + 2);
                            s = s > float.Epsilon ? 2 - MathF.Sqrt(s) : 2;
                            float y = MathF.Abs(s);
                            x = 1 - k * (y > float.Epsilon ? MathF.Sqrt(y) : 0);
                        }
                        r.Put(H(e), MathF.Max(x, 0));
                    }
                    break;
                }
                case 0x81 or 0x82 or 0x83:
                {
                    int n = W(o + 8);
                    if (n == 0) break;
                    float x = r.S(H(o + 2));
                    if (o + 4 < p.Length && (p[o + 4] & 1) != 0) x -= MathF.Floor(x);
                    float Knot(int i) => F(o + 12 + 4 * i);
                    int Reg(int i) => H(o + 12 + 4 * n + 2 * i);
                    int j = 0;
                    float s = 0;
                    if (n > 1)
                    {
                        while (j + 2 < n && Knot(j + 1) < x) j++;
                        s = Math.Clamp((x - Knot(j)) / MathF.Max(Knot(j + 1) - Knot(j), 1e-10f), 0f, 1f);
                    }
                    int j1 = Math.Min(j + 1, n - 1);
                    if (t == 0x81) r.Put(H(o), r.S(Reg(j)) + s * (r.S(Reg(j1)) - r.S(Reg(j))));
                    else if (t == 0x82) r.Put(H(o), Vector3.Lerp(r.V(Reg(j)), r.V(Reg(j1)), s));
                    else
                    {
                        var a = r.Q(Reg(j));
                        var b = r.Q(Reg(j1));
                        if (Quaternion.Dot(a, b) < 0) b = -b;
                        r.Put(H(o), Norm(a + (b - a) * s));
                    }
                    break;
                }
                case 0x84:
                {
                    int n = W(o);
                    int ix = o + 4, wt = o + 4 + 48 * n;
                    int of = wt + 32 * n, qq = wt + 32 * n + 96 * n;
                    int ds = qq + 128 * n;
                    for (int i = 0; i < n; i++)
                    {
                        var pos = Vector3.Zero;
                        Quaternion? acc = null;
                        for (int k = 0; k < 8; k++)
                        {
                            int Reg(int j) => H(ix + 2 * (24 * i + 3 * k + j));
                            float wk = F(wt + 4 * (8 * i + k));
                            var off = new Vector3(F(of + 4 * (24 * i + k)), F(of + 4 * (24 * i + 8 + k)), F(of + 4 * (24 * i + 16 + k)));
                            var lq = new Quaternion(F(qq + 4 * (32 * i + k)), F(qq + 4 * (32 * i + 8 + k)), F(qq + 4 * (32 * i + 16 + k)), F(qq + 4 * (32 * i + 24 + k)));
                            var tt = r.V(Reg(0));
                            var q = r.Q(Reg(1));
                            var sc = r.V(Reg(2));
                            pos += wk * (tt + Rotate(q, sc * off));
                            var rk = Mul(q, lq) * wk;
                            acc = acc is { } a2 ? a2 + (Quaternion.Dot(a2, rk) < 0 ? -rk : rk) : rk;
                        }
                        r.Put(H(ds + 4 * i), pos);
                        var a = acc ?? default;
                        float l2 = Quaternion.Dot(a, a);
                        r.Put(H(ds + 4 * i + 2), l2 > 1e-5f ? Quaternion.Multiply(a, 1 / MathF.Sqrt(l2)) : default);
                    }
                    break;
                }
                case 0x86:
                {
                    int nt = H(o), ns = H(o + 2), nq = H(o + 4);
                    int n = nt + ns + nq;
                    int d = o + 8 + 6 * n;
                    for (int i = 0; i < n; i++)
                    {
                        int src = H(o + 8 + 6 * i), wr = H(o + 8 + 6 * i + 2), dst = H(o + 8 + 6 * i + 4);
                        bool rot = i >= nt + ns;
                        float wv = r.S(wr);
                        if (rot)
                        {
                            var q = r.Q(src);
                            r.Put(dst, wv != 0 ? Mul(q, Pow(new Quaternion(F(d), F(d + 4), F(d + 8), F(d + 12)), wv)) : q);
                            d += 16;
                        }
                        else
                        {
                            var v = r.V(src);
                            r.Put(dst, wv != 0 ? v + wv * new Vector3(F(d), F(d + 4), F(d + 8)) : v);
                            d += 12;
                        }
                    }
                    break;
                }
            }
        }
        var result = new List<(RigChannel, Vector4)>(BoneOutputs.Count);
        foreach (var c in BoneOutputs)
        {
            var q = r.Q(c.Register);
            result.Add((c, c.Kind == 1 ? new Vector4(q.X, q.Y, q.Z, q.W) : new Vector4(q.X, q.Y, q.Z, 0)));
        }
        return result;
    }
}
