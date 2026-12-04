/* RAGEFORGE - Hair Colliders */

using System.Numerics;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Physics;

namespace RageForge.Gta6.Peds;

public readonly record struct StrandTaper(Vector3 A, Vector3 B, float RadiusA, float RadiusB)
{
    public float Distance(Vector3 p)
    {
        var ab = B - A;
        float ll = ab.LengthSquared();
        float t = ll > 0 ? Math.Clamp(Vector3.Dot(p - A, ab) / ll, 0f, 1f) : 0f;
        return (p - (A + ab * t)).Length() - (RadiusA + t * (RadiusB - RadiusA));
    }
}

public readonly record struct StrandBox(Vector3 Centre, Vector3 AxisX, Vector3 AxisY, Vector3 AxisZ, Vector3 Half)
{
    public float Distance(Vector3 p)
    {
        var d = p - Centre;
        var q = new Vector3(MathF.Abs(Vector3.Dot(d, AxisX)), MathF.Abs(Vector3.Dot(d, AxisY)), MathF.Abs(Vector3.Dot(d, AxisZ))) - Half;
        float outside = Vector3.Max(q, Vector3.Zero).Length();
        return outside + MathF.Min(MathF.Max(q.X, MathF.Max(q.Y, q.Z)), 0f);
    }
}

public sealed class HairColliders
{
    public const float Falloff = 0.03f;

    private readonly StrandTaper[] _tapers;
    private readonly StrandBox[] _boxes;

    public HairColliders(IEnumerable<StrandTaper> tapers, IEnumerable<StrandBox> boxes)
    {
        _tapers = [.. tapers];
        _boxes = [.. boxes];
    }

    public int Tapers => _tapers.Length;

    public int Boxes => _boxes.Length;

    public bool IsEmpty => _tapers.Length == 0 && _boxes.Length == 0;

    public float Distance(Vector3 p)
    {
        float best = float.MaxValue;
        foreach (var t in _tapers) best = MathF.Min(best, t.Distance(p));
        foreach (var b in _boxes) best = MathF.Min(best, b.Distance(p));
        return best;
    }

    public float Damp(Vector3 p) => IsEmpty ? 0f : Math.Clamp(1f - Distance(p) / Falloff, 0f, 1f);

    public float StyleWeight(Vector3 p, float strength) => MathF.Min(1f - MathF.Round(3f * Damp(p), MidpointRounding.AwayFromZero) / 3f, strength);

    private float Shape(int i, Vector3 p) => i < _tapers.Length ? _tapers[i].Distance(p) : _boxes[i - _tapers.Length].Distance(p);

    private float Nearest(Vector3 p, out int index)
    {
        float best = float.MaxValue;
        index = -1;
        for (int i = 0; i < _tapers.Length; i++)
            if (_tapers[i].Distance(p) is var d && d < best) (best, index) = (d, i);
        for (int i = 0; i < _boxes.Length; i++)
            if (_boxes[i].Distance(p) is var d && d < best) (best, index) = (d, _tapers.Length + i);
        return best;
    }

    public Vector3 PushOut(Vector3 p, float margin)
    {
        if (IsEmpty) return p;
        const float E = 1e-4f;
        for (int round = 0; round < 4; round++)
        {
            float d = Nearest(p, out int i) - margin;
            if (d >= 0 || i < 0) break;
            var n = new Vector3(
                Shape(i, p + new Vector3(E, 0, 0)) - Shape(i, p - new Vector3(E, 0, 0)),
                Shape(i, p + new Vector3(0, E, 0)) - Shape(i, p - new Vector3(0, E, 0)),
                Shape(i, p + new Vector3(0, 0, E)) - Shape(i, p - new Vector3(0, 0, E))) / (2 * E);
            float l = n.Length();
            if (l < 1e-6f) break;
            p -= d * n / l;
        }
        return p;
    }

    public HairColliders Near(Vector3 centre, float radius)
    {
        var tapers = _tapers.Where(t => t.Distance(centre) < radius).ToList();
        var boxes = _boxes.Where(b => b.Distance(centre) < radius).ToList();
        return tapers.Count == _tapers.Length && boxes.Count == _boxes.Length ? this : new HairColliders(tapers, boxes);
    }

