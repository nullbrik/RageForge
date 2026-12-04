/* RAGEFORGE - Expression Rig */

using System.Numerics;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Peds;

public sealed class ExpressionRig
{
    public const string JawBone = "FB_Jaw";
    public const float HairBindCell = 0.012f;
    public const float HairBindReach = 0.015f;
    private static readonly string[] FacialHair = ["brow", "lash", "beard", "stubble", "moustache", "mustache", "goatee", "sideburn"];

    public sealed class Target(DecodedMesh mesh, Vector3[] rest)
    {
        public DecodedMesh Mesh { get; } = mesh;
        public Vector3[] Rest { get; } = rest;
        public Dictionary<string, Vector3[]> Keys { get; } = new(StringComparer.Ordinal);
    }

    private sealed record HairBind(Target Hair, Target Head, int[] Anchor);

    private readonly List<Target> _targets;
    private readonly List<HairBind> _hair;
    private Target? _head;
    private int[]? _headMap;

    public IReadOnlyList<Target> Targets => _targets;
    public IReadOnlyList<string> Controls { get; }
    public IReadOnlyList<string> PoseControls { get; }
    public IReadOnlyList<JawKey> Jaw { get; }
    public int BoundHairMeshes => _hair.Count;
    public FaceSolver? Solver { get; private set; }
    public MlpSolver? Neural { get; private set; }

    public IReadOnlyList<uint> ControlHashes =>
        [.. (Solver?.Scheme.FacialControlHashes ?? []).Concat(Neural?.Scheme.FacialControlHashes ?? []).Distinct()];

    public IReadOnlyList<(uint Control, int Axes)> FacialControlAxes =>
        [.. new[] { Solver?.Scheme, Neural?.Scheme }.OfType<ComputeScheme>().SelectMany(s => s.FacialInputs)
            .Where(i => i.Track == FacialControls.FacialTranslation).GroupBy(i => i.Hash).Select(g => (g.Key, g.Max(i => i.Slots.Length)))];

