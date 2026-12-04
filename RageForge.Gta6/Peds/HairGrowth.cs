/* RAGEFORGE - Hair Growth */

using System.Numerics;

namespace RageForge.Gta6.Peds;

public readonly record struct GrownStrand(Vector3[] Points, int A, int B, int C, Vector3 Weights, byte Variant, int Clump = 0);

public readonly record struct StrandStyle(float Bend, float Fade, float Noise, float Curl, float NoiseFrequency, float CurlFrequency)
{
    public bool Flat => (Noise == 0 || NoiseFrequency == 0) && (Curl == 0 || CurlFrequency == 0);
}

public sealed record StyleRecord(Vector2 Low, Vector2 High, uint[] Samples)
{
    public Vector3 At(float u)
    {
        int n = Samples.Length;
        if (n == 0) return new Vector3(0, 0, u);
        static Vector3 D(uint v) => new((v & 1023) / 1023f, ((v >> 10) & 1023) / 1023f, (v >> 20) / 4095f);
        float x = Math.Clamp(u, 0f, 1f) * (n - 1);
        int i = Math.Min((int)x, Math.Max(n - 2, 0));
        var a = D(Samples[i]);
        var b = D(Samples[Math.Min(i + 1, n - 1)]);
        var m = Vector3.Lerp(a, b, Math.Clamp(x - i, 0f, 1f));
        return new Vector3(Low.X + (High.X - Low.X) * m.X, Low.Y + (High.Y - Low.Y) * m.Y, m.Z);
    }

    public void Apply(Vector3[] pts, Func<float, Vector3> up, Func<Vector3, float>? strength = null)
    {
        int k = pts.Length;
        if (k < 2 || Samples.Length == 0) return;
        var arc = new float[k];
        for (int j = 1; j < k; j++) arc[j] = arc[j - 1] + (pts[j] - pts[j - 1]).Length();
        float total = arc[k - 1];
        if (total <= 1e-6f) return;
        var source = (Vector3[])pts.Clone();
        for (int j = 0; j < k; j++)
        {
            var shape = At(j / (float)(k - 1));
            float z = Math.Clamp(shape.Z, 0f, 1f);
            float s = z * total;
            int i = 1;
            while (i < k - 1 && arc[i] <= s) i++;
            float segment = MathF.Max(arc[i] - arc[i - 1], 1e-9f);
            var e = source[i] - source[i - 1];
            var basePoint = source[i - 1] + e * Math.Clamp((s - arc[i - 1]) / segment, 0f, 1f);
            var t = e / MathF.Max(e.Length(), 1e-9f);
            var axis = up(z);
            var across = axis - t * Vector3.Dot(axis, t);
            float length = across.Length();
            if (length < 1e-6f)
            {
                pts[j] = basePoint;
                continue;
            }
            across /= length;
            float ox = shape.X, oy = shape.Y;
            if (strength is not null)
            {
                float reach = MathF.Sqrt(ox * ox + oy * oy);
                float f = reach > 1e-9f ? Math.Clamp((0.0008f + strength(basePoint) * (reach - 0.0008f)) / reach, 0f, 1f) : 0f;
                ox *= f;
                oy *= f;
            }
            pts[j] = basePoint + across * ox + Vector3.Cross(across, t) * oy;
        }
    }
}

public static class HairGrowth
{
    private const float Tiny = 0.0009765625f;
    private static readonly byte[] DefaultSteps = [64, 128, 191];

    public static (int Triangle, uint Pick) Pick(uint strand, byte[] density, float scale)
    {
        uint t = (uint)Math.Max(1, density.Length);
        uint v3 = 0xef3efb11u + strand * 1664525u;
        uint tri = 0, v20 = 0;
        for (uint i = 0; i < 4; i++)
        {
            uint s0 = i * 1664525u + 0x86945bedu;
            uint v11 = s0 * 0x153e39ceu + v3;
            uint v5 = 0x31cd17d1u * v11 + 0x153e39ceu;
            uint v6 = v5 * v11 + 0x31cd17d1u;
            uint v7 = v6 * v5 + s0;
            v5 ^= v5 >> 16;
            v6 ^= v6 >> 16;
            v7 ^= v7 >> 16;
            uint v8 = v7 * v5 + ((v11 >> 16) ^ v11);
            tri = (v8 >> 16) % t;
            uint v10 = v8 * v6 + v5;
            uint a = v10 * v8 + v6;
            uint b = a * v10 + v7;
            v20 = a >> 8;
            float r = (b & 0xffffff) * (1f / 16777216f);
            float p = Math.Clamp((tri < density.Length ? density[tri] : 0) * scale, 0f, 1f);
            if (r < p) break;
        }
        return ((int)tri, v20);
    }

