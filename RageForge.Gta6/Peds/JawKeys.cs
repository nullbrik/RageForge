/* RAGEFORGE - Jaw Keys */

using System.Numerics;

namespace RageForge.Gta6.Peds;

public readonly record struct JawMotion(bool Turn, Vector3 Value)
{
    public Vector3 Apply(Vector3 pivot, Vector3 p)
    {
        if (!Turn) return p + Value;
        float angle = Value.Length();
        if (angle < 1e-9f) return p;
        var q = Quaternion.CreateFromAxisAngle(Value / angle, angle);
        return pivot + Vector3.Transform(p - pivot, q);
    }
}

public sealed record JawKey(string Name, JawMotion Motion, float TurnResidual, float ShiftResidual);

public static class JawKeys
{
    public const float MinMotion = 0.001f;
    public const float MaxResidual = 0.3f;
    public const float ChinDepth = 0.06f;
    public const int MinChinVertices = 50;

    private static double Det(double[,] m) =>
        m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

    private static double[]? Solve(double[,] m, double[] b)
    {
        double d = Det(m);
        if (Math.Abs(d) < 1e-18) return null;
        var x = new double[3];
        for (int k = 0; k < 3; k++)
        {
            var mk = (double[,])m.Clone();
            for (int r = 0; r < 3; r++) mk[r, k] = b[r];
            x[k] = Det(mk) / d;
        }
        return x;
    }

    public static ((JawMotion Motion, float Residual) Turn, (JawMotion Motion, float Residual) Shift)? FitBoth(Vector3 pivot, IReadOnlyList<Vector3> p, IReadOnlyList<Vector3> d)
    {
        int n = Math.Min(p.Count, d.Count);
        if (n == 0) return null;
        float mean = 0;
        for (int i = 0; i < n; i++) mean += d[i].Length();
        mean /= n;
        if (mean < MinMotion) return null;
        var ata = new double[3, 3];
        var atb = new double[3];
        Span<double> a = stackalloc double[9];
        for (int i = 0; i < n; i++)
        {
            var r = p[i] - pivot;
            a[0] = 0; a[1] = r.Z; a[2] = -r.Y;
            a[3] = -r.Z; a[4] = 0; a[5] = r.X;
            a[6] = r.Y; a[7] = -r.X; a[8] = 0;
            Span<double> di = [d[i].X, d[i].Y, d[i].Z];
            for (int row = 0; row < 3; row++)
                for (int c = 0; c < 3; c++)
                {
                    for (int k = 0; k < 3; k++) ata[c, k] += a[3 * row + c] * a[3 * row + k];
                    atb[c] += a[3 * row + c] * di[row];
                }
        }
        var shift = Vector3.Zero;
        for (int i = 0; i < n; i++) shift += d[i] / n;
        float Residual(JawMotion m)
        {
            float s = 0;
            for (int i = 0; i < n; i++) s += (m.Apply(pivot, p[i]) - p[i] - d[i]).Length();
            return s / n / mean;
        }
        var shiftMotion = new JawMotion(false, shift);
        var turn = Solve(ata, atb) is { } w ? new JawMotion(true, new Vector3((float)w[0], (float)w[1], (float)w[2])) : (JawMotion?)null;
        return (turn is { } t ? (t, Residual(t)) : (new JawMotion(true, Vector3.Zero), float.PositiveInfinity), (shiftMotion, Residual(shiftMotion)));
    }

    public static (JawMotion Motion, float Residual)? Fit(Vector3 pivot, IReadOnlyList<Vector3> p, IReadOnlyList<Vector3> d)
    {
        if (FitBoth(pivot, p, d) is not { } both) return null;
        if (both.Turn.Residual < MaxResidual) return both.Turn;
        if (both.Shift.Residual < MaxResidual) return both.Shift;
        return null;
    }

    public static List<int> Chin(IReadOnlyList<Vector3> head, IReadOnlyList<float> headJaw, Vector3 lo, Vector3 hi)
    {
        float half = MathF.Max(MathF.Abs(lo.X), MathF.Abs(hi.X));
        float midY = (lo.Y + hi.Y) / 2;
        var chin = new List<int>();
        for (int i = 0; i < head.Count; i++)
        {
            var v = head[i];
            if (v.Z < lo.Z && v.Z > lo.Z - ChinDepth && MathF.Abs(v.X) < half && v.Y < midY && (i >= headJaw.Count || headJaw[i] < 0.01f)) chin.Add(i);
        }
        return chin;
    }

    public static List<JawKey> FitKeys(Vector3 pivot, IReadOnlyList<Vector3> head, IReadOnlyList<float> headJaw, IEnumerable<ShapeKey> keys, Vector3 lo, Vector3 hi)
    {
        var chin = Chin(head, headJaw, lo, hi);
        if (chin.Count < MinChinVertices) return [];
        var rest = chin.Select(i => head[i]).ToArray();
        var result = new List<JawKey>();
        foreach (var k in keys)
        {
            if (k.Offsets.Length != head.Count) continue;
            var d = chin.Select(i => k.Offsets[i]).ToArray();
            if (FitBoth(pivot, rest, d) is not { } both) continue;
            var pick = both.Turn.Residual < MaxResidual ? both.Turn.Motion : both.Shift.Residual < MaxResidual ? both.Shift.Motion : (JawMotion?)null;
            if (pick is { } m) result.Add(new JawKey(k.Name, m, both.Turn.Residual, both.Shift.Residual));
        }
        return result;
    }

    public static Vector3[] Offsets(JawKey key, Vector3 pivot, IReadOnlyList<Vector3> positions, IReadOnlyList<float> jaw)
    {
        var d = new Vector3[positions.Count];
        for (int v = 0; v < d.Length; v++)
            if (jaw[v] > 0) d[v] = (key.Motion.Apply(pivot, positions[v]) - positions[v]) * jaw[v];
        return d;
    }
}
