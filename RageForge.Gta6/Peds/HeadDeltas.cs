/* RAGEFORGE - Head Deltas */

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Peds;

public sealed record HeadDelta(IndexEntry Entry, uint BaseHash, int Capacity);

public sealed class HeadDeltaRow(IndexEntry entry, string @class, int lod, int vertices, string @base)
{
    public IndexEntry Entry { get; } = entry;
    public string Class { get; } = @class;
    public int Lod { get; } = lod;
    public int Vertices { get; } = vertices;
    public string Base { get; } = @base;
    public string? Head { get; set; }
    public (float Median, float Max)? ErrorMicrons { get; set; }
    public string?[] Between { get; set; } = [null, null];
    public string? HeadByOrder { get; set; }
}

public sealed record HeadMesh(List<Vec3> Positions, List<Vec2> Uv, List<uint> Indices);

public sealed partial class HeadDeltas
{
    public const int MinSys = 0x90;
    public const int MaxSys = 0x200;
    public const ulong DescriptorPointer = 0x5000_0070;
    public const uint DescriptorFlags = 0x1601;
    public const ulong GfxPointer = 0x6000_0000;
    public const int BaseHashAt = 0x58;
    public const int SizeAt = 0x78;
    public const int Header = 0x20;
    public const ulong MaxEntrySize = 0x40000;
    private const int UvSlot = 3;
    private const int ReferenceHeads = 3;
    private const int SampleVertices = 64;

    [GeneratedRegex(@"^head_([a-z]+\d)_base_000_([a-z])_full$")]
    private static partial Regex BaseName();

    [GeneratedRegex(@"^head_([a-z]+\d)_([a-z]+)_(\d+)_([a-z])_full$")]
    private static partial Regex HeadName();

    private readonly Dictionary<(string Class, int Vertices), int[]> _orders;
    private readonly Dictionary<(string Class, int Vertices), (IndexEntry Entry, HeadMesh Mesh)> _bases;

    private HeadDeltas(List<HeadDeltaRow> rows, Dictionary<(string, int), int[]> orders, Dictionary<(string, int), (IndexEntry, HeadMesh)> bases)
    {
        Rows = rows;
        _orders = orders;
        _bases = bases;
    }

    public IReadOnlyList<HeadDeltaRow> Rows { get; }

    public static bool IsDelta(ReadOnlySpan<byte> sys) =>
        sys.Length is >= MinSys and <= MaxSys && U64(sys, 0x10) == DescriptorPointer && U32(sys, 0x80) == DescriptorFlags && U64(sys, 0x88) == GfxPointer && U32(sys, BaseHashAt) != 0;

    public static int Capacity(ReadOnlySpan<byte> sys) => Math.Max((int)U32(sys, SizeAt) * 4 - Header, 0) / 8;

    public static Vec3[]? Decode(ReadOnlySpan<byte> gfx, int count)
    {
        if (gfx.Length < Header || (gfx.Length - Header) / 8 < count) return null;
        float bx = F32(gfx, 4), by = F32(gfx, 8), bz = F32(gfx, 12), sx = F32(gfx, 0x10), sy = F32(gfx, 0x14), sz = F32(gfx, 0x18);
        var result = new Vec3[count];
        for (int i = 0; i < count; i++)
        {
            ulong q = U64(gfx, Header + 8 * i);
            result[i] = new Vec3((((q >> 16) & 0xffff) << 8 | (q & 0xff)) * sx + bx, (((q >> 32) & 0xffff) << 8 | ((q >> 8) & 0xff)) * sy + by, (q >> 48) * sz + bz);
        }
        return result;
    }

    private static float F32(ReadOnlySpan<byte> b, int o) => BitConverter.UInt32BitsToSingle(U32(b, o));

