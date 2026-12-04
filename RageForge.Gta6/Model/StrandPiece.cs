/* RAGEFORGE - Strand Piece */

namespace RageForge.Gta6.Model;

public sealed record StrandLodRule(int Version, float MeanWidth, float TargetThickness, float DistanceScale, float MinDistance, float UseCurve, float Cutoff, float Radius, float ShadowScale)
{
    public const float ReferenceLines = 1440f;

    public float Share(float distance, float lines, float tanHalfFov)
    {
        float d = MathF.Max(distance, 1e-3f);
        float byDistance = MathF.Min(1f / (2f * d * MathF.Max(DistanceScale, 1e-6f)), 1f);
        if (Version == 1)
        {
            float q = MeanWidth / MathF.Max((d - Radius) * tanHalfFov, 0.1f);
            float low = MathF.Min(lines * 2f / 3f * q, 1f), high = MathF.Min(2f * lines * q, 1f);
            float f = MathF.Min(byDistance, low);
            return f + (high - f) * MathF.Max(UseCurve, 0.1f);
        }
        if (2f * d * tanHalfFov > Cutoff) return 0f;
        float p = MathF.Min(MeanWidth * lines / (MathF.Max(MathF.Max(d * tanHalfFov, MinDistance), 1e-6f) * MathF.Max(TargetThickness, 1e-6f)), 1f);
        float m = MathF.Min(byDistance, p);
        return m + (p - m) * UseCurve;
    }

    public float ShadowShare(float distance, float lines, float tanHalfFov)
    {
        float s = Share(distance, lines, tanHalfFov) * ShadowScale;
        if (Version != 1) return s;
        float q = MeanWidth / MathF.Max((MathF.Max(distance, 1e-3f) - Radius) * tanHalfFov, 0.1f);
        float low = MathF.Min(lines * 2f / 3f * q, 1f), high = MathF.Min(2f * lines * q, 1f);
        s = MathF.Min(s, low);
        return s + (high - s) * MathF.Max(UseCurve, 0.1f);
    }
}

public sealed record StrandPiece(int Strands, int Stored, bool Ramped, bool StandardBsdf, float FresnelScale, StrandLodRule? Lod)
{
    public int PointsPerStrand { get; init; }
    public int VerticesPerPoint { get; init; } = 2;

    public int IndicesPerStrand(int count) => Strands > 0 ? count / Strands : 0;

    public int Drawn(float share) => Strands <= 0 ? 0 : Math.Min((int)MathF.Round(Stored * share), Strands);

    public int ShadowIndices(int count, float distance, float lines, float tanHalfFov) =>
        Lod is { } lod && Strands > 0 && count % Strands == 0 ? Indices(count, lod.ShadowShare(distance, lines, tanHalfFov)) : count;

    public int DepthIndices(int count, float distance, float lines, float tanHalfFov) =>
        Lod is { } lod && Strands > 0 && count % Strands == 0 ? Indices(count, lod.Share(distance, lines, tanHalfFov)) : count;

    public int Indices(int count, float share)
    {
        if (Strands <= 0) return count;
        int want = (int)MathF.Round(Stored * share);
        return count / Strands * Math.Min(want, Strands);
    }
}
