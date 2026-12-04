/* RAGEFORGE - Poser */

using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Anim;

public sealed class Poser
{
    private sealed record Target(DecodedMesh Mesh, Vec3[] Positions, Vec3[]? Normals, int[] Joints, float[] Weights);

    private readonly Skeleton _rig;
    private readonly Matrix4x4[] _inverseBind;
    private readonly BoneLocal[] _rest;
    private readonly BoneLocal[] _model;
    private readonly int[] _parent;
    private readonly BoneLocal?[] _attached;
    private readonly List<Target> _targets;
    private readonly Matrix4x4[] _world;
    private readonly Matrix4x4[] _skin;
    private SampledChannel?[] _rotation = [];
    private SampledChannel?[] _translation = [];
    private SampledTrack?[] _scale = [];
    private BoneLocal?[] _shape = [];
    private BoneLocal?[] _face = [];
    private Quaternion?[] _turns = [];

    public int SkinnedMeshes => _targets.Count;
    public float Duration { get; private set; }

    private Poser(Skeleton rig, List<Target> targets)
    {
        _rig = rig;
        _targets = targets;
        int n = rig.Bones.Count;
        _inverseBind = new Matrix4x4[n];
        _rest = new BoneLocal[n];
        _model = new BoneLocal[n];
        _world = new Matrix4x4[n];
        _skin = new Matrix4x4[n];
        for (int i = 0; i < n; i++)
        {
            var b = rig.Bones[i];
            _inverseBind[i] = Matrix4x4.Invert(b.Bind, out var inv) ? inv : Matrix4x4.Identity;
            _rest[i] = new BoneLocal(b.Translation, b.Rotation, b.Scale);
        }
        (_parent, _attached) = Hierarchy(rig);
    }

    public static (int[] Parent, BoneLocal?[] Attached) Hierarchy(Skeleton rig)
    {
        int n = rig.Bones.Count;
        var parent = new int[n];
        var attached = new BoneLocal?[n];
        for (int i = 0; i < n; i++) parent[i] = rig.Bones[i].Parent;
        if (rig.IndexOf(Joaat.Hash(HeadScaleBone)) is not { } head) return (parent, attached);
        foreach (var name in Earrings)
            if (rig.IndexOf(Joaat.Hash(name)) is { } e && head < e && parent[e] == parent[head]
                && Matrix4x4.Invert(rig.Bones[head].Bind, out var inv) && Matrix4x4.Decompose(rig.Bones[e].Bind * inv, out var sc, out var q, out var t))
            {
                parent[e] = head;
                attached[e] = new BoneLocal(t, Quaternion.Normalize(q), sc);
            }
        return (parent, attached);
    }

    public const string HeadScaleBone = "BM_Head";
    public static readonly string[] Earrings = ["FB_Earring_L_Root", "FB_Earring_R_Root"];

    public static BoneLocal Compose(BoneLocal parent, BoneLocal local) => new(
        parent.Translation + RigProgram.Rotate(parent.Rotation, parent.Scale * local.Translation),
        RigProgram.Mul(parent.Rotation, local.Rotation),
        parent.Scale * local.Scale);