    public static (uint Seed, Vector3 Weights) SeedBary(uint triangle, uint groomSeed, uint pick)
    {
        uint seed = triangle * 961u + groomSeed * 566029u + pick * 31u;
        static uint Mad(uint x, uint c) => 0x00c083c5u * (x & 0xffffff) + c;
        uint x1 = Mad(seed, 0x3c6ef35f);
        uint x2 = Mad(x1, 0x3c6ef35f);
        uint x3 = Mad(x2, x1);
        uint x4 = Mad(x3, x2);
        uint y1 = x3 ^ (x3 >> 12), y2 = x4 ^ (x4 >> 12);
        uint x5 = Mad(y2, y1);
        uint x6 = Mad(x5, y2);
        static float F(uint x) => ((x & 0xffffff) ^ (x >> 12)) * (1f / 16777216f);
        float r1 = F(x5), r2 = F(x6);
        float s = MathF.Sqrt(r1);
        return (seed, new Vector3(1 - s, (1 - r2) * s, r2 * s));
    }

    public struct Draws(uint state)
    {
        private uint _state = state;

        public float Next()
        {
            _state = _state * 747796405u + 2891336453u;
            uint st = _state;
            uint w = ((st >> (int)((st >> 28) + 4)) ^ st) * 277803737u;
            return (((w >> 22) ^ w) & 0xffffff) * (1f / 16777216f);
        }
    }

    public static readonly Vector2[] DirectionTable =
    [
        new(-0.610765994f, 0.449018002f), new(-0.343364f, -0.941099226f), new(0.897336006f, -0.923520625f), new(-0.0722979978f, 0.386516005f),
        new(0.27097401f, -0.138035998f), new(0.267190009f, -0.87481302f), new(-0.757622004f, -0.492110014f), new(-0.995300114f, 0.0967739969f),
        new(-0.121434003f, -0.450300008f), new(-0.429242015f, -0.0210880004f), new(-0.934080005f, 0.929441988f), new(-0.998046815f, -0.960753202f),
        new(-0.540026009f, -0.274147987f), new(-0.677601993f, -0.859920025f), new(0.350566f, 0.179662004f), new(-0.735037982f, 0.196873993f),
        new(-0.659474015f, 0.73082602f), new(0.501875997f, -0.756280005f), new(-0.00613400014f, -0.972716391f), new(0.704397976f, -0.226659998f),
        new(-0.292275995f, 0.55497998f), new(-0.0329900011f, 0.132054001f), new(0.0993380025f, -0.63438803f), new(-0.429610014f, -0.673879981f),
        new(0.158178002f, 0.595264018f), new(-0.817743421f, -0.222205997f), new(-0.976195574f, 0.511582017f), new(-0.939023972f, -0.705435991f),
        new(-0.186194003f, -0.164159998f), new(0.572618008f, -0.514634013f), new(-0.367655993f, 0.264503986f), new(-0.0195620004f, -0.741752028f),
        new(0.218482003f, -0.00705000013f), new(-0.286233991f, -0.646899998f), new(0.816096008f, -0.675284028f), new(-0.516282022f, 0.701834023f),
        new(0.209266007f, 0.264564008f), new(0.700673997f, -0.958738983f), new(-0.520982027f, 0.87023598f), new(0.691457987f, -0.724478006f),
        new(0.464094013f, 0.00302199996f), new(-0.075534001f, -0.326151997f), new(0.448042005f, -0.444808006f), new(-0.0362260006f, 0.616566002f),
        new(-0.936216414f, 0.363628f), new(-0.889950216f, 0.216711998f), new(-0.553758025f, 0.0368960015f), new(-0.785700023f, 0.835322022f),
        new(-0.582934022f, -0.546249986f), new(0.725149989f, -0.515428007f), new(0.383648008f, -0.271768004f), new(-0.0707120001f, -0.0163880009f),
        new(0.166843995f, -0.234533995f), new(0.42869401f, 0.321512014f), new(0.228676006f, -0.364360005f), new(-0.969359398f, -0.383525997f),
        new(0.974120021f, -0.76079601f), new(-0.314859986f, -0.215430006f), new(0.0630199984f, -0.384319991f), new(-0.782648027f, 0.53263998f),
        new(0.502488017f, -0.933713794f), new(-0.608142018f, 0.220679998f), new(0.569872022f, -0.0992759988f), new(0.128330007f, 0.132175997f),
    ];