    private static uint U32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);

    private static ulong U64(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt64LittleEndian(b[o..]);

    private static float Dist2(Vec3 a, Vec3 b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z);

    public static List<HeadMesh> Meshes(RageResource r)
    {
        var result = new List<HeadMesh>();
        foreach (var m in Drawable.ExtractMeshes(r, null, null, false))
            if (m.Uvs.FirstOrDefault(u => u.Slot == UvSlot).Uv is { } uv && uv.Count == m.Positions.Count) result.Add(new HeadMesh(m.Positions, uv, m.Indices));
        return result;
    }

    private static (long, long) UvKey(Vec2 u) => ((long)MathF.Round(u.U * 1e5f), (long)MathF.Round(u.V * 1e5f));

    public static Vec3?[] Offsets(HeadMesh baseMesh, HeadMesh head)
    {
        var byUv = new Dictionary<(long, long), List<int>>();
        for (int i = 0; i < head.Uv.Count; i++)
        {
            var k = UvKey(head.Uv[i]);
            if (!byUv.TryGetValue(k, out var list)) byUv[k] = list = [];
            list.Add(i);
        }
        var result = new Vec3?[baseMesh.Positions.Count];
        for (int j = 0; j < result.Length; j++)
        {
            if (!byUv.TryGetValue(UvKey(baseMesh.Uv[j]), out var c)) continue;
            var p = baseMesh.Positions[j];
            int best = c.MinBy(i => Dist2(head.Positions[i], p));
            var q = head.Positions[best];
            var d = new Vec3(q.X - p.X, q.Y - p.Y, q.Z - p.Z);
            if (MathF.Abs(d.X) < 0.05f && MathF.Abs(d.Y) < 0.05f && MathF.Abs(d.Z) < 0.05f) result[j] = d;
        }
        return result;
    }

    public static int[] Order(IReadOnlyList<Vec3?[]> references, IReadOnlyList<Vec3[]> deltas)
    {
        int v = references[0].Length;
        var order = new int[v];
        Parallel.For(0, v, j =>
        {
            float best = float.MaxValue;
            int at = 0;
            for (int s = 0; s < v; s++)
            {
                float e = 0;
                for (int k = 0; k < references.Count; k++) e += Dist2(references[k][j]!.Value, deltas[k][s]);
                if (e < best) (best, at) = (e, s);
            }
            order[j] = at;
        });
        return order;
    }

    public static List<HeadDelta> List(string root, IReadOnlyList<IndexEntry> index)
    {
        string path = Path.Combine(root, "packs.rpf");
        var found = new ConcurrentBag<HeadDelta>();
        if (!File.Exists(path)) return [];
        var candidates = index.Where(e => e.Archive == "packs.rpf" && e.Tag is null && e.Kind == ResourceKind.RageObj && e.Size < MaxEntrySize).ToList();
        Parallel.ForEach(candidates, () => RageResource.OpenShared(path), (e, _, fs) =>
        {
            try
            {
                var r = e.Load(fs, withGfx: false);
                if (IsDelta(r.Sys)) found.Add(new HeadDelta(e, r.U32(BaseHashAt), Capacity(r.Sys)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
            return fs;
        }, fs => fs.Dispose());
        return [.. found.OrderBy(d => d.Entry.Offset)];
    }

    public static HeadDeltas Match(string root, IReadOnlyList<IndexEntry> index, Action<string>? progress = null)
    {
        var deltas = List(root, index);
        progress?.Invoke($"{deltas.Count} deltas");
        var byName = index.Where(e => e.Tag == "dr").GroupBy(e => e.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.ToList());
        var bases = new Dictionary<uint, (string Class, string Name)>();
        foreach (var n in byName.Keys)
            if (BaseName().Match(n) is { Success: true } m) bases[Joaat.Hash(n)] = (m.Groups[1].Value, n);
        var votes = new Dictionary<uint, Dictionary<string, int>>();
        string? last = null;
        foreach (var d in deltas)
        {
            if (bases.TryGetValue(d.BaseHash, out var b)) last = b.Class;
            else if (last is not null)
            {
                if (!votes.TryGetValue(d.BaseHash, out var v)) votes[d.BaseHash] = v = [];
                v[last] = v.GetValueOrDefault(last) + 1;
            }
        }
        string? ClassOf(uint h) => bases.TryGetValue(h, out var b) ? b.Class : votes.TryGetValue(h, out var v) ? v.MaxBy(x => x.Value).Key : null;
        RageResource? Load(IndexEntry e)
        {
            try { return e.Load(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException) { return null; }
        }
        var baseMeshes = new Dictionary<string, List<(IndexEntry Entry, string Name, HeadMesh Mesh)>>();
        foreach (var (cls, name) in bases.Values)
            foreach (var e in byName[name])
                if (Load(e) is { } r)
                    foreach (var m in Meshes(r))
                    {
                        if (!baseMeshes.TryGetValue(cls, out var list)) baseMeshes[cls] = list = [];
                        list.Add((e, name, m));
                    }
        foreach (var list in baseMeshes.Values) list.Sort((a, b) => b.Mesh.Positions.Count.CompareTo(a.Mesh.Positions.Count));
        var groups = new Dictionary<(string Class, int Vertices), List<int>>();
        for (int i = 0; i < deltas.Count; i++)
        {
            if (ClassOf(deltas[i].BaseHash) is not { } cls || !baseMeshes.TryGetValue(cls, out var ms)) continue;
            int cap = deltas[i].Capacity;
            var fit = ms.FirstOrDefault(m => m.Mesh.Positions.Count <= cap && cap - m.Mesh.Positions.Count < 16);
            if (fit.Mesh is null) continue;
            var key = (cls, fit.Mesh.Positions.Count);
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = [];
            g.Add(i);
        }
        var headsOf = new Dictionary<string, List<string>>();
        foreach (var n in byName.Keys)
            if (HeadName().Match(n) is { Success: true } m && m.Groups[2].Value != "base")
            {
                if (!headsOf.TryGetValue(m.Groups[1].Value, out var list)) headsOf[m.Groups[1].Value] = list = [];
                list.Add(n);
            }
        foreach (var list in headsOf.Values) list.Sort(StringComparer.Ordinal);
        var rows = new Dictionary<IndexEntry, HeadDeltaRow>(ReferenceEqualityComparer.Instance);
        var orders = new Dictionary<(string, int), int[]>();
        var used = new Dictionary<(string, int), (IndexEntry, HeadMesh)>();
        int done = 0;
        foreach (var key in groups.Keys.OrderBy(k => k.Class, StringComparer.Ordinal).ThenBy(k => k.Vertices))
        {
            progress?.Invoke($"{key.Class} {key.Vertices} vertices ({++done}/{groups.Count})");
            var (cls, v) = key;
            var idx = groups[key];
            var ms = baseMeshes[cls];
            int lod = ms.FindIndex(m => m.Mesh.Positions.Count == v);
            var bm = ms[lod];
            used[key] = (bm.Entry, bm.Mesh);
            var dec = new Vec3[]?[idx.Count];
            Parallel.For(0, idx.Count, k =>
            {
                if (Load(deltas[idx[k]].Entry) is { } r) dec[k] = Decode(r.Gfx, v);
            });
            var names = headsOf.GetValueOrDefault(cls) ?? [];
            var headOffsets = new (string Name, Vec3?[] Off)?[names.Count];
            Parallel.For(0, names.Count, h =>
            {
                foreach (var e in byName[names[h]])
                    if (Load(e) is { } r && Meshes(r).FirstOrDefault(m => m.Positions.Count == v) is { } mesh)
                    {
                        headOffsets[h] = (names[h], Offsets(bm.Mesh, mesh));
                        return;
                    }
            });
            var heads = headOffsets.OfType<(string Name, Vec3?[] Off)>().ToList();
            static (int, int, int) Q(Vec3 d) => ((int)MathF.Round(d.X * 5e4f), (int)MathF.Round(d.Y * 5e4f), (int)MathF.Round(d.Z * 5e4f));
            var refs = new List<(int Head, int Delta)>();
            for (int hi = 0; hi < heads.Count && refs.Count < ReferenceHeads; hi++)
            {
                if (heads[hi].Off.Any(o => o is null)) continue;
                var want = new Dictionary<(int, int, int), int>();
                foreach (var o in heads[hi].Off) want[Q(o!.Value)] = want.GetValueOrDefault(Q(o!.Value)) + 1;
                var best = Enumerable.Range(0, dec.Length).AsParallel().Where(k => dec[k] is not null).Select(k =>
                {
                    var w = new Dictionary<(int, int, int), int>(want);
                    int hit = 0;
                    foreach (var x in dec[k]!)
                        if (w.TryGetValue(Q(x), out int c) && c > 0)
                        {
                            w[Q(x)] = c - 1;
                            hit++;
                        }
                    return (Hit: hit, K: k);
                }).DefaultIfEmpty((Hit: -1, K: -1)).Max();
                if (best.Hit * 10 >= v * 6 && !refs.Exists(r => r.Delta == best.K)) refs.Add((hi, best.K));
            }
            foreach (int i in idx) rows[deltas[i].Entry] = new HeadDeltaRow(deltas[i].Entry, cls, lod, v, bm.Name);
            if (refs.Count == 0) continue;
            var order = Order([.. refs.Select(r => heads[r.Head].Off)], [.. refs.Select(r => dec[r.Delta]!)]);
            var sample = Enumerable.Range(0, v)
                .Select(j => (Score: refs.Sum(r => { var d = dec[r.Delta]![order[j]]; return MathF.Abs(d.X) + MathF.Abs(d.Y) + MathF.Abs(d.Z); }), J: j))
                .OrderByDescending(x => x.Score).Take(SampleVertices).Select(x => x.J).ToArray();
            var candidates = new List<int>[heads.Count];
            Parallel.For(0, heads.Count, hi =>
            {
                var off = heads[hi].Off;
                var points = sample.Where(j => off[j] is not null).ToArray();
                candidates[hi] = [];
                if (points.Length < 16) return;
                for (int k = 0; k < dec.Length; k++)
                {
                    if (dec[k] is not { } d) continue;
                    float e = points.Sum(j => Dist2(off[j]!.Value, d[order[j]])) / points.Length;
                    if (MathF.Sqrt(e) <= 5e-5f) candidates[hi].Add(k);
                }
            });
            var headOf = new Dictionary<int, (string Name, (float, float) Error)>();
            for (int hi = 0; hi < heads.Count; hi++)
            {
                int k = candidates[hi].FirstOrDefault(c => !headOf.ContainsKey(c), -1);
                if (k < 0) continue;
                var off = heads[hi].Off;
                var d = dec[k]!;
                var errs = Enumerable.Range(0, v).Where(j => off[j] is not null).Select(j => MathF.Sqrt(Dist2(off[j]!.Value, d[order[j]])) * 1e6f).Order().ToArray();
                headOf[k] = (heads[hi].Name, (errs[errs.Length / 2], errs[^1]));
            }
            for (int k = 0; k < idx.Count; k++)
                if (headOf.TryGetValue(k, out var h))
                {
                    var row = rows[deltas[idx[k]].Entry];
                    row.Head = h.Name;
                    row.ErrorMicrons = h.Error;
                }
            orders[key] = order;
        }
        var ordered = deltas.Select(d => rows.GetValueOrDefault(d.Entry)).OfType<HeadDeltaRow>().ToList();
        Neighbours(ordered, headsOf);
        return new HeadDeltas(ordered, orders, used);
    }

    public static void Neighbours(List<HeadDeltaRow> rows, IReadOnlyDictionary<string, List<string>> headsOf)
    {
        var lastHead = new Dictionary<(string, int), string>();
        foreach (var r in rows)
        {
            var k = (r.Class, r.Vertices);
            if (r.Head is { } h) lastHead[k] = h;
            else r.Between[0] = lastHead.GetValueOrDefault(k);
        }
        var nextHead = new Dictionary<(string, int), string>();
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            var r = rows[i];
            var k = (r.Class, r.Vertices);
            if (r.Head is { } h) nextHead[k] = h;
            else r.Between[1] = nextHead.GetValueOrDefault(k);
        }
        foreach (var seq in rows.Select((r, i) => (r, i)).GroupBy(x => (x.r.Class, x.r.Lod)).Where(g => g.Key.Lod != 0))
        {
            var ix = seq.Select(x => x.i).ToList();
            var names = headsOf.GetValueOrDefault(seq.Key.Class) ?? [];
            var matched = ix.Select(i => rows[i].Head).OfType<string>().ToHashSet(StringComparer.Ordinal);
            int k = 0;
            while (k < ix.Count)
            {
                if (rows[ix[k]].Head is not null)
                {
                    k++;
                    continue;
                }
                int start = k;
                while (k < ix.Count && rows[ix[k]].Head is null) k++;
                string? prev = start > 0 ? rows[ix[start - 1]].Head : null;
                string? next = k < ix.Count ? rows[ix[k]].Head : null;
                var gap = names.Where(n => !matched.Contains(n) && (prev is null || string.CompareOrdinal(n, prev) > 0) && (next is null || string.CompareOrdinal(n, next) < 0)).ToList();
                if (gap.Count == k - start)
                    for (int t = 0; t < gap.Count; t++) rows[ix[start + t]].HeadByOrder = gap[t];
            }
        }
        for (int i = 0; i + 1 < rows.Count; i++)
            if (rows[i].Lod == 0 && rows[i].Head is null && rows[i + 1].Lod == 1 && rows[i + 1].Class == rows[i].Class)
            {
                rows[i].HeadByOrder = rows[i + 1].Head ?? rows[i + 1].HeadByOrder;
                rows[i].Between = rows[i + 1].Between;
            }
    }

    public (IndexEntry Base, HeadMesh Mesh)? Rebuild(string root, HeadDeltaRow row)
    {
        var key = (row.Class, row.Vertices);
        if (!_orders.TryGetValue(key, out var order) || !_bases.TryGetValue(key, out var b)) return null;
        Vec3[]? d;
        try { d = Decode(row.Entry.Load(Path.Combine(root, row.Entry.Archive)).Gfx, row.Vertices); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException) { return null; }
        if (d is null) return null;
        return (b.Entry, Apply(b.Mesh, d, order));
    }

    public static HeadMesh Apply(HeadMesh baseMesh, IReadOnlyList<Vec3> delta, IReadOnlyList<int> order)
    {
        var positions = new List<Vec3>(baseMesh.Positions.Count);
        for (int j = 0; j < baseMesh.Positions.Count; j++)
        {
            var p = baseMesh.Positions[j];
            var q = delta[order[j]];
            positions.Add(new Vec3(p.X + q.X, p.Y + q.Y, p.Z + q.Z));
        }
        return new HeadMesh(positions, baseMesh.Uv, baseMesh.Indices);
    }
}
