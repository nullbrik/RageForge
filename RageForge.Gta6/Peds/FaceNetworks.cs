/* RAGEFORGE - Face Networks */

using System.Buffers.Binary;
using System.Numerics;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Peds;

public sealed record FaceGraphOp(uint Stage, byte Op, uint[] Fields);

public sealed record FaceGraph(ulong Id, int Inputs, int Outputs, IReadOnlyList<FaceGraphOp> Ops)
{
    public int Vertices => Outputs / 3;
}

public sealed record ShapeKey(string Name, Vector3[] Offsets);

public sealed class FaceNetwork(int inputs, int outputs, float[] basis)
{
    public int Inputs { get; } = inputs;
    public int Outputs { get; } = outputs;
    public float[] Basis { get; } = basis;
    public int Vertices => Outputs / 3;

    public Vector3 Delta(int control, int vertex)
    {
        int o = control * Outputs + 3 * vertex;
        return new Vector3(Basis[o], Basis[o + 1], Basis[o + 2]);
    }
}

public static class FaceGraphs
{
    public const uint GraphType = 95;
    public const uint ConstantsType = 114;
    public const ulong FirstRecordPointer = 0x5000_0060;
    public const ulong ConstantsPointer = 0x5000_0030;
    public const int ConstantsSysSize = 176;
    public const ushort HeadLinkTag = 0xb600;
    public const ushort SurfaceTagA = 0xb210;
    public const ushort SurfaceTagB = 0xb220;
    private const float Epsilon = 1e-5f;

