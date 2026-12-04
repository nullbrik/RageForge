/* RAGEFORGE - Cloth Simulation */

using System.Numerics;

namespace RageForge.Gta6.Physics;

public enum ColliderKind : byte
{
    Sphere,
    TaperedCapsule,
    Box,
    Plane,
}

public readonly record struct ClothCollider(ColliderKind Kind, Matrix4x4 World, float RadiusPositive, float RadiusNegative, float Length, Vector3 Min, Vector3 Max)
{
    public static ClothCollider Ground(float height) =>
        new(ColliderKind.Plane, Matrix4x4.CreateTranslation(0, 0, height), 0, 0, 0, Vector3.Zero, Vector3.Zero);

    public static ClothCollider SphereAt(Vector3 centre, float radius) =>
        new(ColliderKind.Sphere, Matrix4x4.CreateTranslation(centre), radius, radius, 0, new Vector3(-radius), new Vector3(radius));

    public static ClothCollider? FromPiece(BodyPiece piece, Matrix4x4 boneWorld)
    {
        var kind = piece.Kind switch
        {
            BodyBounds.Sphere => ColliderKind.Sphere,
            BodyBounds.TaperedCapsule => ColliderKind.TaperedCapsule,
            BodyBounds.Box => ColliderKind.Box,
            _ => (ColliderKind?)null,
        };
        return kind is { } k ? new ClothCollider(k, piece.Local * boneWorld, piece.RadiusPositive, piece.RadiusNegative, piece.Length, piece.Min, piece.Max) : null;
    }

    public static List<ClothCollider> FromPieces(IEnumerable<BodyPiece> pieces, IReadOnlyDictionary<uint, Matrix4x4> boneWorld)
    {
        var list = new List<ClothCollider>();
        foreach (var p in pieces)
            if (boneWorld.TryGetValue(p.BoneHash, out var m) && FromPiece(p, m) is { } c)
                list.Add(c);
        return list;
    }

    public Vector3 Resolve(Vector3 p, float thickness)
    {
        switch (Kind)
        {
            case ColliderKind.Plane:
            {
                float h = World.M43 + thickness;
                return p.Z < h ? p with { Z = h } : p;
            }
            case ColliderKind.Sphere:
            case ColliderKind.TaperedCapsule:
            {
                float half = Kind == ColliderKind.Sphere ? 0 : 0.5f * Length;
                var a = Vector3.Transform(new Vector3(0, -half, 0), World);
                var b = Vector3.Transform(new Vector3(0, half, 0), World);
                var ab = b - a;
                float len2 = ab.LengthSquared();
                float t = len2 > 1e-12f ? Math.Clamp(Vector3.Dot(p - a, ab) / len2, 0, 1) : 0;
                var axis = a + ab * t;
                float scale = MathF.Cbrt(MathF.Abs(World.GetDeterminant()));
                float radius = (RadiusNegative + (RadiusPositive - RadiusNegative) * t) * (scale > 0 ? scale : 1) + thickness;
                var d = p - axis;
                float dist = d.Length();
                if (dist >= radius) return p;
                return dist > 1e-8f ? axis + d * (radius / dist) : axis + new Vector3(0, 0, radius);
            }
            case ColliderKind.Box:
            {
                if (!Matrix4x4.Invert(World, out var inv)) return p;
                var l = Vector3.Transform(p, inv);
                var min = Min - new Vector3(thickness);
                var max = Max + new Vector3(thickness);
                if (l.X <= min.X || l.Y <= min.Y || l.Z <= min.Z || l.X >= max.X || l.Y >= max.Y || l.Z >= max.Z) return p;
                Span<float> gaps = [l.X - min.X, max.X - l.X, l.Y - min.Y, max.Y - l.Y, l.Z - min.Z, max.Z - l.Z];
                int best = 0;
                for (int k = 1; k < 6; k++) if (gaps[k] < gaps[best]) best = k;
                l = best switch
                {
                    0 => l with { X = min.X },
                    1 => l with { X = max.X },
                    2 => l with { Y = min.Y },
                    3 => l with { Y = max.Y },
                    4 => l with { Z = min.Z },
                    _ => l with { Z = max.Z },
                };
                return Vector3.Transform(l, World);
            }
        }
        return p;
    }
}

