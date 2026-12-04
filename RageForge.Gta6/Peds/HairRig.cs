/* RAGEFORGE - Hair Rig */

using System.Numerics;
using System.Runtime.CompilerServices;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Peds;

public sealed class HairRig
{
    private static readonly ConditionalWeakTable<DecodedMesh, HairRig> Registry = [];

    private readonly Vector3[] _offsets;
    private readonly int[] _clumpSlot;
    private readonly Vector3[] _clumpAxis;
    private readonly float[] _length;
    private readonly Vector3[] _normals;

    public Groom Groom { get; }
    public Vector3[] Guides { get; }
    public GrownStrand[] Strands { get; }
    public int K { get; }
    public int VerticesPerPoint { get; }

    public HairRig(Groom groom, Vector3[] guides, IReadOnlyList<GrownStrand> strands, IReadOnlyList<Vector3> rootNormals, int verticesPerPoint = 2)
    {
        Groom = groom;
        Guides = guides;
        Strands = [.. strands];
        K = groom.PointsPerStrand;
        VerticesPerPoint = verticesPerPoint;
        int k = K;
        _offsets = new Vector3[Strands.Length * k];
        _length = new float[Strands.Length];
        _normals = new Vector3[Strands.Length];
        _clumpSlot = new int[Strands.Length];
        var slots = new Dictionary<int, int>();
        for (int s = 0; s < Strands.Length; s++)
        {
            var g = Strands[s];
            for (int j = 0; j < k; j++)
            {
                _offsets[s * k + j] = g.Points[j] - Blend(guides, g, j);
                if (j > 0) _length[s] += (g.Points[j] - g.Points[j - 1]).Length();
            }
            var n = rootNormals[g.A] * g.Weights.X + rootNormals[g.B] * g.Weights.Y + rootNormals[g.C] * g.Weights.Z;
            _normals[s] = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ;
            if (g.Clump == 0) continue;
            if (!slots.TryGetValue(g.Clump, out int slot)) slots[g.Clump] = slot = slots.Count + 1;
            _clumpSlot[s] = slot;
        }
        _clumpAxis = new Vector3[slots.Count * k];
        var counts = new int[slots.Count];
        for (int s = 0; s < Strands.Length; s++)
        {
            if (_clumpSlot[s] == 0) continue;
            int c = _clumpSlot[s] - 1;
            counts[c]++;
            for (int j = 0; j < k; j++) _clumpAxis[c * k + j] += _offsets[s * k + j];
        }
        for (int c = 0; c < counts.Length; c++)
            for (int j = 0; j < k; j++) _clumpAxis[c * k + j] /= Math.Max(counts[c], 1);
    }

    public static void Attach(DecodedMesh mesh, HairRig rig) => Registry.AddOrUpdate(mesh, rig);

    public static HairRig? Of(DecodedMesh mesh) => Registry.TryGetValue(mesh, out var rig) ? rig : null;

    private Vector3 Blend(IReadOnlyList<Vector3> guides, GrownStrand g, int j)
    {
        int k = K;
        return guides[g.A * k + j] * g.Weights.X + guides[g.B * k + j] * g.Weights.Y + guides[g.C * k + j] * g.Weights.Z;
    }

    private static Vector3 Unit(Vector3 v, Vector3 fallback)
    {
        float l = v.Length();
        return l > 1e-9f ? v / l : fallback;
    }

