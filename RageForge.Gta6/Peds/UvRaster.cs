/* RAGEFORGE - UV Raster */

using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Peds;

public sealed class UvRaster
{
    private const float Edge = -0.02f;

    public required int Width { get; init; }
    public required int Height { get; init; }
    public required float[] U { get; init; }
    public required float[] V { get; init; }
    public required bool[] Set { get; init; }

    public static UvRaster? Build(int w, int h, IEnumerable<(IReadOnlyList<Vec2> Base, IReadOnlyList<Vec2> Target, IReadOnlyList<uint> Indices)> meshes,
        Func<Vec2, Vec2, Vec2, bool>? keep = null, int dilate = 4)
    {
        if (w <= 0 || h <= 0) return null;
        var u = new float[w * h];
        var v = new float[w * h];
        var set = new bool[w * h];
        var inside = new bool[w * h];
        var covered = new bool[w * h];
        bool any = false;
        foreach (var (uv0, target, indices) in meshes)
        {
            if (uv0.Count != target.Count) continue;
            for (int t = 0; t + 2 < indices.Count; t += 3)
            {
                int i0 = (int)indices[t], i1 = (int)indices[t + 1], i2 = (int)indices[t + 2];
                if (i0 >= uv0.Count || i1 >= uv0.Count || i2 >= uv0.Count) continue;
                if (keep is not null && !keep(target[i0], target[i1], target[i2])) continue;
                float ax = uv0[i0].U * w, ay = uv0[i0].V * h, bx = uv0[i1].U * w, by = uv0[i1].V * h, cx = uv0[i2].U * w, cy = uv0[i2].V * h;
                float area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
                if (MathF.Abs(area) < 1e-6f) continue;
                int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx))));
                int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy)))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy))));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        float w0 = ((cx - bx) * (py - by) - (cy - by) * (px - bx)) / area;
                        float w1 = ((ax - cx) * (py - cy) - (ay - cy) * (px - cx)) / area;
                        float w2 = ((bx - ax) * (py - ay) - (by - ay) * (px - ax)) / area;
                        if (w0 < Edge || w1 < Edge || w2 < Edge) continue;
                        int o = y * w + x;
                        covered[o] = true;
                        bool interior = w0 >= 0 && w1 >= 0 && w2 >= 0;
                        if (set[o] && (inside[o] || !interior)) continue;
                        u[o] = w0 * target[i0].U + w1 * target[i1].U + w2 * target[i2].U;
                        v[o] = w0 * target[i0].V + w1 * target[i1].V + w2 * target[i2].V;
                        set[o] = true;
                        inside[o] = interior;
                        any = true;
                    }
            }
        }
        if (!any) return null;
        var frontier = new List<int>();
        for (int o = 0; o < set.Length; o++)
            if (set[o]) frontier.Add(o);
        for (int step = 0; step < dilate && frontier.Count > 0; step++)
        {
            var next = new List<int>();
            foreach (int o in frontier)
            {
                int x = o % w, y = o / w;
                foreach (var (nx, ny) in new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) })
                {
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int j = ny * w + nx;
                    if (covered[j] || set[j]) continue;
                    covered[j] = true;
                    set[j] = true;
                    u[j] = u[o];
                    v[j] = v[o];
                    next.Add(j);
                }
            }
            frontier = next;
        }
        return new UvRaster { Width = w, Height = h, U = u, V = v, Set = set };
    }

    public static void Sample(DecodedTexture t, float u, float v, bool wrap, Span<float> rgba)
    {
        int w = (int)t.Width, h = (int)t.Height;
        if (w == 0 || h == 0 || t.Rgba.Length < 4 * w * h)
        {
            rgba.Clear();
            return;
        }
        float x = (wrap ? u - MathF.Floor(u) : Math.Clamp(u, 0f, 1f)) * w - 0.5f;
        float y = (wrap ? v - MathF.Floor(v) : Math.Clamp(v, 0f, 1f)) * h - 0.5f;
        float fx0 = MathF.Floor(x), fy0 = MathF.Floor(y);
        float fx = x - fx0, fy = y - fy0;
        int Ix(int i, int n) => wrap ? ((i % n) + n) % n : Math.Clamp(i, 0, n - 1);
        int xa = Ix((int)fx0, w), xb = Ix((int)fx0 + 1, w), ya = Ix((int)fy0, h), yb = Ix((int)fy0 + 1, h);
        var p = t.Rgba;
        for (int c = 0; c < 4; c++)
        {
            float a = p[4 * (ya * w + xa) + c], b = p[4 * (ya * w + xb) + c], d = p[4 * (yb * w + xa) + c], e = p[4 * (yb * w + xb) + c];
            rgba[c] = ((a * (1 - fx) + b * fx) * (1 - fy) + (d * (1 - fx) + e * fx) * fy) / 255f;
        }
    }

    public static float ToLinear(float x) => x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f);

    public static float ToSrgb(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x <= 0.0031308f ? x * 12.92f : 1.055f * MathF.Pow(x, 1f / 2.4f) - 0.055f;
    }
}