    public static HairColliders From(IEnumerable<ClothCollider> colliders)
    {
        var tapers = new List<StrandTaper>();
        var boxes = new List<StrandBox>();
        foreach (var c in colliders)
        {
            var w = c.World;
            float scale = MathF.Cbrt(MathF.Abs(w.GetDeterminant()));
            if (!(scale > 0) || !float.IsFinite(scale)) scale = 1;
            switch (c.Kind)
            {
                case ColliderKind.Sphere:
                    tapers.Add(new StrandTaper(w.Translation, w.Translation, c.RadiusPositive * scale, c.RadiusPositive * scale));
                    break;
                case ColliderKind.TaperedCapsule:
                {
                    float half = 0.5f * c.Length;
                    tapers.Add(new StrandTaper(Vector3.Transform(new Vector3(0, -half, 0), w), Vector3.Transform(new Vector3(0, half, 0), w), c.RadiusNegative * scale, c.RadiusPositive * scale));
                    break;
                }
                case ColliderKind.Box:
                {
                    var ax = new Vector3(w.M11, w.M12, w.M13);
                    var ay = new Vector3(w.M21, w.M22, w.M23);
                    var az = new Vector3(w.M31, w.M32, w.M33);
                    float lx = ax.Length(), ly = ay.Length(), lz = az.Length();
                    if (lx < 1e-9f || ly < 1e-9f || lz < 1e-9f) break;
                    var half = (c.Max - c.Min) * 0.5f;
                    boxes.Add(new StrandBox(Vector3.Transform((c.Min + c.Max) * 0.5f, w), ax / lx, ay / ly, az / lz, new Vector3(half.X * lx, half.Y * ly, half.Z * lz)));
                    break;
                }
            }
        }
        return new HairColliders(tapers, boxes);
    }
}

public sealed class HairBodies
{
    private readonly string _root;
    private readonly Dictionary<string, IndexEntry> _fragments;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<BodyPiece>> _pieces = new(StringComparer.OrdinalIgnoreCase);

    private HairBodies(string root, Dictionary<string, IndexEntry> fragments)
    {
        _root = root;
        _fragments = fragments;
    }

    public static HairBodies Load(string root, IReadOnlyList<IndexEntry> index) =>
        new(root, index.Where(e => e.Tag == "ft" && e.Name.EndsWith("_bounds", StringComparison.OrdinalIgnoreCase) || e.Tag == "ft" && e.Name.StartsWith("char_bipedbounds_", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Size).First(), StringComparer.OrdinalIgnoreCase));

    public List<BodyPiece> Of(string fragment) => _pieces.GetOrAdd(fragment, name =>
    {
        if (!_fragments.TryGetValue(name, out var e)) return [];
        try { return BodyBounds.Pieces(e.Load(Path.Combine(_root, e.Archive), withGfx: false)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException) { return []; }
    });

    public (List<BodyPiece> Pieces, string Note) For(PedCharacter character)
    {
        var names = character.Pieces.Select(p => p.Entry.Name.ToLowerInvariant()).ToList();
        bool female = names.Any(n => n.Contains("_fr1_", StringComparison.Ordinal));
        bool male = names.Any(n => n.Contains("_mr1_", StringComparison.Ordinal));
        if (!female && !male) return ([], "no biped body");
        string sex = female ? "female" : "male";
        string body = BodyBounds.DefaultBoundsOf(female);
        var pieces = new List<BodyPiece>(Of(body));
        if (pieces.Count == 0) return ([], $"{body} not found");
        int worn = 0;
        foreach (var n in names)
            if (Of($"char_bipedbounds_{sex}_{n}") is { Count: > 0 } extra)
            {
                pieces.AddRange(extra);
                worn++;
            }
        return (pieces, $"{body} + {worn} garment bounds");
    }

    public static HairColliders Evaluate(IEnumerable<BodyPiece> pieces, IReadOnlyDictionary<uint, Matrix4x4> boneWorld) =>
        HairColliders.From(ClothCollider.FromPieces(pieces, boneWorld));

    public static Dictionary<uint, Matrix4x4> BindWorld(IEnumerable<Skeleton> skeletons)
    {
        var map = new Dictionary<uint, Matrix4x4>();
        foreach (var s in skeletons)
            foreach (var b in s.Bones)
                map.TryAdd(b.NameHash, b.Bind);
        return map;
    }
}
