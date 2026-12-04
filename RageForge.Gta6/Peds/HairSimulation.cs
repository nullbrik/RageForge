/* RAGEFORGE - Hair Simulation */

using System.Numerics;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Peds;

public sealed class HairSimSettings
{
    public HairContextKind Context { get; set; }
    public StrandContext Setup { get; set; } = StrandContext.Neutral;
    public float WindSpeed { get; set; }
    public float WindYawDegrees { get; set; }
    public float Turbulence { get; set; } = 1;
    public float GravityScale { get; set; } = 1;
    public float FtlDamping { get; set; } = 0.28f;
    public float Thickness { get; set; } = 0.002f;
    public float Friction { get; set; } = 0.15f;
    public float AirDrag { get; set; } = 0.22f;
    public float AirOcclusion { get; set; } = 0.5f;

    public Vector3 Wind
    {
        get
        {
            if (MathF.Abs(WindSpeed) < 1e-4f) return Vector3.Zero;
            float r = WindYawDegrees * MathF.PI / 180f;
            return new Vector3(MathF.Cos(r), MathF.Sin(r), 0) * WindSpeed;
        }
    }

    public Vector3 Gravity
    {
        get
        {
            float z = Context switch { HairContextKind.UnderWater => 1.2f, HairContextKind.UpsideDown => 9.8f, _ => -9.8f };
            float density = Math.Clamp(Setup.LinearDensity.Apply(1), 0.1f, 4f);
            if (Context != HairContextKind.UnderWater) z *= MathF.Sqrt(density);
            return new Vector3(0, 0, z * GravityScale);
        }
    }
}

public readonly record struct HairStepStats(int Substeps, int Collided, float MaxMove);

public sealed class HairSimulation
{
    private const int MaxPoints = 1024;

    private readonly Vector3[] _restTangents;
    private readonly float[] _coil;
    private readonly float[] _restDepth;
    private Vector3? _previousRoot;
    private Matrix4x4[]? _lastSkin;

    public Groom Groom { get; }
    public GroomSimulation Data { get; }
    public int Strands { get; }
    public int K { get; }
    public Vector3[] Rest { get; }
    public Vector3[] X { get; }
    public Vector3[] V { get; }
    public Vector3[] Targets { get; }
    public Matrix4x4[] GuideRotation { get; }
    public (int[] Joints, float[] Weights)[] GuideSkin { get; }
    public float Time { get; private set; }
    public bool Sleeping { get; private set; }

    public int DistanceConstraints => Strands * (K - 1);

    public int BendConstraints => Data.BendOn ? Strands * Math.Max(K - 2, 0) : 0;

    public int PullConstraints => Strands * (K - 1);

    private HairSimulation(Groom groom, GroomSimulation data, Vector3[] rest, Vector3[] start, (int[], float[])[] skin, HairColliders? bind)
    {
        Groom = groom;
        Data = data;
        Strands = groom.Strands;
        K = groom.PointsPerStrand;
        Rest = rest;
        X = (Vector3[])start.Clone();
        V = new Vector3[rest.Length];
        Targets = (Vector3[])rest.Clone();
        GuideRotation = Enumerable.Repeat(Matrix4x4.Identity, Strands).ToArray();
        GuideSkin = skin;
        _restDepth = bind is { IsEmpty: false } ? [.. rest.Select(p => MathF.Min(bind.Distance(p), 0f))] : new float[rest.Length];
        _restTangents = new Vector3[rest.Length];
        _coil = new float[Strands];
        bool twisted = groom.Twist.Any(t => t > 32);
        bool curled = groom.Curl.CurlFrequency > 2 && MathF.Max(groom.Curl.Curl, groom.Curl.Noise) > 0.004f || groom.Curl.NoiseFrequency > 2 && MathF.Max(groom.Curl.Curl, groom.Curl.Noise) > 0.004f;
        for (int s = 0; s < Strands; s++)
        {
            int at = s * K;
            float turn = 0;
            int turns = 0;
            var previous = Vector3.Zero;
            for (int j = 0; j < K; j++)
            {
                var t = Unit(start[at + Math.Min(j + 1, K - 1)] - start[at + Math.Max(j - 1, 0)], -Vector3.UnitZ);
                _restTangents[at + j] = t;
                if (j == 0) continue;
                var seg = Unit(rest[at + j] - rest[at + j - 1], Vector3.Zero);
                if (previous.LengthSquared() > 0.5f && seg.LengthSquared() > 0.5f)
                {
                    turn += MathF.Acos(Math.Clamp(Vector3.Dot(previous, seg), -1f, 1f));
                    turns++;
                }
                previous = seg;
            }
            float mean = turns > 0 ? turn / turns : 0;
            float boost = MathF.Min(MathF.Max(mean - 0.18f, 0) * 2.2f, 1.25f);
            _coil[s] = Math.Clamp(1 + boost + (twisted ? 0.35f : 0) + (curled ? 0.25f : 0), 1f, 2.5f);
        }
    }