    private ExpressionRig(List<Target> targets, List<HairBind> hair, IReadOnlyList<JawKey> jaw)
    {
        _targets = targets;
        _hair = hair;
        Jaw = jaw;
        var names = targets.SelectMany(t => t.Keys.Keys).Distinct().ToList();
        Controls = [.. names.Where(n => n.StartsWith("face_", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
        PoseControls = [.. names.Where(n => n.StartsWith("pose_", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
    }

    private static Vector3[] Rest(DecodedMesh m) => [.. m.Positions.Select(p => new Vector3(p.X, p.Y, p.Z))];

    public static ExpressionRig? Build(AssembledPed ped, FaceNetworkStore store, Skeleton? rig = null, Func<bool, BaseHeadTemplate?>? baseHead = null)
    {
        var targets = new List<Target>();
        var byMesh = new Dictionary<DecodedMesh, Target>(ReferenceEqualityComparer.Instance);
        Target Of(DecodedMesh m)
        {
            if (!byMesh.TryGetValue(m, out var t))
            {
                byMesh[m] = t = new Target(m, Rest(m));
                targets.Add(t);
            }
            return t;
        }
        List<FaceNetwork>? pose = null;
        string model = ped.Character.Name;
        Target? head = null;
        int[]? headMap = null;
        FaceSolver? solver = null;
        MlpSolver? neural = null;
        (int[]? Map, List<FaceNetwork> Nets, string Source, string? Owner) HeadMap(string name, DecodedMesh m, byte[]? links)
        {
            if (links is not null && FaceGraphs.VertexMap(links, m.Positions.Count) is { } own)
            {
                var nets = store.ForHead(name, model);
                if (nets.Count > 0 || store.NeuralForHead(name) is not null) return (own, nets, name, model);
            }
            if (baseHead is not null && BaseHeadTemplate.FaceGender(name) is { } female && baseHead(female) is { } tpl && tpl.Transfer(m) is { } moved)
                return (moved, [.. tpl.Networks], BaseHeadTemplate.HeadOf(female), null);
            return (null, [], name, model);
        }
        for (int i = 0; i < ped.Pieces.Count && i < ped.Character.Pieces.Count; i++)
        {
            var piece = ped.Character.Pieces[i];
            foreach (var m in ped.Pieces[i])
            {
                if (m.Strands) continue;
                var links = m.Links;
                if (piece.Slot == PedSlot.Head && HeadMap(piece.Name, m, links) is var (map, headNets, source, owner) && map is not null)
                {
                    int top = map.Length == 0 ? -1 : map.Max();
                    if (top < 0) continue;
                    bool lod1 = headNets.Count > 1 && headNets.FirstOrDefault(n => n.Vertices > top) is { } used && !ReferenceEquals(used, headNets[^1]);
                    var keys = FaceGraphs.MorphTargets(headNets, map);
                    var mlp = store.NeuralForHead(source, lod1) is { } nn && nn.Mlp.Vertices > top ? nn : null;
                    if (keys.Count == 0 && mlp is null) continue;
                    var t = Of(m);
                    foreach (var k in keys) t.Keys[k.Name] = k.Offsets;
                    if (head is null || m.Positions.Count > head.Rest.Length)
                    {
                        head = t;
                        headMap = map;
                        solver = keys.Count > 0 ? store.SolverForHead(source, lod1, owner) : null;
                        neural = mlp;
                    }
                }
                else if (links is null)
                {
                    continue;
                }
                else if (FaceGraphs.SurfaceMap(links, m.Positions.Count) is { } surface)
                {
                    var nets = store.ForPart(piece.Name);
                    if (nets.Count == 0) nets = pose ??= [.. store.Named(ped.Character.Name).OrderByDescending(n => n.Outputs)];
                    var keys = FaceGraphs.PoseTargets(nets, surface);
                    if (keys.Count == 0) continue;
                    var t = Of(m);
                    foreach (var k in keys) t.Keys[k.Name] = k.Offsets;
                }
            }
        }
        if (targets.Count == 0) return null;
        var jaw = rig is null ? [] : FollowJaw(ped, rig, targets, Of);
        var faces = targets.Where(t => t.Keys.Keys.Any(k => k.StartsWith("face_", StringComparison.Ordinal))).ToList();
        if (head is not null && !faces.Contains(head)) faces.Add(head);
        var hair = BindFacialHair(ped, faces, Of);
        return new ExpressionRig(targets, hair, jaw) { _head = head, _headMap = headMap, Solver = solver, Neural = neural };
    }

    private static float[]? JawWeights(DecodedMesh m, Skeleton rig, bool[] under)
    {
        if (Anim.Poser.Skin(m, rig) is not { } skin) return null;
        int vc = m.Positions.Count;
        var w = new float[vc];
        bool any = false;
        for (int v = 0; v < vc; v++)
        {
            float on = 0, all = 0;
            for (int k = 0; k < 4; k++)
            {
                float x = skin.Weights[4 * v + k];
                all += x;
                if (x > 0 && skin.Joints[4 * v + k] < under.Length && under[skin.Joints[4 * v + k]]) on += x;
            }
            w[v] = all > 0 ? on / all : 0;
            any |= w[v] > 0;
        }
        return any ? w : null;
    }

    private static List<JawKey> FollowJaw(AssembledPed ped, Skeleton rig, List<Target> targets, Func<DecodedMesh, Target> of)
    {
        int jaw = -1;
        for (int i = 0; i < rig.Bones.Count; i++)
            if (rig.Bones[i].Name.Equals(JawBone, StringComparison.OrdinalIgnoreCase)) { jaw = i; break; }
        if (jaw < 0) return [];
        var under = new bool[rig.Bones.Count];
        for (int i = 0; i < under.Length; i++)
        {
            int b = i;
            for (int guard = 0; b >= 0 && guard < 256; guard++)
            {
                if (b == jaw) { under[i] = true; break; }
                int parent = rig.Bones[b].Parent;
                if (parent == b) break;
                b = parent;
            }
        }
        var pivot = rig.Bones[jaw].Bind.Translation;
        var head = targets.Where(t => t.Keys.Keys.Any(k => k.StartsWith("face_", StringComparison.Ordinal))).MaxBy(t => t.Rest.Length);
        if (head is null) return [];
        var weights = new Dictionary<DecodedMesh, float[]>(ReferenceEqualityComparer.Instance);
        foreach (var m in ped.Meshes)
            if (!m.Strands && JawWeights(m, rig, under) is { } w) weights[m] = w;
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var (m, w) in weights)
        {
            if (ReferenceEquals(m, head.Mesh)) continue;
            for (int v = 0; v < w.Length; v++)
                if (w[v] > 0.5f)
                {
                    var p = new Vector3(m.Positions[v].X, m.Positions[v].Y, m.Positions[v].Z);
                    lo = Vector3.Min(lo, p);
                    hi = Vector3.Max(hi, p);
                }
        }
        if (lo.X > hi.X) return [];
        var headJaw = weights.GetValueOrDefault(head.Mesh) ?? new float[head.Rest.Length];
        var faceKeys = head.Keys.Where(k => k.Key.StartsWith("face_", StringComparison.Ordinal)).Select(k => new ShapeKey(k.Key, k.Value)).ToList();
        var keys = JawKeys.FitKeys(pivot, head.Rest, headJaw, faceKeys, lo, hi);
        foreach (var (m, w) in weights)
        {
            var t = of(m);
            foreach (var k in keys)
            {
                var d = JawKeys.Offsets(k, pivot, t.Rest, w);
                if (t.Keys.TryGetValue(k.Name, out var existing) && existing.Length == d.Length)
                    for (int v = 0; v < d.Length; v++) existing[v] += d[v];
                else
                    t.Keys[k.Name] = d;
            }
        }
        return keys;
    }

    private static List<HairBind> BindFacialHair(AssembledPed ped, List<Target> heads, Func<DecodedMesh, Target> of)
    {
        var binds = new List<HairBind>();
        if (heads.Count == 0) return binds;
        var head = heads.MaxBy(t => t.Rest.Length)!;
        var grid = new Dictionary<(int, int, int), List<int>>();
        static (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X / HairBindCell), (int)MathF.Floor(p.Y / HairBindCell), (int)MathF.Floor(p.Z / HairBindCell));
        var driven = new bool[head.Rest.Length];
        foreach (var k in head.Keys.Values)
            for (int v = 0; v < driven.Length; v++)
                driven[v] |= k[v] != Vector3.Zero;
        if (head.Keys.Count == 0) Array.Fill(driven, true);
        for (int v = 0; v < head.Rest.Length; v++)
        {
            if (!driven[v]) continue;
            var c = Cell(head.Rest[v]);
            if (!grid.TryGetValue(c, out var list)) grid[c] = list = [];
            list.Add(v);
        }
        for (int i = 0; i < ped.Pieces.Count && i < ped.Character.Pieces.Count; i++)
        {
            string name = ped.Character.Pieces[i].Name;
            if (!FacialHair.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
            foreach (var m in ped.Pieces[i])
            {
                if (ReferenceEquals(m, head.Mesh)) continue;
                var anchor = new int[m.Positions.Count];
                int bound = 0;
                for (int v = 0; v < anchor.Length; v++)
                {
                    var p = new Vector3(m.Positions[v].X, m.Positions[v].Y, m.Positions[v].Z);
                    var (cx, cy, cz) = Cell(p);
                    int best = -1;
                    float bestD = HairBindReach * HairBindReach;
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dz = -1; dz <= 1; dz++)
                                if (grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var list))
                                    foreach (int h in list)
                                    {
                                        float d = Vector3.DistanceSquared(p, head.Rest[h]);
                                        if (d < bestD) (bestD, best) = (d, h);
                                    }
                    anchor[v] = best;
                    if (best >= 0) bound++;
                }
                if (bound > 0) binds.Add(new HairBind(of(m), head, anchor));
            }
        }
        return binds;
    }

    public Dictionary<string, float> Weights(IReadOnlyDictionary<uint, Vector2> controls)
    {
        var result = new Dictionary<string, float>(StringComparer.Ordinal);
        if (Solver is null) return result;
        var w = Solver.Evaluate(controls);
        for (int i = 0; i < w.Length; i++)
            if (w[i] != 0) result[FaceGraphs.ControlName(i)] = w[i];
        return result;
    }

    public IEnumerable<(DecodedMesh Mesh, Vec3[] Positions)> Evaluate(IReadOnlyDictionary<string, float> weights, IReadOnlyDictionary<uint, Vector2>? controls = null)
    {
        var all = new Dictionary<string, float>(weights, StringComparer.Ordinal);
        if (controls is { Count: > 0 })
            foreach (var (name, w) in Weights(controls)) all[name] = all.GetValueOrDefault(name) + w;
        var offsets = new Dictionary<Target, Vector3[]>(ReferenceEqualityComparer.Instance);
        foreach (var t in _targets)
        {
            var d = new Vector3[t.Rest.Length];
            foreach (var (name, w) in all)
                if (w != 0 && t.Keys.TryGetValue(name, out var key))
                    for (int v = 0; v < d.Length; v++) d[v] += w * key[v];
            offsets[t] = d;
        }
        if (controls is { Count: > 0 } && Neural is { } mlp && _head is { } head && _headMap is { } map)
        {
            var moved = mlp.Evaluate(controls);
            var d = offsets[head];
            for (int v = 0; v < d.Length && v < map.Length; v++)
                if (map[v] >= 0 && map[v] < moved.Length) d[v] += moved[map[v]];
        }
        foreach (var b in _hair)
        {
            var d = offsets[b.Hair];
            var hd = offsets[b.Head];
            for (int v = 0; v < d.Length; v++)
                if (b.Anchor[v] >= 0) d[v] += hd[b.Anchor[v]];
        }
        foreach (var (t, d) in offsets)
        {
            var p = new Vec3[t.Rest.Length];
            for (int v = 0; v < p.Length; v++)
            {
                var q = t.Rest[v] + d[v];
                p[v] = new Vec3(q.X, q.Y, q.Z);
            }
            yield return (t.Mesh, p);
        }
    }

    public IReadOnlyList<ShapeKey> KeysOf(DecodedMesh m)
    {
        var t = _targets.FirstOrDefault(x => ReferenceEquals(x.Mesh, m));
        return t is null ? [] : [.. t.Keys.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => new ShapeKey(k.Key, k.Value))];
    }
}
