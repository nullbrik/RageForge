/* RAGEFORGE - Fragment Simulation */

using System.Numerics;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Physics;

public sealed class FragmentSimulation
{
    private sealed class Joint
    {
        public JointLimit? Rotation;
        public JointLimit? Translation;
        public Vector3 Angle;
        public Vector3 AngularVelocity;
        public Vector3 Offset;
        public Vector3 Velocity;
        public float Stiffness;
        public float Damping;
        public float Elasticity;
    }

    private sealed class Piece
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public Quaternion Orientation = Quaternion.Identity;
        public Vector3 Spin;
    }

    private readonly FragPhysics _physics;
    private readonly Skeleton? _rig;
    private readonly Joint?[] _joints;
    private readonly float[] _health;
    private readonly bool[] _broken;
    private readonly Dictionary<int, Piece> _pieces = [];
    private readonly int[] _groupOfBone;

    public Vector3 Gravity { get; set; } = new(0, 0, -9.81f);
    public float GroundHeight { get; set; } = float.NegativeInfinity;

    public FragmentSimulation(FragPhysics physics, Skeleton? rig = null)
    {
        _physics = physics;
        _rig = rig;
        int n = physics.Groups.Length;
        _joints = new Joint?[n];
        _health = new float[n];
        _broken = new bool[n];
        for (int g = 0; g < n; g++)
        {
            var group = physics.Groups[g];
            _health[g] = group.DamageHealth > 0 ? group.DamageHealth : float.PositiveInfinity;
            uint hash = rig is not null && group.Bone < rig.Bones.Count ? rig.Bones[group.Bone].NameHash : group.NameHash;
            var rot = physics.RotationLimitOf(hash) ?? physics.RotationLimitOf(group.NameHash);
            var tr = physics.TranslationLimitOf(hash) ?? physics.TranslationLimitOf(group.NameHash);
            if (rot is null && tr is null) continue;
            _joints[g] = new Joint
            {
                Rotation = rot,
                Translation = tr,
                Stiffness = MathF.Max(0, group.JointStiffness) * 20,
                Damping = 2 + MathF.Max(0, group.TuningValue("motor_damping") ?? 0),
                Elasticity = Math.Clamp(group.TuningValue("joint_limit_elasticity") ?? 0, 0, 1),
            };
        }
        _groupOfBone = rig is null ? [] : BoneGroups(physics, rig);
    }

    public bool IsBroken(int group) => _broken[group];

    public float Health(int group) => _health[group];

    public bool IsArticulated(int group) => _joints[group] is not null;

    public IEnumerable<int> ArticulatedGroups => Enumerable.Range(0, _joints.Length).Where(g => _joints[g] is not null);

    public Vector3 Angle(int group) => _joints[group]?.Angle ?? Vector3.Zero;

    public Vector3 Offset(int group) => _joints[group]?.Offset ?? Vector3.Zero;

    public void Push(int group, Vector3 angularImpulse, Vector3 linearImpulse = default)
    {
        if (_joints[group] is not { } j) return;
        float mass = MathF.Max(_physics.Groups[group].Mass, 1e-3f);
        j.AngularVelocity += angularImpulse / mass;
        j.Velocity += linearImpulse / mass;
    }

    public void SetAngle(int group, Vector3 angle)
    {
        if (_joints[group] is not { } j) return;
        j.Angle = Clamp(angle, j.Rotation);
        j.AngularVelocity = Vector3.Zero;
    }

    public List<int> Hit(int group, float force, Vector3 direction = default)
    {
        var broken = new List<int>();
        Spread(group, force, broken, up: true, down: true, direction, []);
        return broken;
    }

    private void Spread(int g, float force, List<int> broken, bool up, bool down, Vector3 direction, HashSet<int> visited)
    {
        if (force <= 0 || _broken[g] && !broken.Contains(g) || !visited.Add(g)) return;
        var group = _physics.Groups[g];
        if (force >= MathF.Max(0, group.MinDamageForce)) _health[g] -= force;
        bool breaks = group.Breakable && (force > group.Strength || _health[g] <= 0);
        if (breaks && !_broken[g])
        {
            Detach(g, direction * (force / MathF.Max(group.Mass, 1e-3f)) * 0.01f, broken);
            return;
        }
        if (up && group.Parent is { } p) Spread(p, force * group.ForceTransmissionUp, broken, true, false, direction, visited);
        if (down)
            foreach (var child in _physics.ChildGroupsOf(group))
                Spread(child.Index, force * group.ForceTransmissionDown, broken, false, true, direction, visited);
    }

    private void Detach(int g, Vector3 velocity, List<int> broken)
    {
        _broken[g] = true;
        broken.Add(g);
        _pieces[g] = new Piece { Velocity = velocity };
        foreach (var child in _physics.ChildGroupsOf(_physics.Groups[g]))
            if (!_broken[child.Index])
            {
                _broken[child.Index] = true;
                broken.Add(child.Index);
            }
    }

    public void Step(float dt)
    {
        if (dt <= 0) return;
        dt = MathF.Min(dt, 1f / 30);
        foreach (var j in _joints)
        {
            if (j is null) continue;
            j.AngularVelocity += (-j.Stiffness * j.Angle - j.Damping * j.AngularVelocity) * dt;
            j.Angle += j.AngularVelocity * dt;
            (j.Angle, j.AngularVelocity) = Limit(j.Angle, j.AngularVelocity, j.Rotation, j.Elasticity);
            j.Velocity += (-j.Stiffness * j.Offset - j.Damping * j.Velocity) * dt;
            j.Offset += j.Velocity * dt;
            (j.Offset, j.Velocity) = Limit(j.Offset, j.Velocity, j.Translation, j.Elasticity);
        }
        var a = _physics.Archetype;
        foreach (var piece in _pieces.Values)
        {
            piece.Velocity += Gravity * (a.GravityFactor > 0 ? a.GravityFactor : 1) * dt;
            piece.Velocity *= MathF.Max(0, 1 - a.LinearV.X * dt);
            if (a.MaxSpeed > 0 && piece.Velocity.Length() > a.MaxSpeed) piece.Velocity = Vector3.Normalize(piece.Velocity) * a.MaxSpeed;
            piece.Position += piece.Velocity * dt;
            piece.Spin *= MathF.Max(0, 1 - a.AngularV.X * dt);
            if (piece.Spin.LengthSquared() > 1e-12f)
                piece.Orientation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(piece.Spin), piece.Spin.Length() * dt) * piece.Orientation);
        }
    }

    private static (Vector3, Vector3) Limit(Vector3 value, Vector3 velocity, JointLimit? limit, float elasticity)
    {
        if (limit is not { } l) return (Vector3.Zero, Vector3.Zero);
        LimitAxis(ref value.X, ref velocity.X, l.Min.X, l.Max.X, elasticity);
        LimitAxis(ref value.Y, ref velocity.Y, l.Min.Y, l.Max.Y, elasticity);
        LimitAxis(ref value.Z, ref velocity.Z, l.Min.Z, l.Max.Z, elasticity);
        return (value, velocity);
    }

    private static void LimitAxis(ref float value, ref float velocity, float lo, float hi, float elasticity)
    {
        if (value < lo) { value = lo; velocity = -velocity * elasticity; }
        else if (value > hi) { value = hi; velocity = -velocity * elasticity; }
    }

    private static Vector3 Clamp(Vector3 v, JointLimit? limit) =>
        limit is { } l ? Vector3.Clamp(v, l.Min, l.Max) : Vector3.Zero;

    public Matrix4x4 LocalMotion(int group)
    {
        var m = Matrix4x4.Identity;
        if (_joints[group] is { } j)
            m = Matrix4x4.CreateRotationX(j.Angle.X) * Matrix4x4.CreateRotationY(j.Angle.Y) * Matrix4x4.CreateRotationZ(j.Angle.Z) * Matrix4x4.CreateTranslation(j.Offset);
        if (_pieces.TryGetValue(group, out var p))
            m *= Matrix4x4.CreateFromQuaternion(p.Orientation) * Matrix4x4.CreateTranslation(p.Position);
        return m;
    }

    public Matrix4x4[] GroupDeltas()
    {
        int n = _physics.Groups.Length;
        var deltas = new Matrix4x4[n];
        var done = new bool[n];
        Matrix4x4 Of(int g)
        {
            if (done[g]) return deltas[g];
            var group = _physics.Groups[g];
            var bind = _rig is not null && group.Bone < _rig.Bones.Count ? _rig.Bones[group.Bone].Bind : Matrix4x4.Identity;
            bool invertible = Matrix4x4.Invert(bind, out var inv);
            var own = invertible ? inv * LocalMotion(g) * bind : LocalMotion(g);
            if (_pieces.TryGetValue(g, out var piece) && invertible && bind != Matrix4x4.Identity)
                own = inv * Matrix4x4.CreateFromQuaternion(piece.Orientation) * bind * Matrix4x4.CreateTranslation(piece.Position);
            done[g] = true;
            deltas[g] = group.Parent is { } p && !_pieces.ContainsKey(g) ? own * Of(p) : own;
            return deltas[g];
        }
        for (int g = 0; g < n; g++) Of(g);
        return deltas;
    }

    public Matrix4x4[] BoneDeltas()
    {
        if (_rig is null) return [];
        var groups = GroupDeltas();
        var result = new Matrix4x4[_rig.Bones.Count];
        for (int b = 0; b < result.Length; b++)
            result[b] = _groupOfBone[b] >= 0 ? groups[_groupOfBone[b]] : Matrix4x4.Identity;
        return result;
    }

    public void Deform(IReadOnlyList<Vector3> rest, IReadOnlyList<ushort> joints, IReadOnlyList<float> weights, int influences, Span<Vector3> output)
    {
        var bones = BoneDeltas();
        for (int v = 0; v < rest.Count && v < output.Length; v++)
        {
            var acc = Vector3.Zero;
            float sum = 0;
            for (int k = 0; k < influences; k++)
            {
                int i = v * influences + k;
                if (i >= joints.Count || i >= weights.Count || weights[i] <= 0 || joints[i] >= bones.Length) continue;
                acc += Vector3.Transform(rest[v], bones[joints[i]]) * weights[i];
                sum += weights[i];
            }
            output[v] = sum > 0 ? acc / sum : rest[v];
        }
    }

    private static int[] BoneGroups(FragPhysics physics, Skeleton rig)
    {
        var map = Enumerable.Repeat(-1, rig.Bones.Count).ToArray();
        foreach (var g in physics.Groups)
            if (g.Bone < map.Length && map[g.Bone] < 0) map[g.Bone] = g.Index;
        for (int b = 0; b < map.Length; b++)
        {
            if (map[b] >= 0) continue;
            int p = rig.Bones[b].Parent, guard = 0;
            while (p >= 0 && p < map.Length && map[p] < 0 && guard++ < 256) p = rig.Bones[p].Parent;
            if (p >= 0 && p < map.Length && map[p] >= 0) map[b] = map[p];
        }
        return map;
    }
}