    public static HairSimulation? Create(Groom groom, Vector3[]? start, Skeleton rig, HairColliders? bindColliders = null)
    {
        if (groom.Simulation is not { } data) return null;
        int k = groom.PointsPerStrand, n = groom.Strands * k;
        if (k < 2 || k > MaxPoints || n == 0 || data.Compliance.Length != n || data.Rest.Length != n || data.PointW.Length != n || data.Leash.Length is not 0 && data.Leash.Length != n) return null;
        int head = rig.Bones.FirstOrDefault(b => b.Name.Equals("SKEL_Head", StringComparison.OrdinalIgnoreCase))?.Index ?? 0;
        var skin = new (int[], float[])[groom.Strands];
        for (int s = 0; s < groom.Strands; s++)
        {
            var joints = new int[4];
            var weights = new float[4];
            var slots = Enumerable.Range(0, 8).Select(i => (Index: groom.BoneIndices.ElementAtOrDefault(s * 8 + i), Weight: groom.BoneWeights.ElementAtOrDefault(s * 8 + i)))
                .Where(x => x.Weight > 0 && x.Index < groom.Bones.Length).OrderByDescending(x => x.Weight).Take(4).ToList();
            float sum = 0;
            int used = 0;
            foreach (var (index, weight) in slots)
                if (rig.IndexOf(groom.Bones[index]) is { } bone)
                {
                    joints[used] = bone;
                    weights[used++] = weight;
                    sum += weight;
                }
            if (sum <= 0)
            {
                joints[0] = head;
                weights[0] = 1;
            }
            else
            {
                for (int i = 0; i < 4; i++) weights[i] /= sum;
            }
            skin[s] = (joints, weights);
        }
        var points = start is { } st && st.Length == n ? st : groom.Points;
        return new HairSimulation(groom, data, (Vector3[])groom.Points.Clone(), points, skin, bindColliders);
    }

    private Matrix4x4 Blend(int strand, IReadOnlyList<Matrix4x4> skin)
    {
        var (joints, weights) = GuideSkin[strand];
        var m = new Matrix4x4();
        float sum = 0;
        for (int i = 0; i < 4; i++)
        {
            if (weights[i] <= 1e-6f) continue;
            m += (joints[i] < skin.Count ? skin[joints[i]] : Matrix4x4.Identity) * weights[i];
            sum += weights[i];
        }
        return sum < 1e-5f ? Matrix4x4.Identity : m;
    }

    private static Matrix4x4 Rotation(Matrix4x4 m)
    {
        var x = new Vector3(m.M11, m.M12, m.M13);
        var y = new Vector3(m.M21, m.M22, m.M23);
        float lx = x.Length();
        if (lx < 1e-6f) return Matrix4x4.Identity;
        x /= lx;
        y -= x * Vector3.Dot(y, x);
        float ly = y.Length();
        if (ly < 1e-6f) return Matrix4x4.Identity;
        y /= ly;
        var z = Vector3.Cross(x, y);
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
    }

    private void UpdateTargets(IReadOnlyList<Matrix4x4> skin)
    {
        Parallel.For(0, Strands, s =>
        {
            var m = Blend(s, skin);
            GuideRotation[s] = Rotation(m);
            int at = s * K;
            for (int j = 0; j < K; j++) Targets[at + j] = Vector3.Transform(Rest[at + j], m);
        });
    }