    public static uint Scramble(uint st)
    {
        uint w = ((st >> (int)((st >> 28) + 4)) ^ st) * 277803737u;
        return (w >> 22) ^ w;
    }

    public static Vector2 StyleOffset(StrandStyle style, uint seed, float draw, float s)
    {
        var n = Vector2.Zero;
        if (style.NoiseFrequency != 0 && style.Noise != 0)
        {
            float x = 4 * s * style.NoiseFrequency;
            uint i = (uint)x;
            float f = x - MathF.Floor(x);
            uint s0 = (seed + i) * 747796405u + 2891336453u;
            uint s1 = s0 + 747796405u;
            var a = DirectionTable[Scramble(s0) & 63];
            var c = DirectionTable[Scramble(s1) & 63];
            n = (a + f * (c - a)) * style.Noise;
        }
        if (style.CurlFrequency != 0 && style.Curl != 0)
        {
            float x = style.CurlFrequency * s + draw;
            float phase = MathF.Tau * (x - MathF.Truncate(x));
            n += new Vector2(MathF.Sin(phase), MathF.Cos(phase)) * style.Curl;
        }
        float k = style.Fade == 0 ? 1 : Math.Clamp(2 * s / style.Fade - 1, 0f, 1f);
        return n * k;
    }

    public static void ApplyCurl(Vector3[] points, StrandStyle style, uint seed, float draw, Vector3 axis)
    {
        if (style.Flat || points.Length < 2) return;
        var walk = (Vector3[])points.Clone();
        Vector3? first = null;
        for (int j = 1; j < walk.Length && first is null; j++)
            if ((walk[j] - walk[j - 1]).Length() > 1e-9f) first = walk[j] - walk[j - 1];
        if (first is not { } t) return;
        float s = 0;
        for (int j = 0; j < walk.Length; j++)
        {
            if (j > 0)
            {
                var e = walk[j] - walk[j - 1];
                float l = e.Length();
                if (l > 1e-9f)
                {
                    t = e;
                    s += l;
                }
            }
            var tn = Vector3.Normalize(t);
            var x = axis - tn * Vector3.Dot(axis, tn);
            float xl = x.Length();
            if (xl < 1e-9f) continue;
            x /= xl;
            var y = Vector3.Cross(tn, x);
            var o = StyleOffset(style, seed, draw, s);
            points[j] = walk[j] + o.X * x + o.Y * y;
        }
    }

    public static byte Variant(float draw, Vector3 steps) =>
        (byte)((draw < steps.X ? 0 : 1) + (draw < steps.Y ? 0 : 1) + (draw < steps.Z ? 0 : 1));

    public static float Length(float blend, float draw, (float Amount, float Lowest) variation)
    {
        float k = variation.Lowest + draw * (1 - variation.Lowest);
        return blend + (blend * k - blend) * variation.Amount;
    }

    public static Vector3[] Grow(int k, float length, Func<int, Vector3> blend)
    {
        var output = new Vector3[k];
        if (k == 0) return output;
        var p = blend(0);
        output[0] = p;
        float used = 0;
        for (int j = 1; j < k; j++)
        {
            var e = blend(j) - p;
            float le = MathF.Max(e.Length(), 1.1920929e-7f);
            float step = MathF.Min(le, MathF.Max(length - used, 0));
            if (step <= Tiny) step = 0;
            used += step;
            p += e * (step / le);
            output[j] = p;
        }
        return output;
    }