    private static uint U32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
    private static ulong U64(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt64LittleEndian(b[o..]);

    public static int? RecordLength(byte op) => op switch
    {
        0x0b => 10,
        0x2e => 24,
        0x2f => 39,
        0x35 => 12,
        0x36 => 40,
        0x3c => 25,
        0x43 or 0x44 => 6,
        _ => null,
    };

    public static FaceGraph? Parse(ReadOnlySpan<byte> sys)
    {
        if (sys.Length < 0x60 || U64(sys, 0x18) != FirstRecordPointer) return null;
        int end = (int)Math.Min(0x60L + U32(sys, 0x10), sys.Length);
        var ops = new List<FaceGraphOp>();
        for (int o = 0x60; o + 4 <= end;)
        {
            uint h = U32(sys, o);
            byte op = (byte)h;
            if (op == 0) break;
            if (RecordLength(op) is not { } len || o + 4 * len > sys.Length) return null;
            var f = new uint[len - 1];
            for (int k = 1; k < len; k++) f[k - 1] = U32(sys, o + 4 * k);
            ops.Add(new FaceGraphOp(h >> 8, op, f));
            o += 4 * len;
        }
        var gathers = ops.Where(x => x.Op == 0x3c).ToList();
        if (gathers.Count != 2 || !ops.Any(x => x.Op is 0x2e or 0x2f)) return null;
        int inputs = (int)gathers[0].Fields[5], outputs = (int)gathers[1].Fields[5];
        if (inputs <= 0 || outputs <= 0 || outputs % 3 != 0) return null;
        return new FaceGraph(U64(sys, 0x48), inputs, outputs, ops);
    }

    public static ulong? ConstantsId(ReadOnlySpan<byte> sys) =>
        sys.Length == ConstantsSysSize && U64(sys, 0x10) == ConstantsPointer ? U64(sys, 0x20) : null;

    public static int ConstantOffset(uint handle) => (int)(handle >> 7) * 16;

    private sealed class Rows(int width, int rows)
    {
        public int Width { get; } = width;
        public float[] Data { get; } = new float[width * rows];
    }

    public static float[] Basis(FaceGraph g, ReadOnlySpan<byte> constants)
    {
        int rows = g.Inputs;
        var bufs = new Dictionary<uint, Rows>();
        bool firstGather = true;
        uint? output = null;
        byte[] c = constants.ToArray();
        int[] Indices(int off, int n)
        {
            if (off < 0 || off + 4L * n > c.Length) throw new InvalidDataException("Gather indices out of range.");
            var p = new int[n];
            for (int k = 0; k < n; k++) p[k] = (int)BinaryPrimitives.ReadUInt32LittleEndian(c.AsSpan(off + 4 * k));
            return p;
        }
        foreach (var op in g.Ops)
        {
            var f = op.Fields;
            switch (op.Op)
            {
                case 0x0b:
                    break;
                case 0x3c:
                {
                    int n = (int)f[5];
                    var p = Indices(ConstantOffset(f[2]), n);
                    Rows src;
                    if (firstGather)
                    {
                        src = new Rows(g.Inputs, rows);
                        for (int i = 0; i < rows; i++) src.Data[i * g.Inputs + i] = 1;
                    }
                    else if (!bufs.Remove(f[1], out src!)) src = new Rows(n, rows);
                    if (p.Any(i => i >= src.Width)) throw new InvalidDataException("Gather index past the source.");
                    var o = new Rows(n, rows);
                    for (int r = 0; r < rows; r++)
                        for (int k = 0; k < n; k++)
                            o.Data[r * n + k] = src.Data[r * src.Width + p[k]];
                    if (!firstGather) output = f[0];
                    firstGather = false;
                    bufs[f[0]] = o;
                    break;
                }
                case 0x36:
                {
                    int w = (int)f[3], a = (int)f[14], n = (int)f[19];
                    if (!bufs.TryGetValue(f[1], out var src)) bufs[f[1]] = src = new Rows(w, rows);
                    if (a + n > src.Width) throw new InvalidDataException("Slice past the buffer.");
                    var o = new Rows(n, rows);
                    for (int r = 0; r < rows; r++)
                        Array.Copy(src.Data, r * src.Width + a, o.Data, r * n, n);
                    bufs[f[0]] = o;
                    break;
                }
                case 0x2e or 0x2f:
                {
                    int k = (int)f[4], n = (int)f[5], off = ConstantOffset(f[2]);
                    if (off < 0 || off + 2L * k * n > c.Length) throw new InvalidDataException("Weights out of range.");
                    var w = new float[k * n];
                    for (int x = 0; x < k * n; x++)
                    {
                        int stored = op.Op == 0x2f ? (x % n) * k + x / n : x;
                        w[x] = (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(c.AsSpan(off + 2 * stored)));
                    }
                    if (!bufs.TryGetValue(f[1], out var src)) throw new InvalidDataException($"MatMul input {f[1]:x} not set.");
                    if (src.Width != k) throw new InvalidDataException($"MatMul width {src.Width} != {k}.");
                    var o = new Rows(n, rows);
                    Parallel.For(0, rows, r =>
                    {
                        for (int j = 0; j < k; j++)
                        {
                            float xv = src.Data[r * k + j];
                            if (xv == 0) continue;
                            int wr = j * n, orow = r * n;
                            for (int y = 0; y < n; y++) o.Data[orow + y] += xv * w[wr + y];
                        }
                    });
                    bufs[f[0]] = o;
                    break;
                }
                case 0x35:
                {
                    if (!bufs.TryGetValue(f[5], out var a) || !bufs.TryGetValue(f[6], out var b)) throw new InvalidDataException("Concat input not set.");
                    int w = a.Width + b.Width;
                    var o = new Rows(w, rows);
                    for (int r = 0; r < rows; r++)
                    {
                        Array.Copy(a.Data, r * a.Width, o.Data, r * w, a.Width);
                        Array.Copy(b.Data, r * b.Width, o.Data, r * w + a.Width, b.Width);
                    }
                    bufs[f[0]] = o;
                    break;
                }
                case 0x43 or 0x44:
                {
                    int dsto = (int)f[2], srco = (int)f[3], n = (int)f[4];
                    if (!bufs.Remove(f[1], out var src)) throw new InvalidDataException($"Place source {f[1]:x} not set.");
                    if (srco + n > src.Width) throw new InvalidDataException("Place past the source.");
                    int minWidth = f[0] == 3 ? g.Outputs : dsto + n;
                    if (!bufs.Remove(f[0], out var dst)) dst = new Rows(minWidth, rows);
                    if (dst.Width < dsto + n)
                    {
                        var grown = new Rows(dsto + n, rows);
                        for (int r = 0; r < rows; r++) Array.Copy(dst.Data, r * dst.Width, grown.Data, r * grown.Width, dst.Width);
                        dst = grown;
                    }
                    for (int r = 0; r < rows; r++)
                        for (int x = 0; x < n; x++)
                        {
                            float v = src.Data[r * src.Width + srco + x];
                            ref float d = ref dst.Data[r * dst.Width + dsto + x];
                            d = op.Op == 0x43 ? v : d + v;
                        }
                    if (f[1] != f[0]) bufs[f[1]] = src;
                    bufs[f[0]] = dst;
                    break;
                }
                default:
                    throw new InvalidDataException($"Graph op 0x{op.Op:x2} is not supported.");
            }
        }
        if (output is not { } h || !bufs.TryGetValue(h, out var result)) throw new InvalidDataException("No output gather.");
        if (result.Width != g.Outputs) throw new InvalidDataException($"Output width {result.Width} != {g.Outputs}.");
        return result.Data;
    }

    public static int[]? VertexMap(ReadOnlySpan<byte> links, int vertices)
    {
        if (links.Length < 16 * vertices) return null;
        var map = new int[vertices];
        for (int v = 0; v < vertices; v++)
        {
            var e = links.Slice(16 * v, 16);
            if (BinaryPrimitives.ReadUInt16LittleEndian(e[14..]) != HeadLinkTag) return null;
            ushort hi = BinaryPrimitives.ReadUInt16LittleEndian(e[2..]);
            map[v] = hi is 0 or 0xffff ? -1 : hi - 1;
        }
        return map;
    }

    public static (int A, int B, int C)?[]? SurfaceMap(ReadOnlySpan<byte> links, int vertices)
    {
        if (links.Length < 16 * vertices) return null;
        var map = new (int, int, int)?[vertices];
        bool tagged = false;
        for (int v = 0; v < vertices; v++)
        {
            int o = 16 * v;
            int h0 = BinaryPrimitives.ReadUInt16LittleEndian(links[(o + 2)..]), h1 = BinaryPrimitives.ReadUInt16LittleEndian(links[(o + 6)..]);
            int h2 = BinaryPrimitives.ReadUInt16LittleEndian(links[(o + 10)..]), tag = BinaryPrimitives.ReadUInt16LittleEndian(links[(o + 14)..]);
            if ((tag == SurfaceTagA || tag == SurfaceTagB) && h0 != 0 && h1 != 0 && h2 != 0)
            {
                tagged = true;
                map[v] = (h0 - 1, h1 - 1, h2 - 1);
            }
            else if (tag != 0 || h0 != 0 || h1 != 0 || h2 != 0) return null;
        }
        return tagged ? map : null;
    }

    public static string ControlName(int i) => $"face_{i:000}";

    public static string PoseName(int i) => $"pose_{i:000}";

    private static float Snap(float x) => MathF.Abs(x) < Epsilon ? 0 : x;

    private static Vector3 Snap(Vector3 v) => new(Snap(v.X), Snap(v.Y), Snap(v.Z));

    public static List<ShapeKey> MorphTargets(IReadOnlyList<FaceNetwork> nets, int[] map)
    {
        int top = map.Length == 0 ? -1 : map.Max();
        if (top < 0 || nets.FirstOrDefault(n => n.Vertices > top) is not { } net) return [];
        var keys = new List<ShapeKey>();
        for (int i = 0; i < net.Inputs; i++)
        {
            var d = new Vector3[map.Length];
            bool any = false;
            for (int v = 0; v < map.Length; v++)
            {
                if (map[v] < 0) continue;
                d[v] = Snap(net.Delta(i, map[v]));
                any |= d[v] != Vector3.Zero;
            }
            if (any) keys.Add(new ShapeKey(ControlName(i), d));
        }
        return keys;
    }

    public static List<ShapeKey> PoseTargets(IReadOnlyList<FaceNetwork> nets, (int A, int B, int C)?[] map)
    {
        int top = -1;
        foreach (var p in map)
            if (p is { } q) top = Math.Max(top, Math.Max(q.A, Math.Max(q.B, q.C)));
        if (top < 0 || nets.FirstOrDefault(n => n.Vertices > top) is not { } net) return [];
        var keys = new List<ShapeKey>();
        for (int i = 0; i < net.Inputs; i++)
        {
            var d = new Vector3[map.Length];
            bool any = false;
            for (int v = 0; v < map.Length; v++)
            {
                if (map[v] is not { } p) continue;
                d[v] = Snap((net.Delta(i, p.A) + net.Delta(i, p.B) + net.Delta(i, p.C)) / 3f);
                any |= d[v] != Vector3.Zero;
            }
            if (any) keys.Add(new ShapeKey(PoseName(i), d));
        }
        return keys;
    }
}

public sealed class BaseHeadTemplate
{
    public const string FemaleHead = "head_fr1_base_000_m_full";
    public const string MaleHead = "head_mr1_base_000_m_full";
    public const uint Uv0Slot = 3;
    public const uint Uv2Slot = 14;
    private static readonly string[] NotFaces =
    [
        "_eyes", "_eyecap", "_eyelash", "_hair", "_beard", "_brow", "_lash", "_teeth", "_tongue", "_hat", "_glass", "_mask", "_stubble",
        "_sideburn", "_goatee", "_mustache", "_tattooprojection",
    ];