    public void Reset(IReadOnlyList<Matrix4x4> skin)
    {
        UpdateTargets(skin);
        Array.Copy(Targets, X, X.Length);
        Array.Clear(V);
        _previousRoot = Targets[0];
        Sleeping = false;
    }

    public void Pose(IReadOnlyList<Matrix4x4> skin)
    {
        UpdateTargets(skin);
        Parallel.For(0, Strands, s =>
        {
            var m = Blend(s, skin);
            for (int j = 0; j < K; j++) X[s * K + j] = Vector3.Transform(X[s * K + j], m);
        });
        Array.Clear(V);
        _previousRoot = Targets[0];
    }

    public HairStepStats Step(float frameDt, IReadOnlyList<Matrix4x4> skin, HairColliders? colliders, HairSimSettings settings)
    {
        float total = Math.Clamp(frameDt, 1f / 240, 1f / 20);
        bool moved = _lastSkin is null || _lastSkin.Length != skin.Count || !_lastSkin.AsSpan().SequenceEqual(skin.ToArray());
        bool windy = MathF.Abs(settings.WindSpeed) > 1e-4f;
        if (Sleeping && !moved && !windy) return new HairStepStats(0, 0, 0);
        Sleeping = false;
        _lastSkin = [.. skin];
        if (_previousRoot is null)
        {
            Pose(skin);
        }
        else
        {
            UpdateTargets(skin);
            if (Vector3.DistanceSquared(Targets[0], _previousRoot.Value) > 0.35f * 0.35f)
            {
                Array.Copy(Targets, X, X.Length);
                Array.Clear(V);
            }
            _previousRoot = Targets[0];
        }
        int substeps = Math.Clamp((int)MathF.Ceiling(total * 120), 1, 4);
        float dt = total / substeps;
        float maxMove = 0;
        int collided = 0;
        for (int i = 0; i < substeps; i++)
        {
            Time += dt;
            var (move, hits) = Substep(dt, colliders, settings);
            maxMove = MathF.Max(maxMove, move);
            collided = Math.Max(collided, hits);
        }
        if (!moved && !windy && maxMove < 2e-5f) Sleeping = true;
        return new HairStepStats(substeps, collided, maxMove);
    }

    private static Vector3 Gust(Vector3 wind, Vector3 p, float t, float turbulence)
    {
        float speed = wind.Length();
        if (speed < 1e-4f) return Vector3.Zero;
        var dir = wind / speed;
        var side = MathF.Abs(dir.Z) < 0.9f ? Unit(Vector3.Cross(dir, Vector3.UnitZ), Vector3.UnitX) : Vector3.UnitX;
        var up = Vector3.Cross(side, dir);
        float phase = t * (2.2f + speed * 0.25f) + p.X * 5.3f + p.Y * 4.7f + p.Z * 3.9f;
        float g1 = MathF.Sin(phase) * 0.6f + MathF.Cos(phase * 1.93f + 1.1f) * 0.4f;
        float g2 = MathF.Cos(phase * 1.37f - p.Z * 6.1f) * 0.65f + MathF.Sin(t * 4.1f + p.X * 8f) * 0.35f;
        float g3 = MathF.Sin(phase * 0.89f + p.Y * 5.1f);
        float amp = speed * 0.35f * turbulence;
        return wind + dir * (amp * 0.55f * g1) + side * (amp * 0.75f * g2) + up * (amp * 0.35f * g3);
    }

    private static Vector3 Clamp(Vector3 v, float max)
    {
        float l = v.Length();
        return l > max && l > 0 ? v * (max / l) : v;
    }

    private static Vector3 Unit(Vector3 v, Vector3 fallback)
    {
        float l = v.Length();
        return l > 1e-9f ? v / l : fallback;
    }