public sealed class ClothSettings
{
    public Vector3 Gravity { get; set; } = new(0, 0, -9.81f);
    public Vector3 Wind { get; set; }
    public float Damping { get; set; } = 0.02f;
    public int Iterations { get; set; } = 8;
    public float Stiffness { get; set; } = 1;
    public float PinRadius { get; set; } = 0.15f;
    public float Thickness { get; set; } = 0.005f;
    public float MaxStep { get; set; } = 1f / 30;
    public int Substeps { get; set; } = 2;
}

public sealed class ClothSimulation
{
    private readonly ClothLod _lod;
    private readonly (int A, int B, float Length, float Weight)[] _edges;
    private readonly float[] _inverseMass;
    private readonly float[] _pin;
    private readonly bool _pinChannel;
    private Vector3[] _targets;

    public Vector3[] Positions { get; }
    public Vector3[] Previous { get; }
    public List<ClothCollider> Colliders { get; } = [];
    public ClothSettings Settings { get; } = new();
    public float Time { get; private set; }

    public ClothSimulation(ClothLod lod, Vector3[]? start = null)
    {
        _lod = lod;
        int n = lod.Count;
        Positions = new Vector3[n];
        Previous = new Vector3[n];
        _targets = new Vector3[n];
        for (int i = 0; i < n; i++)
            Positions[i] = Previous[i] = _targets[i] = start is not null && i < start.Length ? start[i] : lod.Position(i);
        _pin = lod.PinWeights();
        _pinChannel = lod.Channel(VerletCloth.ChannelDefault) is not null;
        _inverseMass = new float[n];
        for (int i = 0; i < n; i++)
            _inverseMass[i] = _pin[i] <= 0 || lod.Particles[i].W <= 0 || !float.IsFinite(lod.Particles[i].W) ? 0 : lod.Particles[i].W;
        float maxK = lod.RealEdges.Select(e => MathF.Abs(e.Stiffness)).DefaultIfEmpty(0).Max();
        _edges = [.. lod.RealEdges.Select(e => ((int)e.A, (int)e.B, e.Rest, maxK > 0 ? Math.Clamp(MathF.Abs(e.Stiffness) / maxK, 0.05f, 1) : 1f))];
    }

    public bool IsPinned(int i) => _inverseMass[i] == 0;

    public float PinWeight(int i) => _pin[i];

    public void SetTargets(Vector3[] targets)
    {
        if (targets.Length != Positions.Length) throw new ArgumentException("target count does not match the particle count", nameof(targets));
        _targets = targets;
    }

    public void Reset(Vector3[]? positions = null)
    {
        for (int i = 0; i < Positions.Length; i++)
            Positions[i] = Previous[i] = positions is not null ? positions[i] : _targets[i];
        Time = 0;
    }

    public void Step(float dt)
    {
        if (dt <= 0) return;
        dt = MathF.Min(dt, Settings.MaxStep);
        int sub = Math.Max(1, Settings.Substeps);
        float h = dt / sub;
        for (int s = 0; s < sub; s++) Substep(h);
        Time += dt;
    }

    private void Substep(float h)
    {
        var accel = (Settings.Gravity + Settings.Wind) * (h * h);
        float keep = 1 - Math.Clamp(Settings.Damping, 0, 1);
        for (int i = 0; i < Positions.Length; i++)
        {
            if (_inverseMass[i] == 0)
            {
                Previous[i] = Positions[i];
                Positions[i] = _targets[i];
                continue;
            }
            var x = Positions[i];
            Positions[i] = x + (x - Previous[i]) * keep + accel;
            Previous[i] = x;
        }
        int iterations = Math.Max(1, Settings.Iterations);
        float stiffness = 1 - MathF.Pow(1 - Math.Clamp(Settings.Stiffness, 0, 1), 1f / iterations);
        for (int it = 0; it < iterations; it++)
        {
            foreach (var (a, b, rest, weight) in _edges)
            {
                float wa = _inverseMass[a], wb = _inverseMass[b], w = wa + wb;
                if (w <= 0) continue;
                var d = Positions[b] - Positions[a];
                float len = d.Length();
                if (len < 1e-9f) continue;
                var corr = d * ((len - rest) / (len * w) * stiffness * weight);
                Positions[a] += corr * wa;
                Positions[b] -= corr * wb;
            }
            Constrain();
        }
    }

