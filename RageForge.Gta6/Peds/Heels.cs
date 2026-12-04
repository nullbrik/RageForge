/* RAGEFORGE - Heels */

using System.Numerics;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Peds;

public sealed record HeelFit(float Foot, float Toes, int Score, IReadOnlyDictionary<DecodedMesh, Vec3[]> Positions);

public static class Heels
{
    public const float Cell = 0.01f;
    public const float Column = 0.005f;
    public const float SoleGap = 0.008f;
    private static readonly string[] HeelTokens = ["sh", "mh", "hh"];

    public static bool IsHeeled(string shoe) => shoe.Split('_').Any(t => HeelTokens.Contains(t, StringComparer.OrdinalIgnoreCase));

    private static (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell), (int)MathF.Floor(p.Z / Cell));

    private static (int, int) Col(Vector3 p) => ((int)MathF.Floor(p.X / Column), (int)MathF.Floor(p.Y / Column));

    private static Vector3 P(Vec3 v) => new(v.X, v.Y, v.Z);

    private static Matrix4x4 About(Vector3 c, float degrees) =>
        Matrix4x4.CreateTranslation(-c) * Matrix4x4.CreateRotationX(degrees * MathF.PI / 180) * Matrix4x4.CreateTranslation(c);

    private sealed record Side(Vector3 Ankle, Vector3 Toe, byte[] Kind);

    private static Side? Classify(Skeleton rig, string s)
    {
        int Find(string n)
        {
            for (int i = 0; i < rig.Bones.Count; i++)
                if (rig.Bones[i].Name.Equals(n, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
        int foot = Find($"SKEL_{s}_Foot"), toe = Find($"SKEL_{s}_Toe0"), bmToe = Find($"BM_{s}_Toe");
        if (foot < 0 || toe < 0) return null;
        bool Under(int i, int root)
        {
            for (int guard = 0; guard < 64 && i >= 0; guard++)
            {
                if (i == root) return true;
                int p = rig.Bones[i].Parent;
                if (p == i) return false;
                i = p;
            }
            return false;
        }
        var kind = new byte[rig.Bones.Count];
        for (int i = 0; i < kind.Length; i++)
            kind[i] = Under(i, toe) || bmToe >= 0 && Under(i, bmToe) ? (byte)2 : Under(i, foot) ? (byte)1 : (byte)0;
        return new Side(rig.Bones[foot].Bind.Translation, rig.Bones[toe].Bind.Translation, kind);
    }

    private sealed record Bound(DecodedMesh Mesh, Vector3[] Rest, int[] Joints, float[] Weights);

    private static Vector3? Moved(Bound b, int v, byte[] kind, Matrix4x4 foot, Matrix4x4 toes)
    {
        var p0 = b.Rest[v];
        var p = Vector3.Zero;
        float on = 0;
        for (int k = 0; k < 4; k++)
        {
            float w = b.Weights[4 * v + k];
            if (w == 0) continue;
            int j = b.Joints[4 * v + k];
            byte c = j < kind.Length ? kind[j] : (byte)0;
            p += w * (c switch { 1 => Vector3.Transform(p0, foot), 2 => Vector3.Transform(p0, toes), _ => p0 });
            if (c != 0) on += w;
        }
        return on > 0 ? p : null;
    }

    public static HeelFit? Fit(IReadOnlyList<DecodedMesh> skin, IReadOnlyList<DecodedMesh> shoes, IReadOnlyList<DecodedMesh> others, Skeleton rig)
    {
        var sides = new[] { Classify(rig, "L"), Classify(rig, "R") };
        if (sides.Any(s => s is null)) return null;
        var grid = new HashSet<(int, int, int)>();
        var cols = new Dictionary<(int, int), List<float>>();
        float floor = float.MaxValue;
        foreach (var m in shoes)
            for (int t = 0; t + 2 < m.Indices.Count; t += 3)
            {
                var a = P(m.Positions[(int)m.Indices[t]]);
                var b = P(m.Positions[(int)m.Indices[t + 1]]);
                var c = P(m.Positions[(int)m.Indices[t + 2]]);
                float longest = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(a, c), Vector3.Distance(b, c)));
                int n = Math.Clamp((int)MathF.Ceiling(longest / Column), 1, 40);
                for (int i = 0; i <= n; i++)
                    for (int j = 0; j <= n - i; j++)
                    {
                        var p = a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n);
                        grid.Add(Key(p));
                        floor = MathF.Min(floor, p.Z);
                        if (!cols.TryGetValue(Col(p), out var list)) cols[Col(p)] = list = [];
                        list.Add(p.Z);
                    }
            }
        if (grid.Count == 0) return null;
        var sole = new Dictionary<(int, int), float>();
        foreach (var (k, zs) in cols)
        {
            zs.Sort();
            float top = zs[0];
            for (int i = 1; i < zs.Count && zs[i] - top <= SoleGap; i++) top = zs[i];
            sole[k] = top;
        }
        Bound? Bind(DecodedMesh m) => Poser.Skin(m, rig) is { } s ? new Bound(m, [.. m.Positions.Select(P)], [.. s.Joints.Select(j => (int)j)], s.Weights) : null;
        var skinBound = skin.Select(Bind).OfType<Bound>().ToList();
        if (skinBound.Count == 0) return null;
        (Matrix4x4 Foot, Matrix4x4 Toes) Mats(Side s, float deg, float toes)
        {
            var r1 = About(s.Ankle, deg);
            return (r1, r1 * About(Vector3.Transform(s.Toe, r1), -toes));
        }
        (float Deg, float Toes, int Score) best = (0, 0, int.MinValue);
        for (int step = 0; step <= 25; step++)
        {
            float deg = step * 2;
            for (int ts = 0; ts <= (int)(deg / 4) + 3; ts++)
            {
                float toes = ts * 4;
                int score = 0;
                foreach (var side in sides)
                {
                    var (foot, toe) = Mats(side!, deg, toes);
                    foreach (var b in skinBound)
                        for (int v = 0; v < b.Rest.Length; v++)
                        {
                            if (Moved(b, v, side!.Kind, foot, toe) is not { } p) continue;
                            if (p.Z < floor - 0.002f) { score -= 3; continue; }
                            if (sole.TryGetValue(Col(p), out float top))
                            {
                                if (p.Z < top - 0.003f) { score -= 3; continue; }
                                if (p.Z < top + SoleGap) { score += 2; continue; }
                            }
                            var (kx, ky, kz) = Key(p);
                            bool near = false;
                            for (int x = -1; x <= 1 && !near; x++)
                                for (int y = -1; y <= 1 && !near; y++)
                                    for (int z = -1; z <= 1 && !near; z++)
                                        near = grid.Contains((kx + x, ky + y, kz + z));
                            if (near) score++;
                        }
                }
                if (score > best.Score) best = (deg, toes, score);
            }
        }
        if (best.Deg < 4) return null;
        var result = new Dictionary<DecodedMesh, Vec3[]>(ReferenceEqualityComparer.Instance);
        foreach (var m in skin.Concat(others))
        {
            if (shoes.Contains(m) || Bind(m) is not { } b) continue;
            var pos = b.Rest.Select(p => new Vec3(p.X, p.Y, p.Z)).ToArray();
            bool any = false;
            foreach (var side in sides)
            {
                var (foot, toe) = Mats(side!, best.Deg, best.Toes);
                for (int v = 0; v < pos.Length; v++)
                    if (Moved(b, v, side!.Kind, foot, toe) is { } p)
                    {
                        pos[v] = new Vec3(p.X, p.Y, p.Z);
                        any = true;
                    }
            }
            if (any) result[m] = pos;
        }
        return new HeelFit(best.Deg, best.Toes, best.Score, result);
    }
}