    private (float Move, int Hits) Substep(float dt, HairColliders? colliders, HairSimSettings settings)
    {
        var data = Data;
        var setup = settings.Setup;
        int k = K;
        var gravity = settings.Gravity;
        var wind = settings.Wind;
        bool windOn = wind.LengthSquared() > 1e-6f;
        bool collide = colliders is { IsEmpty: false };
        float turbulence = MathF.Max(setup.AirTurbulence.Multiply + setup.AirTurbulence.Add, 0f) * settings.Turbulence;
        float dampRate = MathF.Max(setup.VelocityDamping.Apply(data.Damping), 0f);
        float damp = Math.Clamp(1 - dt * dampRate, 1e-6f, 1f);
        float clampV = Math.Clamp(setup.VelocityClamping.Apply(data.VelocityClamping > 0 ? data.VelocityClamping : 25f), 0.5f, 25f);
        float ftl = Math.Clamp(settings.FtlDamping * setup.FtlDamping.Multiply + setup.FtlDamping.Add, 0f, 0.92f);
        float thickness = Math.Clamp(settings.Thickness * setup.SimulationThickness.Multiply + setup.SimulationThickness.Add, 0f, 0.025f);
        float friction = Math.Clamp(settings.Friction * setup.CollisionFriction.Multiply + setup.CollisionFriction.Add, 0f, 0.95f);
        float drag = MathF.Max(settings.AirDrag * setup.HalfAirDrag.Multiply + setup.HalfAirDrag.Add, 0f);
        float occlusion = Math.Clamp(setup.AirOcclusion.Apply(settings.AirOcclusion), 0f, 1f);
        float softMul = MathF.Max(setup.MaxSoftness.Multiply, 0.05f), softAdd = MathF.Max(setup.MaxSoftness.Add, 0f);
        float bendMul = MathF.Max(setup.MaxLocalSoftness.Multiply, 0.05f), bendAdd = MathF.Max(setup.MaxLocalSoftness.Add, 0f);
        float exponent = 3f * data.LeashExponent / 255f;
        float lo = MathF.Max(0.8f - 0.00235f * data.LeashExponent, 0f), hi = MathF.Min(1.2f + 0.00235f * data.LeashExponent, 2f);
        float leashScale = lo + 15f * dt * (hi - lo);
        float invDt = 1 / dt, invDt2 = invDt * invDt;
        float time = Time;
        float bendFloor = 0.001f * MathF.Min(1f / (360f * dt), 1f);
        var moves = new float[Strands];
        int hits = 0;
        Parallel.For(0, Strands, s =>
        {
            int at = s * k;
            var near = collide ? colliders!.Near(Targets[at], data.Rest[at] + HairColliders.Falloff + 0.05f) : null;
            bool touch = near is { IsEmpty: false };
            var x = X.AsSpan(at, k);
            var v = V.AsSpan(at, k);
            var b = Targets.AsSpan(at, k);
            float coil = _coil[s];
            Span<Vector3> start = stackalloc Vector3[k];
            Span<bool> hit = stackalloc bool[k];
            x.CopyTo(start);
            x[0] = b[0];
            v[0] = Clamp((b[0] - start[0]) * invDt, clampV);
            int strandHits = 0;
            for (int j = 1; j < k; j++)
            {
                float a = MathF.Max(data.PointW[at + j], 0f);
                float along = j / (float)Math.Max(k - 1, 1);
                var velocity = v[j];
                var accel = gravity;
                var p0 = start[j];
                if (windOn)
                {
                    var rel = Gust(wind, p0, time, turbulence) - velocity;
                    float exposure = (0.35f + 0.65f * along) * (1 - 0.4f * occlusion);
                    accel += Clamp(rel * (drag * exposure * rel.Length()), 80f);
                }
                velocity = Clamp((velocity + accel * dt) * damp, clampV);
                var p = p0 + velocity * dt;
                float c = (data.Compliance[at + j] * softMul + softAdd * along * 0.25f) / (1 + 0.22f * (coil - 1));
                float dist = Vector3.Distance(p, b[j]);
                float radius = data.Leash.Length == 0 ? 4 * a * c : data.Leash[at + j] * (1 + 0.25f * MathF.Max(softMul - 1, 0f));
                float cs = exponent > 0 ? c * leashScale * MathF.Min(MathF.Pow(radius / MathF.Max(dist, 1e-9f), exponent), 1e6f) : c;
                p += (b[j] - p) * (1 / (1 + a * cs * invDt2));
                if (touch)
                {
                    float margin = _restDepth[at + j] < 0 ? _restDepth[at + j] : thickness;
                    var pushed = near!.PushOut(p, margin);
                    if (Vector3.DistanceSquared(pushed, p) > 1e-10f)
                    {
                        hit[j] = true;
                        p = pushed;
                    }
                }
                x[j] = p;
                v[j] = velocity;
            }
            float remaining = data.Rest[at];
            for (int j = 1; j < k; j++)
            {
                float lj = MathF.Max(data.Rest[at + j], 1e-6f);
                var previous = x[j - 1];
                var current = x[j];
                float ahead = 0;
                if (j + 1 < k)
                {
                    float stretch = Vector3.Distance(current, x[j + 1]) / MathF.Max(data.Rest[at + j + 1], 1e-6f) - 1;
                    ahead = Math.Clamp(stretch * 2 * Math.Clamp(1 - lj / MathF.Max(remaining, 1e-6f), 0f, 1f), 0f, 1f);
                }
                remaining -= lj;
                var toward = j + 1 < k ? current - previous + (x[j + 1] - current) * ahead : current - previous;
                var dir = toward.LengthSquared() > 1e-18f ? Vector3.Normalize(toward) : Unit(b[j] - b[j - 1], -Vector3.UnitZ);
                var projected = previous + dir * lj;
                var correction = projected - current;
                x[j] = projected;
                if (ftl > 0 && j + 1 < k) v[j + 1] = Clamp(v[j + 1] - correction * (ftl * invDt), clampV);
                if (data.BendOn && j >= 2)
                {
                    var u = Unit(b[j - 2] - b[j - 1], Vector3.UnitZ);
                    var w = Unit(x[j - 2] - x[j - 1], u);
                    float cq = Vector3.Dot(u, w);
                    var axis = Vector3.Cross(u, w);
                    var restSeg = b[j] - b[j - 1];
                    var target = cq > -0.999f ? restSeg * cq + Vector3.Cross(axis, restSeg) + axis * (Vector3.Dot(axis, restSeg) / (1 + cq)) : restSeg;
                    float closeness = touch ? near!.Damp(x[j]) : 0f;
                    float cb = MathF.Max((MathF.Max(data.Bend[at + j], 0f) * bendMul + bendAdd * 0.1f) / coil + 0.3937f * MathF.Floor(127f * MathF.Pow(closeness, 8)), bendFloor);
                    float a = MathF.Max(data.PointW[at + j], 0f);
                    var delta = (target - (x[j] - x[j - 1])) * (0.5f / (1 + a * cb * invDt2));
                    x[j] += delta;
                    if (j - 1 > 0) x[j - 1] -= delta;
                }
            }
            if (touch)
                for (int j = 1; j < k; j++)
                {
                    float margin = _restDepth[at + j] < 0 ? _restDepth[at + j] : thickness;
                    var pushed = near!.PushOut(x[j], margin);
                    if (Vector3.DistanceSquared(pushed, x[j]) > 1e-10f)
                    {
                        hit[j] = true;
                        x[j] = pushed;
                    }
                }
            float strandMove = 0;
            for (int j = 1; j < k; j++)
            {
                var d = x[j] - start[j];
                strandMove = MathF.Max(strandMove, d.Length());
                var nv = d * invDt;
                if (hit[j])
                {
                    nv *= 1 - friction;
                    strandHits++;
                }
                v[j] = Clamp(nv, clampV);
            }
            moves[s] = strandMove;
            if (strandHits > 0) Interlocked.Add(ref hits, strandHits);
        });
        return (moves.Length > 0 ? moves.Max() : 0, hits);
    }

    public float MaxPenetration(HairColliders colliders) => MaxPenetration(X, K, colliders, _restDepth);

    public static float MaxPenetration(IReadOnlyList<Vector3> points, int k, HairColliders colliders, float[]? allowed = null)
    {
        float worst = 0;
        for (int i = 0; i < points.Count; i++)
        {
            if (k > 0 && i % k == 0) continue;
            float floor = allowed is { } f && i < f.Length ? f[i] : 0f;
            worst = MathF.Max(worst, floor - colliders.Distance(points[i]));
        }
        return worst;
    }

    public float[] RestDepth => _restDepth;

    public Vector3 RestTangent(int point) => _restTangents[point];
}