    public static Vector3[]? Settle(Groom groom, HairColliders? colliders = null, Func<Vector3, Vector3>? contain = null)
    {
        if (groom.Simulation is not { } sim) return null;
        int k = groom.PointsPerStrand;
        int n = groom.Points.Length;
        if (k < 2 || sim.Compliance.Length != n || sim.Rest.Length != n || sim.PointW.Length != n || sim.Leash.Length is not 0 && sim.Leash.Length != n) return null;
        const float Dt = 0.06f;
        var gravity = new Vector3(0, 0, -9.8f);
        float exponent = 3f * sim.LeashExponent / 255f;
        float lo = MathF.Max(0.8f - 0.00235f * sim.LeashExponent, 0f), hi = MathF.Min(1.2f + 0.00235f * sim.LeashExponent, 2f);
        float timeScale = lo + 15f * Dt * (hi - lo);
        float damp = Math.Clamp(1f - Dt * sim.Damping, 1e-6f, 1f);
        static Vector3 Unit(Vector3 v, Vector3 fallback) { float l = v.Length(); return l > 1e-9f ? v / l : fallback; }
        var output = (Vector3[])groom.Points.Clone();
        bool collide = colliders is { IsEmpty: false };
        var restDepth = collide ? groom.Points.Select(p => MathF.Min(colliders!.Distance(p), 0f)).ToArray() : [];
        HairColliders? near = null;
        Vector3 Out(int i, Vector3 p) => near is { IsEmpty: false } ? near.PushOut(p, restDepth[i]) : p;
        var x = new Vector3[k];
        var start = new Vector3[k];
        var velocity = new Vector3[k];
        for (int s = 0; s < groom.Strands; s++)
        {
            int at = s * k;
            var b = groom.Points.AsSpan(at, k);
            float A(int j) => MathF.Max(sim.PointW[at + j], 0f);
            float C(int j) => sim.Compliance[at + j];
            float L(int j) => MathF.Max(sim.Rest[at + j], 1e-6f);
            float Radius(int j) => sim.Leash.Length == 0 ? 4f * A(j) * C(j) : sim.Leash[at + j];
            float Pull(int j, float distance)
            {
                float c = exponent > 0 ? C(j) * timeScale * MathF.Min(MathF.Pow(Radius(j) / MathF.Max(distance, 1e-9f), exponent), 1e6f) : C(j);
                return 1f / (1f + A(j) * c / (Dt * Dt));
            }
            near = collide ? colliders!.Near(b[0], MathF.Max(sim.Rest[at], 0f) + HairColliders.Falloff + 0.05f) : null;
            bool finite = true;
            for (int j = 0; j < k && finite; j++) finite = float.IsFinite(b[j].X) && float.IsFinite(b[j].Y) && float.IsFinite(b[j].Z);
            if (!finite) continue;
            x[0] = b[0];
            for (int j = 1; j < k; j++) x[j] = Out(at + j, x[j - 1] + Unit(b[j] - b[j - 1] + gravity * (C(j) * A(j)), -Vector3.UnitZ) * L(j));
            Array.Clear(velocity);
            float total = L(0);
            for (int step = 0; step < 300; step++)
            {
                Array.Copy(x, start, k);
                for (int j = 1; j < k; j++)
                {
                    velocity[j] = (velocity[j] + gravity * (Dt * 0.5f)) * damp;
                    var p = start[j] + velocity[j] * Dt;
                    x[j] = Out(at + j, p + (b[j] - p) * Pull(j, (p - b[j]).Length()));
                }
                float remaining = total;
                for (int j = 1; j < k; j++)
                {
                    float lj = L(j);
                    float ahead = 0;
                    if (j + 1 < k)
                    {
                        float stretch = (x[j + 1] - x[j]).Length() / L(j + 1) - 1f;
                        ahead = Math.Clamp(stretch * 2f * Math.Clamp(1f - lj / MathF.Max(remaining, 1e-6f), 0f, 1f), 0f, 1f);
                    }
                    remaining -= lj;
                    var toward = j + 1 < k ? x[j] - x[j - 1] + (x[j + 1] - x[j]) * ahead : x[j] - x[j - 1];
                    x[j] = x[j - 1] + Unit(toward, b[j] - b[j - 1]) * lj;
                    if (sim.BendOn && j >= 2)
                    {
                        var u = Unit(b[j - 2] - b[j - 1], Vector3.UnitZ);
                        var w = Unit(x[j - 2] - x[j - 1], u);
                        float cq = Vector3.Dot(u, w);
                        var axis = Vector3.Cross(u, w);
                        var rest = b[j] - b[j - 1];
                        var target = cq > -0.999f ? rest * cq + Vector3.Cross(axis, rest) + axis * (Vector3.Dot(axis, rest) / (1 + cq)) : rest;
                        float closeness = near is { IsEmpty: false } ? near.Damp(x[j]) : 0f;
                        float cb = MathF.Max(MathF.Max(sim.Bend[at + j], 0f) + 0.3937f * MathF.Floor(127f * MathF.Pow(closeness, 8)), 0.001f * MathF.Min(1f / (360f * Dt), 1f));
                        float h = 0.5f / (1f + A(j) * cb / (Dt * Dt));
                        var delta = (target - (x[j] - x[j - 1])) * h;
                        x[j] += delta;
                        x[j - 1] -= delta;
                    }
                }
                if (contain is not null)
                    for (int j = 1; j < k; j++) x[j] = contain(x[j]);
                float moved = 0;
                for (int j = 1; j < k; j++)
                {
                    var d = x[j] - start[j];
                    velocity[j] = d / Dt;
                    moved = MathF.Max(moved, d.Length());
                }
                if (moved < 5e-5f) break;
            }
            x.CopyTo(output, at);
        }
        return output;
    }