    private sealed record Lod(Vector3[] Positions, int[] Map, bool HasUv2, Dictionary<(int, int, int, int), List<int>> ByUv);

    private readonly List<Lod> _lods;

    public IReadOnlyList<FaceNetwork> Networks { get; }

    private BaseHeadTemplate(List<Lod> lods, IReadOnlyList<FaceNetwork> nets)
    {
        _lods = lods;
        Networks = nets;
    }

    public static string HeadOf(bool female) => female ? FemaleHead : MaleHead;

    public static bool? FaceGender(string head)
    {
        string h = head.ToLowerInvariant();
        return NotFaces.Any(h.Contains) ? null : HeadPipeline.Gender(h);
    }

    private static List<Vec2>? Uv(DecodedMesh m, uint slot) => m.Uvs.FirstOrDefault(u => u.Slot == slot).Uv is { } uv && uv.Count == m.Positions.Count ? uv : null;

    public static (int, int, int, int) Key(Vec2 uv0, Vec2? uv2)
    {
        static (int, int) Q(Vec2 u) => ((int)MathF.Round(u.U * 1e4f), (int)MathF.Round(u.V * 1e4f));
        var (a, b) = Q(uv0);
        var (c, d) = uv2 is { } u2 ? Q(u2) : (0, 0);
        return (a, b, c, d);
    }