    private void Constrain()
    {
        for (int i = 0; i < Positions.Length; i++)
        {
            if (_inverseMass[i] == 0) continue;
            var p = Positions[i];
            float radius = _pin[i] * Settings.PinRadius;
            var off = p - _targets[i];
            if (_pinChannel && Settings.PinRadius > 0 && off.LengthSquared() > radius * radius)
                p = _targets[i] + Vector3.Normalize(off) * radius;
            foreach (var c in Colliders) p = c.Resolve(p, Settings.Thickness);
            Positions[i] = p;
        }
    }

    public Vector3[] Normals()
    {
        var acc = new Vector3[Positions.Length];
        var tris = _lod.Triangles();
        for (int t = 0; t + 2 < tris.Length; t += 3)
        {
            int a = (int)tris[t], b = (int)tris[t + 1], c = (int)tris[t + 2];
            var n = Vector3.Cross(Positions[b] - Positions[a], Positions[c] - Positions[a]);
            acc[a] += n;
            acc[b] += n;
            acc[c] += n;
        }
        for (int i = 0; i < acc.Length; i++)
            acc[i] = acc[i].LengthSquared() > 1e-20f ? Vector3.Normalize(acc[i]) : Vector3.UnitZ;
        return acc;
    }

    public float MaxStretch()
    {
        float worst = 0;
        foreach (var (a, b, rest, _) in _edges)
            if (rest > 1e-6f) worst = MathF.Max(worst, MathF.Abs(Vector3.Distance(Positions[a], Positions[b]) - rest) / rest);
        return worst;
    }
}

public sealed class ClothMeshBinding
{
    private readonly int[] _particle;
    private readonly Vector3[] _offset;

    private ClothMeshBinding(int[] particle, Vector3[] offset)
    {
        _particle = particle;
        _offset = offset;
    }

    public int Count => _particle.Length;

    public int ParticleOf(int vertex) => _particle[vertex];

    public static ClothMeshBinding Bind(IReadOnlyList<Vector3> vertices, IReadOnlyList<Vector3> particles, float maxDistance = 0.05f)
    {
        var particle = new int[vertices.Count];
        var offset = new Vector3[vertices.Count];
        float cell = MathF.Max(maxDistance, 1e-3f);
        var grid = new Dictionary<(int, int, int), List<int>>();
        (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));
        for (int i = 0; i < particles.Count; i++)
        {
            var k = Key(particles[i]);
            if (!grid.TryGetValue(k, out var l)) grid[k] = l = [];
            l.Add(i);
        }
        for (int v = 0; v < vertices.Count; v++)
        {
            var p = vertices[v];
            var (x, y, z) = Key(p);
            int best = -1;
            float bestD = maxDistance * maxDistance;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                        if (grid.TryGetValue((x + dx, y + dy, z + dz), out var list))
                            foreach (int i in list)
                            {
                                float d = Vector3.DistanceSquared(p, particles[i]);
                                if (d <= bestD) { bestD = d; best = i; }
                            }
            particle[v] = best;
            offset[v] = best >= 0 ? p - particles[best] : Vector3.Zero;
        }
        return new ClothMeshBinding(particle, offset);
    }

    public int Bound => _particle.Count(p => p >= 0);

    public void Apply(IReadOnlyList<Vector3> rest, IReadOnlyList<Vector3> particles, Span<Vector3> output)
    {
        for (int v = 0; v < _particle.Length && v < output.Length; v++)
            output[v] = _particle[v] >= 0 ? particles[_particle[v]] + _offset[v] : rest[v];
    }
}