    public static Matrix4x4 Matrix(BoneLocal m) =>
        Matrix4x4.CreateScale(m.Scale) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(m.Rotation)) * Matrix4x4.CreateTranslation(m.Translation);

    public void Shape(IReadOnlyDictionary<int, BoneLocal> locals)
    {
        int n = _rig.Bones.Count;
        _shape = new BoneLocal?[n];
        for (int i = 0; i < n; i++)
        {
            var b = _rig.Bones[i];
            if (locals.TryGetValue(i, out var l)) _shape[i] = l;
        }
        Restore();
    }

    public void Turn(IReadOnlyDictionary<int, Quaternion> turns)
    {
        int n = _rig.Bones.Count;
        _turns = new Quaternion?[n];
        foreach (var (i, q) in turns)
            if (i >= 0 && i < n) _turns[i] = q;
        Restore();
    }

    public void Face(IReadOnlyDictionary<int, BoneLocal> locals)
    {
        _face = new BoneLocal?[_rig.Bones.Count];
        foreach (var (i, l) in locals)
            if (i >= 0 && i < _face.Length) _face[i] = l;
        Restore();
    }

    private BoneLocal? Layer(int i) => i < _face.Length && _face[i] is { } f ? f : i < _shape.Length ? _shape[i] : null;

    public IReadOnlyDictionary<uint, BoneLocal> Locals()
    {
        var map = new Dictionary<uint, BoneLocal>();
        for (int i = 0; i < _rig.Bones.Count; i++)
        {
            var b = _rig.Bones[i];
            uint h = string.IsNullOrEmpty(b.Name) ? b.NameHash : Joaat.Hash(b.Name);
            map.TryAdd(h, i < _shape.Length && _shape[i] is { } s ? s : new BoneLocal(b.Translation, b.Rotation, b.Scale));
        }
        return map;
    }

    private void Restore()
    {
        for (int i = 0; i < _rig.Bones.Count; i++)
        {
            var b = _rig.Bones[i];
            var shape = Layer(i);
            var rotation = shape?.Rotation ?? b.Rotation;
            if (i < _turns.Length && _turns[i] is { } t) rotation = Quaternion.Normalize(RigProgram.Mul(rotation, t));
            _rest[i] = new BoneLocal(shape?.Translation ?? b.Translation, rotation, shape?.Scale ?? b.Scale);
        }
    }

    public Skeleton Rig => _rig;

    public IReadOnlyList<Matrix4x4> Skinning => _skin;

    public IReadOnlyList<Matrix4x4> Worlds => _world;

    public static Poser? Create(IReadOnlyList<DecodedMesh> meshes, IReadOnlyList<Skeleton> rigs)
    {
        Poser? best = null;
        foreach (var rig in rigs)
        {
            var targets = new List<Target>();
            foreach (var m in meshes)
                if (Bind(m, rig) is { } t) targets.Add(t);
            if (targets.Count > (best?._targets.Count ?? 0)) best = new Poser(rig, targets);
        }
        return best;
    }

    private static Target? Bind(DecodedMesh m, Skeleton rig, bool ownSkeleton = false)
    {
        int vc = m.Positions.Count;
        if (ownSkeleton && (m.Joints is null || m.Weights is null))
        {
            var rigidJoints = new int[4 * vc];
            var rigidWeights = new float[4 * vc];
            for (int v = 0; v < vc; v++) rigidWeights[4 * v] = 1;
            return new Target(m, [.. m.Positions], m.Normals is { } rn && rn.Count == vc ? [.. rn] : null, rigidJoints, rigidWeights);
        }
        if (m.Joints is not { } joints || m.Weights is not { } weights) return null;
        var palette = m.BonePalette;
        if (palette is null && !ownSkeleton) return null;
        if (joints.Length < 4 * vc || weights.Length < 4 * vc) return null;
        var outJoints = new int[4 * vc];
        var outWeights = new float[4 * vc];
        for (int v = 0; v < vc; v++)
        {
            int sum = 0;
            for (int k = 0; k < 4; k++) sum += weights[4 * v + k];
            for (int k = 0; k < 4; k++)
            {
                int i = 4 * v + k;
                if (weights[i] == 0 || sum == 0) continue;
                if (palette is null)
                {
                    if (joints[i] >= rig.Bones.Count) return null;
                    outJoints[i] = joints[i];
                }
                else
                {
                    if (joints[i] >= palette.Length || rig.IndexOf(palette[joints[i]]) is not { } bone) return null;
                    outJoints[i] = bone;
                }
                outWeights[i] = weights[i] / (float)sum;
            }
        }
        return new Target(m, [.. m.Positions], m.Normals is { } n && n.Count == vc ? [.. n] : null, outJoints, outWeights);
    }

    public bool Rebase(DecodedMesh mesh, IReadOnlyList<Vec3> rest)
    {
        foreach (var t in _targets)
            if (ReferenceEquals(t.Mesh, mesh) && t.Positions.Length == rest.Count)
            {
                for (int v = 0; v < rest.Count; v++) t.Positions[v] = rest[v];
                return true;
            }
        return false;
    }

    public static (ushort[] Joints, float[] Weights)? Skin(DecodedMesh m, Skeleton rig, bool ownSkeleton = false) =>
        Bind(m, rig, ownSkeleton) is { } t ? ([.. t.Joints.Select(j => (ushort)j)], t.Weights) : null;

    public void Play(Clip clip)
    {
        int n = _rig.Bones.Count;
        _rotation = new SampledChannel?[n];
        _translation = new SampledChannel?[n];
        Duration = 0;
        foreach (var c in ClipSampler.Sample(clip, _rig))
        {
            (c.Rotation ? _rotation : _translation)[c.Bone] = c;
            Duration = MathF.Max(Duration, c.Times[^1]);
        }
        _scale = new SampledTrack?[n];
        foreach (var s in ClipSampler.SampleScale(clip))
            if (_rig.IndexOf(s.Bone) is { } bone)
            {
                _scale[bone] = s;
                Duration = MathF.Max(Duration, s.Times[^1]);
            }
    }

    public void Rest()
    {
        _rotation = [];
        _translation = [];
        _scale = [];
        Apply(-1);
    }

    private static (int A, int B, float T) Find(float[] times, float t)
    {
        if (t <= times[0]) return (0, 0, 0);
        if (t >= times[^1]) return (times.Length - 1, times.Length - 1, 0);
        int hi = Array.BinarySearch(times, t);
        if (hi >= 0) return (hi, hi, 0);
        hi = ~hi;
        int lo = hi - 1;
        return (lo, hi, (t - times[lo]) / MathF.Max(times[hi] - times[lo], 1e-6f));
    }

    private BoneLocal Animated(int i, float t)
    {
        var b = _rig.Bones[i];
        bool scaled = i < _scale.Length && _scale[i] is not null;
        if (t < 0 || (_rotation.Length == 0 || _rotation[i] is null) && (_translation.Length == 0 || _translation[i] is null) && !scaled) return _rest[i];
        var shape = Layer(i);
        var rotation = shape?.Rotation ?? b.Rotation;
        var translation = shape?.Translation ?? b.Translation;
        if (_rotation[i] is { } r)
        {
            var (a, c, k) = Find(r.Times, t);
            var qa = new Quaternion(r.Values[a].X, r.Values[a].Y, r.Values[a].Z, r.Values[a].W);
            var qc = new Quaternion(r.Values[c].X, r.Values[c].Y, r.Values[c].Z, r.Values[c].W);
            rotation = Quaternion.Normalize(Quaternion.Slerp(qa, qc, k));
        }
        if (_translation[i] is { } tr)
        {
            var (a, c, k) = Find(tr.Times, t);
            translation = Vector3.Lerp(new Vector3(tr.Values[a].X, tr.Values[a].Y, tr.Values[a].Z), new Vector3(tr.Values[c].X, tr.Values[c].Y, tr.Values[c].Z), k);
        }
        if (i < _turns.Length && _turns[i] is { } turn) rotation = Quaternion.Normalize(RigProgram.Mul(rotation, turn));
        var scale = shape?.Scale ?? b.Scale;
        if (scaled && ClipSampler.Evaluate(_scale[i]!, t) is var sv) scale = new Vector3(sv.X, sv.Y, sv.Z);
        return new BoneLocal(translation, rotation, scale);
    }

    public void Apply(float time)
    {
        int n = _rig.Bones.Count;
        var done = new bool[n];
        for (int i = 0; i < n; i++) World(i, time, done);
        for (int i = 0; i < n; i++) _skin[i] = _inverseBind[i] * _world[i];
        Parallel.ForEach(_targets, target =>
        {
            var positions = target.Mesh.Positions;
            var normals = target.Normals is not null ? target.Mesh.Normals : null;
            for (int v = 0; v < target.Positions.Length; v++)
            {
                var p = new Vector3(target.Positions[v].X, target.Positions[v].Y, target.Positions[v].Z);
                var nrm = target.Normals is { } tn ? new Vector3(tn[v].X, tn[v].Y, tn[v].Z) : Vector3.Zero;
                Vector3 sp = Vector3.Zero, sn = Vector3.Zero;
                float total = 0;
                for (int k = 0; k < 4; k++)
                {
                    float w = target.Weights[4 * v + k];
                    if (w == 0) continue;
                    var m = _skin[target.Joints[4 * v + k]];
                    sp += w * Vector3.Transform(p, m);
                    sn += w * Vector3.TransformNormal(nrm, m);
                    total += w;
                }
                if (total == 0) continue;
                positions[v] = new Vec3(sp.X, sp.Y, sp.Z);
                if (normals is not null && sn.LengthSquared() > 1e-12f)
                {
                    sn = Vector3.Normalize(sn);
                    normals[v] = new Vec3(sn.X, sn.Y, sn.Z);
                }
            }
        });
    }

    private void World(int i, float time, bool[] done)
    {
        if (done[i]) return;
        int parent = _parent[i];
        var local = _attached[i] is { } a && Layer(i) is null && (_rotation.Length == 0 || _rotation[i] is null) && (_translation.Length == 0 || _translation[i] is null) ? a : Animated(i, time);
        if (parent >= 0 && parent < done.Length && parent != i)
        {
            done[i] = true;
            World(parent, time, done);
            _model[i] = Compose(_model[parent], local);
        }
        else
        {
            _model[i] = local;
        }
        _world[i] = Matrix(_model[i]);
        done[i] = true;
    }
}