    public static BaseHeadTemplate? Build(IEnumerable<DecodedMesh> meshes, IReadOnlyList<FaceNetwork> nets)
    {
        if (nets.Count == 0) return null;
        var lods = new List<Lod>();
        foreach (var m in meshes)
        {
            if (m.Links is not { } links || FaceGraphs.VertexMap(links, m.Positions.Count) is not { } map || Uv(m, Uv0Slot) is not { } uv0) continue;
            var uv2 = Uv(m, Uv2Slot);
            var byUv = new Dictionary<(int, int, int, int), List<int>>();
            for (int i = 0; i < m.Positions.Count; i++)
            {
                var k = Key(uv0[i], uv2?[i]);
                if (!byUv.TryGetValue(k, out var list)) byUv[k] = list = [];
                list.Add(i);
            }
            if (lods.All(l => l.Positions.Length != m.Positions.Count))
                lods.Add(new Lod([.. m.Positions.Select(p => new Vector3(p.X, p.Y, p.Z))], map, uv2 is not null, byUv));
        }
        return lods.Count == 0 ? null : new BaseHeadTemplate([.. lods.OrderByDescending(l => l.Positions.Length)], nets);
    }

    public int[]? Transfer(DecodedMesh m)
    {
        foreach (var lod in _lods)
            if (Transfer(lod, m) is { } map) return map;
        return null;
    }

    private static int[]? Transfer(Lod lod, DecodedMesh m)
    {
        int n = m.Positions.Count, bn = lod.Positions.Length;
        if (n == 0 || n * 100L < bn * 85L || n * 100L > bn * 115L || Uv(m, Uv0Slot) is not { } uv0) return null;
        var uv2 = lod.HasUv2 ? Uv(m, Uv2Slot) : null;
        if (lod.HasUv2 && uv2 is null) return null;
        var map = new int[n];
        int matched = 0, mapped = 0;
        for (int i = 0; i < n; i++)
        {
            map[i] = -1;
            if (!lod.ByUv.TryGetValue(Key(uv0[i], uv2?[i]), out var cands)) continue;
            var p = new Vector3(m.Positions[i].X, m.Positions[i].Y, m.Positions[i].Z);
            int best = cands.Count == 1 ? cands[0] : cands.MinBy(c => Vector3.DistanceSquared(lod.Positions[c], p));
            matched++;
            if (lod.Map[best] >= 0)
            {
                map[i] = lod.Map[best];
                mapped++;
            }
        }
        return matched * 100L < n * 90L || mapped * 2 < matched ? null : map;
    }
}
