/* RAGEFORGE - Hair Under Paint */

using System.Numerics;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Peds;

public sealed record HairUnderLayer(int Slot, byte Zone, ulong Mask, ulong Direction, ulong Detail, float Low, float High, float Strength, float Tile, float DetailScale, float Opacity, bool Scalp, bool MirrorU, bool MirrorV);

public readonly record struct HairPaint(HairUnderLayer Layer, Vector3 First, Vector3 Second);

public static class HairUnderPaint
{
    private const int FaceSet = 2;
    private const int ScalpSet = 3;
    private static readonly float Root3 = MathF.Sqrt(3f);

    public static DecodedTexture? Bake(DecodedTexture albedo, IReadOnlyList<DecodedMesh> meshes, IReadOnlyList<HairPaint> paints, Func<ulong, DecodedTexture?> load)
    {
        int w = (int)albedo.Width, h = (int)albedo.Height;
        if (paints.Count == 0 || w == 0 || h == 0 || albedo.Rgba.Length < 4 * w * h) return null;
        UvRaster? Raster(int set, bool scalp) => UvRaster.Build(w, h, meshes
            .Where(m => m.Uvs.Count > set && m.Uvs[0].Uv.Count == m.Positions.Count && m.Uvs[set].Uv.Count == m.Positions.Count)
            .Select(m => ((IReadOnlyList<Vec2>)m.Uvs[0].Uv, (IReadOnlyList<Vec2>)m.Uvs[set].Uv, (IReadOnlyList<uint>)m.Indices)),
            scalp ? (a, b, c) => Inside(a) && Inside(b) && Inside(c) : null);
        var face = new Lazy<UvRaster?>(() => Raster(FaceSet, false));
        var scalpMap = new Lazy<UvRaster?>(() => Raster(ScalpSet, true));
        var linear = new float[3 * w * h];
        for (int o = 0; o < w * h; o++)
            for (int c = 0; c < 3; c++)
                linear[3 * o + c] = UvRaster.ToLinear(albedo.Rgba[4 * o + c] / 255f);
        bool painted = false;
        foreach (var paint in paints)
        {
            var layer = paint.Layer;
            if ((layer.Scalp ? scalpMap.Value : face.Value) is not { } map) continue;
            if (load(layer.Mask) is not { } mask || load(layer.Direction) is not { } direction || load(layer.Detail) is not { } detail) continue;
            int hit = 0;
            Parallel.For(0, h, y =>
            {
                Span<float> s = stackalloc float[4];
                for (int x = 0; x < w; x++)
                {
                    int o = y * w + x;
                    if (!map.Set[o]) continue;
                    var (weight, colour) = Weigh(paint, mask, direction, detail, map.U[o], map.V[o], s);
                    if (weight <= 0) continue;
                    weight = Math.Clamp(weight, 0f, 1f);
                    linear[3 * o] = linear[3 * o] * (1 - weight) + colour.X * weight;
                    linear[3 * o + 1] = linear[3 * o + 1] * (1 - weight) + colour.Y * weight;
                    linear[3 * o + 2] = linear[3 * o + 2] * (1 - weight) + colour.Z * weight;
                    Interlocked.Exchange(ref hit, 1);
                }
            });
            painted |= hit != 0;
        }
        if (!painted) return null;
        var rgba = (byte[])albedo.Rgba.Clone();
        for (int o = 0; o < w * h; o++)
            for (int c = 0; c < 3; c++)
                rgba[4 * o + c] = (byte)(UvRaster.ToSrgb(linear[3 * o + c]) * 255f + 0.5f);
        ulong key = albedo.Key ^ 0x4855_5044_0000_0000UL ^ Fingerprint(paints);
        return new DecodedTexture { Rgba = rgba, Width = albedo.Width, Height = albedo.Height, Mip = albedo.Mip, Key = key };
    }

    private static bool Inside(Vec2 p) => p.U is >= 0 and <= 1 && p.V is >= 0 and <= 1;

    private static (float Weight, Vector3 Colour) Weigh(HairPaint paint, DecodedTexture mask, DecodedTexture direction, DecodedTexture detail, float u, float v, Span<float> s)
    {
        var y = paint.Layer;
        UvRaster.Sample(mask, u, v, false, s);
        float mg = s[1];
        float scale = 2f * Root3 * y.Tile;
        float sx = u * scale - v * scale / Root3, sy = 2f * v * scale / Root3;
        float bx = MathF.Floor(sx), by = MathF.Floor(sy);
        float fx = sx - bx, fy = sy - by;
        float tz = 1f - fx - fy;
        float st = tz < 0 ? 1f : 0f;
        float s2 = 2f * st - 1f;
        Span<float> weights = [Sq(-tz * s2), Sq(st - fy * s2), Sq(st - fx * s2)];
        Span<float> vx = [bx + st, bx + st, bx + 1 - st];
        Span<float> vy = [by + st, by + 1 - st, by + st];
        float d = 0, k = 0;
        for (int i = 0; i < 3; i++)
        {
            float cy = vy[i] * Root3 / (2f * scale);
            float cx = vx[i] / scale + cy / Root3;
            float r = Fract(MathF.Sin(12.9898f * vx[i] + 78.233f * vy[i]) * 43758.5f);
            UvRaster.Sample(direction, cx, cy, false, s);
            float dx = s[0] * 2 - 1, dy = s[1] * 2 - 1;
            float dl = MathF.Sqrt(dx * dx + dy * dy);
            if (dl > 1e-6f)
            {
                dx /= dl;
                dy /= dl;
            }
            else
            {
                dx = 1;
                dy = 0;
            }
            float ox = u - cx, oy = v - cy;
            float tu = (ox * dy + oy * dx) * y.DetailScale + cx + r, tv = (oy * dy - ox * dx) * y.DetailScale + cy + r;
            if (dx > 0 && y.MirrorU) tu = 1 - tu;
            if (dx > 0 && y.MirrorV) tv = 1 - tv;
            UvRaster.Sample(detail, tu, tv, true, s);
            d += weights[i] * s[0];
            k += weights[i] * s[2];
        }
        float sum = MathF.Max(weights[0] + weights[1] + weights[2], 1e-6f);
        d = MathF.Pow(d / sum, 2.2f);
        k = MathF.Pow(k / sum, 2.2f);
        float tri = y.High > 0 && mg / y.High <= 1 ? mg / y.High : y.High < 1 ? (1 - mg) / (1 - y.High) : 0;
        tri = MathF.Max(tri, 0);
        float density = Math.Clamp((mg - y.Low) / MathF.Max(y.High - y.Low, 1e-6f) + y.Strength * (2 * d - 1) * tri, 0f, 1f);
        return (density * k * y.Opacity, Vector3.Lerp(paint.First, paint.Second, d));
    }

    private static float Sq(float x) => x * x;

    private static float Fract(float x) => x - MathF.Floor(x);

    private static ulong Fingerprint(IReadOnlyList<HairPaint> paints)
    {
        ulong hash = 0xcbf2_9ce4_8422_2325UL;
        foreach (var p in paints)
            foreach (ulong part in new[] { p.Layer.Mask, p.Layer.Direction, p.Layer.Detail, (ulong)BitConverter.SingleToUInt32Bits(p.First.X + 2 * p.First.Y + 4 * p.First.Z), (ulong)BitConverter.SingleToUInt32Bits(p.Second.X + 2 * p.Second.Y + 4 * p.Second.Z) })
                hash = (hash ^ part) * 0x0100_0000_01b3UL;
        return hash & 0x0000_ffff_ffff_ffffUL;
    }
}