    public static int FullCount(Groom groom)
    {
        int total = 0;
        for (int t = 0; t + 3 < groom.TriCounts.Length; t += 4) total += groom.TriCounts[t] + groom.TriCounts[t + 1];
        return total;
    }

    public static List<GrownStrand>? Coat(Groom groom, float share, HairColliders? colliders = null, StrandMaterialMap? materialMap = null)
    {
        int k = groom.PointsPerStrand, tris = groom.Roots.Length / 3;
        if (k == 0 || tris == 0 || groom.TriCounts.Length != tris * 4 || share <= 0) return null;
        share = Math.Clamp(share, 0f, 1f);
        var pts = groom.Points;
        var output = new List<GrownStrand>();
        (int A, int B, int C) Tri(int t) => (groom.Roots[3 * t], groom.Roots[3 * t + 1], groom.Roots[3 * t + 2]);
        Vector3 Unit(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-24f ? Vector3.Normalize(v) : fallback;
        Vector3 Normal(int t)
        {
            var (a, b, c) = Tri(t);
            return Unit(Vector3.Cross(pts[b * k] - pts[a * k], pts[c * k] - pts[a * k]), Vector3.UnitZ);
        }
        Vector3 Blend(int t, Vector3 w, int j)
        {
            var (a, b, c) = Tri(t);
            return pts[a * k + j] * w.X + pts[b * k + j] * w.Y + pts[c * k + j] * w.Z;
        }
        float Mix(int t, Vector3 w, Func<int, float> f)
        {
            var (a, b, c) = Tri(t);
            return f(a) * w.X + f(b) * w.Y + f(c) * w.Z;
        }
        float LengthAt(int t, Vector3 w, float d) =>
            groom.Lengths.Length == groom.Strands ? Length(Mix(t, w, s => groom.Lengths[s]), d, groom.LengthVariation) : float.MaxValue;
        Vector3 Steps(int t, Vector3 w)
        {
            if (materialMap is not null && groom.RootUvs.Length == groom.Strands)
            {
                var (ra, rb, rc) = Tri(t);
                var uv = groom.RootUvs[ra] * w.X + groom.RootUvs[rb] * w.Y + groom.RootUvs[rc] * w.Z;
                return materialMap.Steps(uv.X, uv.Y);
            }
            float Step(int q) => Mix(t, w, s => groom.PickSteps.Length == groom.Strands * 4 ? groom.PickSteps[s * 4 + q] : DefaultSteps[q]) / 255f;
            return new Vector3(Step(0), Step(1), Step(2));
        }
        GrownStrand Strand(Vector3[] points, int t, Vector3 w, byte variant, int clump = 0)
        {
            var (a, b, c) = Tri(t);
            return new GrownStrand(points, a, b, c, w, variant, clump);
        }
        Func<Vector3, float>? styleStrength = colliders is { IsEmpty: false } ? p => colliders.StyleWeight(p, 1f) : null;

        bool shaped = groom.Styles.Length > 0 && groom.Twist.Length == groom.Strands * 4;
        void Shape(Vector3[] line, Vector3 nr, float d, (int Guide, float Weight)[] guides, Vector3? frame)
        {
            if (!shaped || line.Length < 2) return;
            int pick;
            if (groom.StyleSteps.Length == groom.Strands * 4)
            {
                float Sum(int q) => guides.Sum(g => g.Weight * groom.StyleSteps[4 * g.Guide + q] / 255f);
                pick = Math.Min(Variant(d, new Vector3(Sum(0), Sum(1), Sum(2))), groom.Styles.Length - 1);
            }
            else
            {
                pick = Math.Min((int)(d * groom.Styles.Length), groom.Styles.Length - 1);
            }
            var knots = new float[4];
            for (int q = 0; q < 4; q++) knots[q] = guides.Sum(g => g.Weight * (groom.Twist[4 * g.Guide + q] * (MathF.Tau / 255f) - MathF.PI));
            var e1 = Unit(Vector3.Cross(nr, MathF.Abs(nr.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX), Vector3.UnitX);
            var e2 = Vector3.Cross(nr, e1);
            float x7919 = d * 7919f;
            float phi = (x7919 - MathF.Floor(x7919)) * MathF.Tau;
            var r0 = frame ?? e1 * MathF.Cos(phi) + e2 * MathF.Sin(phi);
            int count = line.Length;
            var tangents = new Vector3[count];
            for (int j = 0; j < count; j++) tangents[j] = Unit(line[Math.Min(j + 1, count - 1)] - line[Math.Max(j - 1, 0)], nr);
            groom.Styles[pick].Apply(line, z =>
            {
                float x = z * 3;
                int s = Math.Min((int)x, 2);
                float th = knots[s] + (knots[s + 1] - knots[s]) * (x - s);
                var t = tangents[Math.Min((int)MathF.Round(z * (count - 1), MidpointRounding.AwayFromZero), count - 1)];
                var nn = Unit(r0 - t * Vector3.Dot(r0, t), nr);
                var b = Vector3.Cross(t, nn);
                return nn * MathF.Cos(th) + b * MathF.Sin(th);
            }, styleStrength);
        }
        Vector3 PlaneAxis(Vector3[] line, int t)
        {
            var nr = Normal(t);
            var (a, b, _) = Tri(t);
            var edge = Unit(pts[b * k] - pts[a * k], Vector3.UnitX);
            var head = line.Length > 1 ? line[1] - line[0] : Vector3.Zero;
            var inPlane = head - nr * Vector3.Dot(head, nr);
            var heading = Unit(inPlane.LengthSquared() > 1e-12f ? inPlane : edge - nr * Vector3.Dot(edge, nr), edge);
            return Unit(Vector3.Cross(nr, heading), heading);
        }
        (int, float)[] Guides(int t, Vector3 w)
        {
            var (a, b, c) = Tri(t);
            return [(a, w.X), (b, w.Y), (c, w.Z)];
        }

        var density = new byte[tris];
        for (int t = 0; t < tris; t++) density[t] = groom.TriCounts[4 * t];
        int top = density.Max();
        int n = (int)MathF.Round(density.Sum(d => (float)d) * share);
        if (top > 0)
            for (uint i = 0; i < n; i++)
            {
                var (ti, pick) = Pick(i, density, 1f / top);
                var (seed, w) = SeedBary((uint)ti, groom.Seed, pick);
                var draws = new Draws(seed);
                float dLen = draws.Next();
                draws.Next();
                float dVar = draws.Next();
                var points = Grow(k, LengthAt(ti, w, dLen), j => Blend(ti, w, j));
                ApplyCurl(points, groom.Curl, seed, dLen, PlaneAxis(points, ti));
                Shape(points, Normal(ti), dVar, Guides(ti, w), null);
                output.Add(Strand(points, ti, w, Variant(dVar, Steps(ti, w))));
            }

        float Pull(float f)
        {
            if (groom.Profile.Length != 16) return 1;
            float x = Math.Clamp(f, 0, 1) * 15;
            int i = Math.Min((int)x, 14);
            return groom.Profile[i] + (groom.Profile[i + 1] - groom.Profile[i]) * (x - i);
        }
        float Total(Vector3[] centre)
        {
            float total = 0;
            for (int j = 1; j < centre.Length; j++) total += (centre[j] - centre[j - 1]).Length();
            return MathF.Max(total, 1e-9f);
        }
        Vector3[] Walk(Vector3[] centre, Vector3 fa, Vector3 fb, float radius, float tx, float ty, float len, Vector3 nr)
        {
            float total = Total(centre);
            Vector3 Off(float f) => (1 - Pull(f)) * radius * (tx * fa + ty * fb);
            var output = new Vector3[centre.Length];
            var p = centre[0] + Off(0);
            output[0] = p;
            float arc = 0, used = 0;
            for (int j = 1; j < centre.Length; j++)
            {
                var e = centre[j] - centre[j - 1];
                float seg = e.Length();
                arc += seg;
                var target = centre[j] + Off(arc / total);
                float step = MathF.Min(seg, MathF.Max(len - used, 0));
                if (step <= Tiny) step = 0;
                used += step;
                p += Unit(target - p, Unit(e, nr)) * step;
                output[j] = p;
            }
            return output;
        }
        Vector3 Transport(Vector3 v, Vector3 a, Vector3 b)
        {
            float c = Math.Clamp(Vector3.Dot(a, b), -1, 1);
            if (c >= 0.999999f) return v;
            if (c <= -0.999999f) return -v;
            var axis = Vector3.Cross(a, b);
            return v * c + Vector3.Cross(axis, v) + axis * (Vector3.Dot(axis, v) / (1 + c));
        }
        Vector3[] WalkTransport(Vector3[] centre, Vector3 fa, Vector3 fb, float radius, float tx, float ty, float len, Vector3 nr)
        {
            float total = Total(centre);
            var dir = tx * fa + ty * fb;
            var previous = Unit(centre[Math.Min(1, centre.Length - 1)] - centre[0], nr);
            var output = new Vector3[centre.Length];
            var p = centre[0] + (1 - Pull(0)) * radius * dir;
            output[0] = p;
            float arc = 0, used = 0;
            for (int j = 1; j < centre.Length; j++)
            {
                var e = centre[j] - centre[j - 1];
                float seg = e.Length();
                arc += seg;
                var tangent = Unit(e, previous);
                dir = Transport(dir, previous, tangent);
                var offset = dir;
                if (j + 1 < centre.Length)
                {
                    var next = Unit(centre[j + 1] - centre[j], tangent);
                    offset = Transport(dir, tangent, Unit(tangent + next, tangent));
                }
                var target = centre[j] + (1 - Pull(arc / total)) * radius * offset;
                float step = MathF.Min(seg, MathF.Max(len - used, 0));
                if (step <= Tiny) step = 0;
                used += step;
                p += Unit(target - p, tangent) * step;
                output[j] = p;
                previous = tangent;
            }
            return output;
        }
        Vector3 TriangleWeights(int t, Vector3 p, int guide)
        {
            var (ia, ib, ic) = Tri(t);
            Vector3 a = pts[ia * k], v0 = pts[ib * k] - a, v1 = pts[ic * k] - a, v2 = p - a;
            float d00 = Vector3.Dot(v0, v0), d01 = Vector3.Dot(v0, v1), d11 = Vector3.Dot(v1, v1);
            float denom = d00 * d11 - d01 * d01;
            if (MathF.Abs(denom) > 1e-12f)
            {
                float d20 = Vector3.Dot(v2, v0), d21 = Vector3.Dot(v2, v1);
                float v = (d11 * d20 - d01 * d21) / denom, w = (d00 * d21 - d01 * d20) / denom;
                var clamped = Vector3.Max(new Vector3(1 - v - w, v, w), Vector3.Zero);
                float sum = clamped.X + clamped.Y + clamped.Z;
                if (sum > 1e-9f) return clamped / sum;
            }
            return guide == ia ? Vector3.UnitX : guide == ib ? Vector3.UnitY : guide == ic ? Vector3.UnitZ : new Vector3(1f / 3);
        }

        uint clumpSeed = groom.ClumpSeed ^ groom.Seed;
        bool mode16 = groom.ClumpType == 1 && groom.GuideTriangles.Length == groom.Strands && groom.Corners.Length == groom.Strands * 4 && groom.Strands > 0;
        if (mode16)
        {
            uint total = 0;
            for (int t = 0; t < tris; t++) total += groom.TriCounts[4 * t + 1];
            uint n16 = (uint)MathF.Round(total * share);
            ulong sumW = 0;
            for (int g = 0; g < groom.Strands; g++) sumW += groom.Corners[4 * g];
            ulong den = sumW > 0 ? sumW : (ulong)groom.Strands;
            var counts = new uint[groom.Strands];
            var remainders = new List<(ulong Rem, uint Hash, int Guide)>();
            uint assigned = 0;
            for (int g = 0; g < groom.Strands; g++)
            {
                ulong wg = sumW > 0 ? groom.Corners[4 * g] : 1UL;
                if (wg == 0) continue;
                ulong num = wg * n16;
                uint baseCount = (uint)(num / den);
                ulong rem = num % den;
                counts[g] = baseCount;
                assigned += baseCount;
                if (rem > 0)
                {
                    uint h = clumpSeed ^ ((uint)g * 0x9e3779b9u);
                    h ^= h >> 16;
                    h *= 0x7feb352du;
                    h ^= h >> 15;
                    remainders.Add((rem, h, g));
                }
            }
            int left = (int)(n16 > assigned ? n16 - assigned : 0);
            foreach (var (_, _, g) in remainders.OrderByDescending(r => r.Rem).ThenByDescending(r => r.Hash).Take(left)) counts[g]++;
            uint m = 0;
            for (int idx = 0; idx < groom.Strands; idx++)
            {
                uint count = counts[idx];
                if (count == 0) continue;
                int t = groom.GuideTriangles[idx];
                if (t < 0 || t >= tris)
                {
                    m += count;
                    continue;
                }
                var nr = Normal(t);
                var centre = pts[(idx * k)..(idx * k + k)];
                var head = centre[Math.Min(1, k - 1)] - centre[0];
                Vector3 InPlane(Vector3 a) => a - nr * Vector3.Dot(a, nr);
                Vector3? uAxis = null;
                if (groom.RootUvs.Length == groom.Strands)
                {
                    var (ia, ib, ic) = Tri(t);
                    var e1 = pts[ib * k] - pts[ia * k];
                    var e2 = pts[ic * k] - pts[ia * k];
                    var (u0, u1, u2) = (groom.RootUvs[ia], groom.RootUvs[ib], groom.RootUvs[ic]);
                    float du1 = u1.X - u0.X, dv1 = u1.Y - u0.Y, du2 = u2.X - u0.X, dv2 = u2.Y - u0.Y;
                    float det = du1 * dv2 - du2 * dv1;
                    if (MathF.Abs(det) > 1e-12f) uAxis = InPlane((e1 * dv2 - e2 * dv1) / det);
                }
                var fa = Unit(uAxis ?? InPlane(head), Unit(InPlane(head), Vector3.UnitX));
                var fb = Unit(Vector3.Cross(fa, nr), Vector3.UnitY);
                float radius = 0.001f * groom.Corners[4 * idx + 1];
                for (uint c = 0; c < count; c++)
                {
                    uint mseed = clumpSeed ^ (m * 0x9e3779b9u + 0x7f4a7c15u);
                    m++;
                    var draws = new Draws(mseed);
                    float diskR = MathF.Sqrt(draws.Next()), diskA = draws.Next() * MathF.Tau;
                    float tx = diskR * MathF.Cos(diskA) * groom.ClumpScale.A, ty = diskR * MathF.Sin(diskA) * groom.ClumpScale.B;
                    float dLen = draws.Next(), dVar = draws.Next();
                    float len = groom.Lengths.Length == groom.Strands ? Length(groom.Lengths[idx], dLen, groom.LengthVariation) : float.MaxValue;
                    var points = WalkTransport(centre, fa, fb, radius, tx, ty, len, nr);
                    var w = TriangleWeights(t, points[0], idx);
                    ApplyCurl(points, groom.Curl, mseed, dLen, fb);
                    Shape(points, nr, dVar, [(idx, 1f)], fa);
                    output.Add(Strand(points, t, w, Variant(dVar, Steps(t, w)), idx + 1));
                }
            }
            return output;
        }

        float acc = 0;
        int clumpId = 0;
        for (int ti = 0; ti < tris; ti++)
        {
            uint members = groom.TriCounts[4 * ti + 1];
            uint clumps = groom.ClumpType == 2 ? 1u : Math.Max((uint)groom.TriCounts[4 * ti + 2], 1u);
            if (members == 0) continue;
            var nr = Normal(ti);
            var (ia, ib, _) = Tri(ti);
            for (uint ck = 0; ck < clumps; ck++)
            {
                clumpId++;
                var (cseed, hashed) = SeedBary((uint)ti, clumpSeed, (ck * 0x9e3779b9u) ^ 0x5bd1e995u);
                var b = groom.ClumpType == 2 ? new Vector3(1f / 3) : hashed;
                float radius = 0.001f * Mix(ti, b, s => groom.Corners.Length == groom.Strands * 4 ? groom.Corners[4 * s + 1] : 0f);
                var centre = new Vector3[k];
                for (int j = 0; j < k; j++) centre[j] = Blend(ti, b, j);
                var head = centre[Math.Min(1, k - 1)] - centre[0];
                var edge = Unit(pts[ib * k] - pts[ia * k], Vector3.UnitX);
                var fa = Unit(head - nr * Vector3.Dot(head, nr), edge);
                var fb = Unit(Vector3.Cross(fa, nr), Vector3.UnitY);
                uint count = members / clumps + (ck < members % clumps ? 1u : 0u);
                for (uint mi = 0; mi < count; mi++)
                {
                    acc += share;
                    if (acc < 1) continue;
                    acc -= 1;
                    uint mseed = cseed + mi * 0x2545f491u;
                    var draws = new Draws(mseed);
                    float tx = (draws.Next() * 2 - 1) * groom.ClumpScale.A, ty = (draws.Next() * 2 - 1) * groom.ClumpScale.B;
                    float dLen = draws.Next(), dVar = draws.Next();
                    var points = Walk(centre, fa, fb, radius, tx, ty, LengthAt(ti, b, dLen), nr);
                    ApplyCurl(points, groom.Curl, mseed, dLen, fb);
                    Shape(points, nr, dVar, Guides(ti, b), null);
                    output.Add(Strand(points, ti, b, Variant(dVar, Steps(ti, b)), clumpId));
                }
            }
        }
        return output;
    }
}