    private static Quaternion Arc(Vector3 from, Vector3 to)
    {
        float d = Vector3.Dot(from, to);
        if (d >= 0.999999f) return Quaternion.Identity;
        if (d <= -0.999999f)
        {
            var axis = Vector3.Cross(from, MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        var c = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(c, 1 + d));
    }

    public Vector3[] Evaluate(IReadOnlyList<Vector3> guides, IReadOnlyList<Matrix4x4>? guideRotation, Func<int, Vector3>? restTangent, StrandContext context)
    {
        int k = K, strands = Groom.Strands;
        var frames = new Matrix4x4[strands * k];
        var liveTangents = new Vector3[strands * k];
        Parallel.For(0, strands, g =>
        {
            var root = guideRotation is { } r && g < r.Count ? r[g] : Matrix4x4.Identity;
            for (int j = 0; j < k; j++)
            {
                int at = g * k;
                var bind = restTangent is { } rt ? Unit(Vector3.TransformNormal(rt(at + j), root), Vector3.UnitZ) : Vector3.Zero;
                var live = Unit(guides[at + Math.Min(j + 1, k - 1)] - guides[at + Math.Max(j - 1, 0)], Vector3.Zero);
                liveTangents[at + j] = live.LengthSquared() > 0.5f ? live : bind;
                var bend = bind.LengthSquared() > 0.5f && live.LengthSquared() > 0.5f ? Arc(bind, live) : Quaternion.Identity;
                frames[at + j] = root * Matrix4x4.CreateFromQuaternion(bend);
            }
        });
        var output = new Vector3[Strands.Length * k];
        bool styled = context.Styled;
        float styleScale = Math.Clamp(context.StyleScale, 0f, 2f);
        float bias = Math.Clamp(context.FlyawayClumpBias, -1f, 1f);
        float profScale = Math.Clamp(context.ClumpProfile.X, 0.05f, 2.5f), profExp = Math.Clamp(context.ClumpProfile.Y, 0.05f, 4f);
        float radW = Math.Clamp(context.ClumpRadiusWidth.Apply(1), 0.15f, 2.5f), radL = Math.Clamp(context.ClumpRadiusLength.Apply(1), 0.25f, 2.5f);
        float clumpDamp = Math.Clamp(0.5f * (context.ClumpCurlAmplitude.Multiply + context.ClumpFrizzAmplitude.Multiply), 0.1f, 2f);
        float flyDamp = Math.Clamp(0.5f * (context.FlyawayCurlAmplitude.Multiply + context.FlyawayFrizzAmplitude.Multiply), 0.1f, 2f);
        var clumpStyle = new StrandStyle(0, Math.Clamp(context.ClumpCurlFrizzStart.Apply(0.04f), 0.005f, 0.25f), Math.Clamp(context.ClumpFrizzAmplitude.Add, 0f, 0.03f),
            Math.Clamp(context.ClumpCurlAmplitude.Add, 0f, 0.03f), MathF.Max(context.ClumpFrizzFrequency.Apply(0), 0f), MathF.Max(context.ClumpCurlFrequency.Apply(0), 0f));
        var flyStyle = new StrandStyle(0, Math.Clamp(context.FlyawayCurlFrizzStart.Apply(0.04f), 0.005f, 0.25f), Math.Clamp(context.FlyawayFrizzAmplitude.Add, 0f, 0.03f),
            Math.Clamp(context.FlyawayCurlAmplitude.Add, 0f, 0.03f), MathF.Max(context.FlyawayFrizzFrequency.Apply(0), 0f), MathF.Max(context.FlyawayCurlFrequency.Apply(0), 0f));
        float clumpRandom = Math.Clamp(context.ClumpDirectionRandomness.Add, 0f, 0.5f), flyRandom = Math.Clamp(context.FlyawayDirectionRandomness.Add, 0f, 0.5f);
        float invK = 1f / Math.Max(k - 1, 1);
        Parallel.For(0, Strands.Length, s =>
        {
            var g = Strands[s];
            int g0 = g.A;
            var rootFrame = guideRotation is { } r && g0 < r.Count ? r[g0] : Matrix4x4.Identity;
            var normal = Unit(Vector3.TransformNormal(_normals[s], rootFrame), Vector3.UnitZ);
            int slot = _clumpSlot[s];
            uint seed = HairGrowth.Scramble(unchecked((uint)s * 747796405u + 2891336453u));
            float uFly = (seed & 0xffff) / 65536f, phase = ((seed >> 16) & 0xffff) / 65536f;
            var dirTab = HairGrowth.DirectionTable[HairGrowth.Scramble(seed ^ 0x9e3779b9u) & 63];
            bool promoted = slot > 0 && bias < 0 && uFly < -bias;
            bool pulled = slot == 0 && bias > 0 && uFly < bias;
            bool clumped = slot > 0 && !promoted;
            for (int j = 0; j < k; j++)
            {
                var p = Blend(guides, g, j);
                var frame = frames[g0 * k + j];
                var raw = _offsets[s * k + j];
                if (!styled || j == 0)
                {
                    output[s * k + j] = p + Vector3.TransformNormal(raw, frame);
                    continue;
                }
                float t = j * invK, arc = t * _length[s];
                Vector3 offset;
                if (clumped)
                {
                    var axis = _clumpAxis[(slot - 1) * k + j];
                    float prof = 1 + (profScale - 1) * MathF.Pow(t, profExp);
                    float rw = 1 + (radW - 1) * t;
                    float target = Math.Clamp(prof * rw * clumpDamp * styleScale, 0.05f, 3f);
                    offset = axis + (raw - axis) * (1 + (target - 1) * MathF.Sqrt(t));
                }
                else if (pulled)
                {
                    float pull = Math.Clamp(1 - 0.55f * bias * t, 0.2f, 1f);
                    offset = raw * Math.Clamp(pull * flyDamp * styleScale, 0.1f, 2f);
                }
                else
                {
                    float splay = promoted ? 1 + 0.35f * -bias * t : 1;
                    offset = raw * Math.Clamp(splay * flyDamp * styleScale, 0.1f, 2.5f);
                }
                p += Vector3.TransformNormal(offset, frame);
                var style = clumped ? clumpStyle : flyStyle;
                float random = clumped ? clumpRandom : flyRandom;
                float extra = promoted ? 0.005f * -bias * t : 0;
                if (!style.Flat || random > 1e-5f || extra > 1e-5f)
                {
                    var tn = liveTangents[g0 * k + j];
                    var ax = normal - tn * Vector3.Dot(normal, tn);
                    if (ax.LengthSquared() < 1e-6f)
                    {
                        var fb = MathF.Abs(tn.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
                        ax = fb - tn * Vector3.Dot(fb, tn);
                    }
                    var xa = Unit(ax, Vector3.UnitX);
                    var ya = Vector3.Cross(tn, xa);
                    var d2 = style.Flat ? Vector2.Zero : HairGrowth.StyleOffset(style, seed, phase, arc) * radL;
                    float drift = MathF.Min(random * arc * 0.22f * t + extra, 0.025f);
                    d2 += dirTab * drift;
                    var disp = xa * d2.X + ya * d2.Y;
                    float dl = disp.Length();
                    if (dl > 0.035f) disp *= 0.035f / dl;
                    p += disp;
                }
                output[s * k + j] = p;
            }
        });
        return output;
    }

    public void Write(DecodedMesh mesh, IReadOnlyList<Vector3> points)
    {
        int k = K, per = VerticesPerPoint;
        if (mesh.Positions.Count != Strands.Length * k * per) return;
        var positions = mesh.Positions;
        var normals = mesh.Normals;
        Parallel.For(0, Strands.Length, s =>
        {
            var tangent = Vector3.UnitZ;
            for (int j = 0; j < k; j++)
            {
                var p = points[s * k + j];
                var step = j + 1 < k ? points[s * k + j + 1] - p : p - points[s * k + j - 1];
                if (step.LengthSquared() > 1e-12f) tangent = Vector3.Normalize(step);
                int v = (s * k + j) * per;
                for (int c = 0; c < per; c++)
                {
                    positions[v + c] = new Vec3(p.X, p.Y, p.Z);
                    if (normals is not null && v + c < normals.Count) normals[v + c] = new Vec3(tangent.X, tangent.Y, tangent.Z);
                }
            }
        });
    }
}
