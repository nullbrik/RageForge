/* RAGEFORGE - Hair Growth */

using System.Numerics;

namespace RageForge.Gta6.Peds;

public readonly record struct GrownStrand(Vector3[] Points, int A, int B, int C, Vector3 Weights, byte Variant);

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

    public static int FullCount(Groom groom)
    {
        int total = 0;
        for (int t = 0; t + 3 < groom.TriCounts.Length; t += 4) total += groom.TriCounts[t] + groom.TriCounts[t + 1];
        return total;
    }

    public static List<GrownStrand>? Coat(Groom groom, float share)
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
            float Step(int q) => Mix(t, w, s => groom.PickSteps.Length == groom.Strands * 4 ? groom.PickSteps[s * 4 + q] : DefaultSteps[q]) / 255f;
            return new Vector3(Step(0), Step(1), Step(2));
        }
        GrownStrand Strand(Vector3[] points, int t, Vector3 w, byte variant)
        {
            var (a, b, c) = Tri(t);
            return new GrownStrand(points, a, b, c, w, variant);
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
                    output.Add(Strand(points, t, w, Variant(dVar, Steps(t, w))));
                }
            }
            return output;
        }

        float acc = 0;
        for (int ti = 0; ti < tris; ti++)
        {
            uint members = groom.TriCounts[4 * ti + 1];
            uint clumps = groom.ClumpType == 2 ? 1u : Math.Max((uint)groom.TriCounts[4 * ti + 2], 1u);
            if (members == 0) continue;
            var nr = Normal(ti);
            var (ia, ib, _) = Tri(ti);
            for (uint ck = 0; ck < clumps; ck++)
            {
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
                    output.Add(Strand(points, ti, b, Variant(dVar, Steps(ti, b))));
                }
            }
        }
        return output;
    }
}
