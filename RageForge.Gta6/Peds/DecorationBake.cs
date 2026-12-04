/* RAGEFORGE - Decoration Bake */

using System.Collections.Concurrent;
using System.Numerics;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Peds;

public sealed class DecorationReport
{
    private int _layers, _painted, _missing, _makeup, _uncoloured, _textures;

    public int Layers => _layers;
    public int Painted => _painted;
    public int Missing => _missing;
    public int Makeup => _makeup;
    public int Uncoloured => _uncoloured;
    public int Textures => _textures;
    public List<(string Piece, uint Record)> Records { get; } = [];

    internal void Layer() => Interlocked.Increment(ref _layers);
    internal void Paint() => Interlocked.Increment(ref _painted);
    internal void MissingDecal() => Interlocked.Increment(ref _missing);
    internal void MakeupWithoutTone() => Interlocked.Increment(ref _makeup);
    internal void UncolouredMask() => Interlocked.Increment(ref _uncoloured);
    internal void Texture() => Interlocked.Increment(ref _textures);
}

public static class DecorationBake
{
    public const uint RegionMask = 0x2;
    public const uint Mask = 0x4;
    public const uint WrapU = 0x8;
    public const uint WrapV = 0x10;
    public const uint SeamWrap = 0x20;
    public const uint RegionVertex = 0x40;
    public const uint FoldU = 0x400;
    public const uint FoldV = 0x800;
    public const uint NormalLerp = 0x200;
    public const uint SkipAlbedo = 0x1000;
    public const uint NormalReplace = 0x8000;
    public const uint ConstDiffuse = 0x0010_0000;
    public const uint ConstNormal = 0x0020_0000;
    public const uint ConstSpec = 0x0040_0000;
    public const uint ConstSpec2 = 0x0100_0000;
    public const uint Multiply = 0x0400_0000;
    public const uint Screen = 0x0800_0000;
    public const uint Overlay = 0x1000_0000;
    public const uint StochasticDither = 0x2000_0000;
    public const uint SkipUvTransform = 0x4000_0000;
    public const uint MaskInverted = 0x8000_0000;

    private static readonly int[] Dx = [-1, 1, 0, 0];
    private static readonly int[] Dy = [0, 0, -1, 1];

    private enum Space { Part, BodyUpper, SecondSet }

    private enum Region { Mask, Vertex }

    private enum Source { Space, Own, Map, MappedRecord }

    public sealed class Decals(TextureCatalog catalog)
    {
        private readonly ConcurrentDictionary<ulong, Image?> _images = new();

        internal Image? Get(ulong hash) => hash == 0 ? null : _images.GetOrAdd(hash, h =>
            catalog.Decode(h) is { } t && t.Width > 0 && t.Height > 0 && t.Rgba.Length >= 4 * t.Width * t.Height
                ? new Image((int)t.Width, (int)t.Height, t.Rgba, catalog.Find(h)?.DxgiFormat is 29 or 72 or 75 or 78 or 91 or 93 or 99)
                : null);
    }

    internal sealed class Image(int width, int height, byte[] rgba, bool srgb)
    {
        private bool? _mask;
        public int W { get; } = width;
        public int H { get; } = height;
        public byte[] Rgba { get; } = rgba;
        public bool Srgb { get; } = srgb;

        public bool IsMask
        {
            get
            {
                if (_mask is { } known) return known;
                long n = 0, flat = 0;
                for (int o = 0; o + 3 < 4 * W * H; o += 4)
                {
                    if (Rgba[o + 3] <= 127) continue;
                    n++;
                    if (Rgba[o] < 13 && Rgba[o + 2] < 13 && Rgba[o + 1] is >= 100 and <= 156) flat++;
                }
                _mask = n > 0 && flat * 2 > n;
                return _mask.Value;
            }
        }

        private Vector4 Texel(int x, int y)
        {
            int o = 4 * (y * W + x);
            return new Vector4(Rgba[o], Rgba[o + 1], Rgba[o + 2], Rgba[o + 3]) / 255f;
        }

        private static (int X0, int X1, float F) Coord(float t, int n, bool wrap)
        {
            float nf = n;
            if (wrap)
            {
                float x = Euclid(Euclid(t, 1f) * nf - 0.5f, nf);
                int x0 = (int)MathF.Floor(x) % n;
                return (x0, (x0 + 1) % n, x - MathF.Floor(x));
            }
            float c = Math.Clamp(t * nf - 0.5f, 0f, nf - 1f);
            int c0 = (int)MathF.Floor(c);
            return (c0, Math.Min(c0 + 1, n - 1), c - c0);
        }

        public Vector4 SampleWrapped(float u, float v, bool wrapU, bool wrapV)
        {
            if (!wrapU && u is < 0f or > 1f || !wrapV && v is < 0f or > 1f) return Vector4.Zero;
            var (x0, x1, fx) = Coord(u, W, wrapU);
            var (y0, y1, fy) = Coord(v, H, wrapV);
            return (Texel(x0, y0) * (1 - fx) + Texel(x1, y0) * fx) * (1 - fy) + (Texel(x0, y1) * (1 - fx) + Texel(x1, y1) * fx) * fy;
        }

        public Vector4 ShaderSampleWrapped(float u, float v, bool wrapU, bool wrapV)
        {
            var t = SampleWrapped(u, v, wrapU, wrapV);
            return Srgb ? new Vector4(SrgbToLinear(t.X), SrgbToLinear(t.Y), SrgbToLinear(t.Z), t.W) : t;
        }
    }

    private sealed class UvGrid(int w, int h)
    {
        public int W { get; } = w;
        public int H { get; } = h;
        public Vector2[] Uv { get; } = new Vector2[w * h];
        public bool[] Has { get; } = new bool[w * h];

        public static UvGrid Raster(int w, int h, IEnumerable<(Vec2 At, Vec2 Carry)[]> tris)
        {
            var grid = new UvGrid(w, h);
            foreach (var t in tris)
                DecorationBake.Raster(w, h, t[0].At, t[1].At, t[2].At, (i, b) =>
                {
                    grid.Uv[i] = new Vector2(b.X * t[0].Carry.U + b.Y * t[1].Carry.U + b.Z * t[2].Carry.U, b.X * t[0].Carry.V + b.Y * t[1].Carry.V + b.Z * t[2].Carry.V);
                    grid.Has[i] = true;
                });
            return grid;
        }

        public void Dilate(IEnumerable<Vec2[]> occupiedTris, int radius)
        {
            var occupied = (bool[])Has.Clone();
            foreach (var t in occupiedTris)
                DecorationBake.Raster(W, H, t[0], t[1], t[2], (i, _) => occupied[i] = true);
            var frontier = Enumerable.Range(0, W * H).Where(i => Has[i]).ToList();
            for (int step = 0; step < radius && frontier.Count > 0; step++)
            {
                var next = new List<int>();
                foreach (int i in frontier)
                {
                    int x = i % W, y = i / W;
                    for (int n = 0; n < 4; n++)
                    {
                        int nx = x + Dx[n], ny = y + Dy[n];
                        if (nx < 0 || ny < 0 || nx >= W || ny >= H) continue;
                        int j = ny * W + nx;
                        if (occupied[j]) continue;
                        occupied[j] = true;
                        Uv[j] = Uv[i];
                        Has[j] = true;
                        next.Add(j);
                    }
                }
                frontier = next;
            }
        }

        public void Fill()
        {
            var queue = new Queue<int>(Enumerable.Range(0, W * H).Where(i => Has[i]));
            while (queue.TryDequeue(out int i))
            {
                int x = i % W, y = i / W;
                for (int n = 0; n < 4; n++)
                {
                    int nx = x + Dx[n], ny = y + Dy[n];
                    if (nx < 0 || ny < 0 || nx >= W || ny >= H) continue;
                    int j = ny * W + nx;
                    if (Has[j]) continue;
                    Has[j] = true;
                    Uv[j] = Uv[i];
                    queue.Enqueue(j);
                }
            }
        }
    }

    private sealed record Drawn(DecorationLayer Layer, DecorationLayer? MaskLayer, Decoration Record, (Region Kind, uint Mode)? Region, (ulong Id, int At, int Carry)? Projected, int? GarmentSet);

    private sealed record Corner(Vec2 At, byte[] Colours);

    public static float SrgbToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public static float LinearToSrgb(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }

    private static float Euclid(float x, float m)
    {
        float r = x % m;
        return r < 0 ? r + m : r;
    }

    private static void Raster(int w, int h, Vec2 a, Vec2 b, Vec2 c, Action<int, Vector3> visit)
    {
        float ax = a.U * w, ay = a.V * h, bx = b.U * w, by = b.V * h, cx = c.U * w, cy = c.V * h;
        float d = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
        if (MathF.Abs(d) < 1e-12f || !float.IsFinite(d)) return;
        int x0 = (int)MathF.Max(MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx)) - 0.5f), 0f);
        int x1 = (int)MathF.Min(MathF.Max(MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx)) - 0.5f), 0f), w - 1);
        int y0 = (int)MathF.Max(MathF.Floor(MathF.Min(ay, MathF.Min(by, cy)) - 0.5f), 0f);
        int y1 = (int)MathF.Min(MathF.Max(MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy)) - 0.5f), 0f), h - 1);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float b1 = ((px - ax) * (cy - ay) - (cx - ax) * (py - ay)) / d;
                float b2 = ((bx - ax) * (py - ay) - (px - ax) * (by - ay)) / d;
                float b0 = 1f - b1 - b2;
                if (b0 >= -1e-5f && b1 >= -1e-5f && b2 >= -1e-5f) visit(y * w + x, new Vector3(b0, b1, b2));
            }
    }

    private static (float U, float V)? DecalUv(float[] m, float u, float v)
    {
        float w = m[2] * u + m[5] * v + m[8];
        if (MathF.Abs(w) < 1e-8f) return null;
        return ((m[0] * u + m[3] * v + m[6]) / w, (m[1] * u + m[4] * v + m[7]) / w);
    }

    private static (float U, float V)? ZoneUv(DecorationLayer l, float u, float v)
    {
        if (PedDecorations.IsIdentity(l.Zone)) return (u, v);
        if (DecalUv(l.Zone, u, v) is not var (zu, zv)) return null;
        return zu is >= 0f and <= 1f && zv is >= 0f and <= 1f ? (zu, zv) : null;
    }

    private static bool InsideClip(Vector4[] clip, float u, float v)
    {
        foreach (var e in clip)
            if ((u - (double)e.X) * ((double)e.W - e.Y) - (v - (double)e.Y) * ((double)e.Z - e.X) < 0) return false;
        return true;
    }

    private static Vector3 Hue(float h) => Vector3.Clamp(new Vector3(MathF.Abs(6 * h - 3) - 1, 2 - MathF.Abs(6 * h - 2), 2 - MathF.Abs(6 * h - 4)), Vector3.Zero, Vector3.One);

    private static Vector4[]? InkStops(uint word)
    {
        if (word >> 24 == 0) return null;
        float h = (word & 0xff) / 255f, s = ((word >> 8) & 0xff) / 255f, v = ((word >> 16) & 0xff) / 255f, a = (word >> 24) / 255f;
        var ramp = Hue(h);
        static float Q(float x) => MathF.Truncate(Math.Clamp(x, 0f, 1f) * 255f + 0.5f) / 255f;
        Vector4 Stop(float value, float sat, float alpha) => new(Q(SrgbToLinear(value * (1 + (ramp.X - 1) * sat))), Q(SrgbToLinear(value * (1 + (ramp.Y - 1) * sat))), Q(SrgbToLinear(value * (1 + (ramp.Z - 1) * sat))), alpha);
        return [Stop(0.1f * v, s, 1f), Stop(v, s, a), Stop(0.45f + 0.55f * v, 0.55f * s, 1f)];
    }

    private static Vector3 Gradient(Vector4[] s, float g)
    {
        var (a, b, t) = g < 0.5f ? (s[0], s[1], 2 * g) : (s[1], s[2], 2 * g - 1);
        var c = a + (b - a) * t;
        return new Vector3(c.X, c.Y, c.Z);
    }

    private static Vector3 Saturate(Vector3 c, float s)
    {
        if (s == 1f) return c;
        float mx = MathF.Max(c.X, MathF.Max(c.Y, c.Z)), mn = MathF.Min(c.X, MathF.Min(c.Y, c.Z)), d = mx - mn;
        float h = d <= 0 ? 0 : mx == c.X ? Euclid((c.Y - c.Z) / (6 * d), 1f) : mx == c.Y ? (c.Z - c.X) / (6 * d) + 1f / 3f : (c.X - c.Y) / (6 * d) + 2f / 3f;
        float sat = d / (mx + 1e-10f) * s;
        var r = Hue(h);
        return new Vector3(((r.X - 1) * sat + 1) * mx, ((r.Y - 1) * sat + 1) * mx, ((r.Z - 1) * sat + 1) * mx);
    }

    private static (Vector3 Colour, float Alpha) Shade(DecorationLayer l, Vector4[]?[] inks, Vector4 t)
    {
        bool secondary = inks[1] is not null || inks[2] is not null;
        Vector3 c;
        float a;
        if (inks[0] is { } s0) (c, a) = (Gradient(s0, t.Y) * s0[1].W, t.W);
        else if (secondary) (c, a) = (Vector3.Zero, 0f);
        else (c, a) = (new Vector3(t.X, t.Y, t.Z), t.W);
        for (int k = 1; k < 3; k++)
        {
            if (inks[k] is not { } ink) continue;
            float ch = k == 1 ? t.X : t.Z;
            float w = ink[1].W * ch;
            c = Gradient(ink, t.Y) * w + c * (1 - w);
            a = MathF.Min(MathF.Max(a, ch), t.W);
        }
        return (Saturate(c, l.Saturation), Math.Clamp(a, 0f, 1f));
    }

    private static Vector3 HsvToRgb(Vector3 hsv)
    {
        var (h, s, v) = (hsv.X, hsv.Y, hsv.Z);
        if (s == 0) return new Vector3(v);
        float h6 = (h - MathF.Floor(h)) * 6, f = h6 - MathF.Floor(h6);
        float p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
        return (int)h6 switch
        {
            0 => new(v, t, p),
            1 => new(q, v, p),
            2 => new(p, v, t),
            3 => new(p, q, v),
            4 => new(t, p, v),
            _ => new(v, p, q),
        };
    }

    private static Vector3 RgbToHsv(Vector3 c)
    {
        float v = MathF.Max(c.X, MathF.Max(c.Y, c.Z)), d = v - MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        if (d == 0) return new Vector3(0, 0, v);
        float h = c.X == v ? (c.Y - c.Z) / d : c.Y == v ? (c.Z - c.X) / d + 2 : (c.X - c.Y) / d + 4;
        return new Vector3((h < 0 ? h + 6 : h) / 6, d / v, v);
    }

    private static readonly float[,] Xyz = { { 0.4124564f, 0.3575761f, 0.1804375f }, { 0.2126729f, 0.7151522f, 0.072175f }, { 0.0193339f, 0.119192f, 0.9503041f } };
    private static readonly Vector3 White = new(0.95047f, 1f, 1.08883f);

    private static float Signed(Func<float, float> f, float c) => c < 0 ? -f(-c) : f(c);

    private static float LinearToSrgbOpen(float c) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;

    private static Vector3 SrgbToLab(Vector3 c)
    {
        var l = new[] { Signed(SrgbToLinear, c.X), Signed(SrgbToLinear, c.Y), Signed(SrgbToLinear, c.Z) };
        var w = new[] { White.X, White.Y, White.Z };
        var xyz = new float[3];
        for (int i = 0; i < 3; i++) xyz[i] = (Xyz[i, 0] * l[0] + Xyz[i, 1] * l[1] + Xyz[i, 2] * l[2]) / w[i];
        static float F(float t) => t > 0.008856452f ? MathF.Cbrt(t) : 7.787037f * t + 16f / 116f;
        float fx = F(xyz[0]), fy = F(xyz[1]), fz = F(xyz[2]);
        return new Vector3(116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    private static Vector3 LabToSrgb(Vector3 lab)
    {
        float fy = (lab.X + 16) / 116, fx = fy + lab.Y * 0.002f, fz = fy - lab.Z * 0.005f;
        static float Inv(float t) => t * t * t > 0.008856452f ? t * t * t : (t - 16f / 116f) / 7.787037f;
        float y = lab.X > 8 ? fy * fy * fy : lab.X * 0.001107056f;
        var xyz = new[] { Inv(fx) * White.X, y * White.Y, Inv(fz) * White.Z };
        var m = Xyz;
        float det = m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
        var inv = new float[,]
        {
            { m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1], m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2], m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1] },
            { m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2], m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0], m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2] },
            { m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0], m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1], m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0] },
        };
        var lin = new float[3];
        for (int i = 0; i < 3; i++) lin[i] = Signed(LinearToSrgbOpen, (inv[i, 0] * xyz[0] + inv[i, 1] * xyz[1] + inv[i, 2] * xyz[2]) / det);
        return new Vector3(lin[0], lin[1], lin[2]);
    }

    private static uint MakeupInk(uint ink, Vector4 p, uint tone)
    {
        if (p.W == 0) return ink;
        static float Byte(uint w, int i) => ((w >> (8 * i)) & 0xff) / 255f;
        var rgb = HsvToRgb(new Vector3(Byte(ink, 0), Byte(ink, 1), Byte(ink, 2)));
        var lab = SrgbToLab(new Vector3(Byte(tone, 0), Byte(tone, 1), Byte(tone, 2)));
        var target = LabToSrgb(lab + new Vector3(p.X, p.Y, p.Z));
        var hsv = RgbToHsv(rgb + (target - rgb) * p.W);
        static uint Q(float x) => (uint)Math.Clamp((int)(x * 255f + 0.5f), 0, 255);
        return (ink & 0xff00_0000) | Q(hsv.Z) << 16 | Q(hsv.Y) << 8 | Q(hsv.X);
    }

    private static bool IsMakeup(DecorationLayer l)
    {
        for (int i = 0; i < 3; i++)
            if (l.Inks[i] >> 24 != 0 && l.Makeup[i].W != 0) return true;
        return false;
    }

    private static float BlendChannel(uint flags, float b, float s) =>
        (flags & Multiply) != 0 ? b * s
        : (flags & Screen) != 0 ? 1 - (1 - b) * (1 - s)
        : (flags & Overlay) != 0 ? (b < 0.5f ? 2 * b * s : 1 - 2 * (1 - b) * (1 - s))
        : s;

    private static IEnumerable<(DecorationLayer Layer, DecorationLayer? Mask)> Masked(IReadOnlyList<DecorationLayer> layers)
    {
        for (int i = 0; i < layers.Count;)
        {
            var mask = i + 1 < layers.Count && (layers[i + 1].Flags & Mask) != 0 ? layers[i + 1] : null;
            yield return (layers[i], mask);
            i += mask is null ? 1 : 2;
        }
    }

    public static bool IsSplitLayout(IReadOnlyList<(Vec2 A, Vec2 B)> uv)
    {
        long fit = 0, lo = 0, hi = 0;
        foreach (var (a, b) in uv)
        {
            if (MathF.Abs(b.V - a.V) > 2e-3f) continue;
            if (MathF.Abs(b.U - a.U / 2) < 2e-3f && a.U > 0.01f) { fit++; lo++; }
            else if (MathF.Abs(b.U - 0.5f - a.U / 2) < 2e-3f) { fit++; hi++; }
            else if (MathF.Abs(b.U - a.U) < 2e-3f) fit++;
        }
        return uv.Count > 0 && fit * 10 >= uv.Count * 9L && lo * 20 >= uv.Count && hi * 20 >= uv.Count;
    }

    private static List<Vec2>? Set(DecodedMesh m, int set) => set < m.Uvs.Count && m.Uvs[set].Uv.Count == m.Positions.Count ? m.Uvs[set].Uv : null;

    private static List<(Vec2 At, Vec2 Carry)[]> Pairs(IEnumerable<(DecodedMesh Mesh, List<uint> Indices)> meshes, int at, int carry)
    {
        var result = new List<(Vec2, Vec2)[]>();
        foreach (var (m, indices) in meshes)
        {
            if (Set(m, at) is not { } a || Set(m, carry) is not { } c) continue;
            for (int t = 0; t + 2 < indices.Count; t += 3)
            {
                int i0 = (int)indices[t], i1 = (int)indices[t + 1], i2 = (int)indices[t + 2];
                if (i0 >= a.Count || i1 >= a.Count || i2 >= a.Count) continue;
                result.Add([(a[i0], c[i0]), (a[i1], c[i1]), (a[i2], c[i2])]);
            }
        }
        return result;
    }

    private static List<Corner[]> Corners(IEnumerable<(DecodedMesh Mesh, List<uint> Indices)> meshes, int set)
    {
        var result = new List<Corner[]>();
        foreach (var (m, indices) in meshes)
        {
            if (Set(m, set) is not { } at) continue;
            var colours = m.Colors is { } cs && cs.Length == 4 * m.Positions.Count ? cs : null;
            Corner Make(int i)
            {
                var c = new byte[8] { 255, 255, 255, 255, 255, 255, 255, 255 };
                if (colours is not null) Array.Copy(colours, 4 * i, c, 0, 4);
                return new Corner(at[i], c);
            }
            for (int t = 0; t + 2 < indices.Count; t += 3)
                if (indices[t] < at.Count && indices[t + 1] < at.Count && indices[t + 2] < at.Count)
                    result.Add([Make((int)indices[t]), Make((int)indices[t + 1]), Make((int)indices[t + 2])]);
        }
        return result;
    }

    private static byte[] RegionCap(int w, int h, List<Corner[]> tris, Region region, uint mode)
    {
        var covered = new bool[w * h];
        if (region == Region.Mask)
            foreach (var t in tris)
                Raster(w, h, t[0].At, t[1].At, t[2].At, (i, _) => covered[i] = true);
        bool On(long x, long y) => x >= 0 && y >= 0 && x < w && y < h && covered[y * w + x];
        float Value(Corner c)
        {
            if (region == Region.Vertex) return mode < 8 ? c.Colours[mode] / 255f : 1f;
            long x = (long)MathF.Floor(c.At.U * w), y = (long)MathF.Floor(c.At.V * h);
            return On(x - 1, y - 1) && On(x - 1, y) && On(x, y + 1) && On(x + 1, y + 1) ? 1f : 0f;
        }
        var cap = new float[w * h];
        var hit = new bool[w * h];
        foreach (var t in tris)
        {
            float z0 = Value(t[0]), z1 = Value(t[1]), z2 = Value(t[2]);
            Raster(w, h, t[0].At, t[1].At, t[2].At, (i, b) =>
            {
                cap[i] = Math.Clamp(b.X * z0 + b.Y * z1 + b.Z * z2, 0f, 1f);
                hit[i] = true;
            });
        }
        for (int pass = 0; pass < 16; pass++)
        {
            var was = (bool[])hit.Clone();
            var prev = (float[])cap.Clone();
            bool grew = false;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (was[i]) continue;
                    float sum = 0;
                    int n = 0;
                    for (int q = 0; q < 4; q++)
                    {
                        int a = x + Dx[q], b = y + Dy[q];
                        if (a >= 0 && b >= 0 && a < w && b < h && was[b * w + a]) { sum += prev[b * w + a]; n++; }
                    }
                    if (n == 0) continue;
                    cap[i] = sum / n;
                    hit[i] = true;
                    grew = true;
                }
            if (!grew) break;
        }
        var result = new byte[w * h];
        for (int i = 0; i < result.Length; i++) result[i] = hit[i] ? (byte)MathF.Round(cap[i] * 255f) : (byte)255;
        return result;
    }

    private static Region? RegionOf(IReadOnlyList<DecorationLayer> layers) =>
        layers.Any(l => (l.Flags & RegionMask) != 0) ? Region.Mask : layers.Any(l => (l.Flags & RegionVertex) != 0) ? Region.Vertex : null;

    private static List<Drawn> Layers(IReadOnlyList<Decoration> found, bool skin)
    {
        var result = new List<Drawn>();
        foreach (var d in found)
        {
            var region = skin ? RegionOf(d.Layers) : null;
            var slot = PedDecorations.SlotOf(d.Category);
            int? set = slot switch { DecorationSlot.Head => 0, DecorationSlot.BodyUpper or DecorationSlot.BodyLower => 1, _ => null };
            bool on = skin && d.Projection != 0 && set is not null;
            bool garment = !skin || slot == DecorationSlot.None;
            foreach (var (l, mask) in Masked(d.Layers))
                result.Add(new Drawn(l, mask, d, region is { } r ? (r, l.Set) : null,
                    on && l.RecordSet == set && l.Set < 6 ? (d.Projection, (int)l.RecordSet, (int)l.Set) : null,
                    garment && l.RecordSet > 0 ? (int)l.RecordSet : null));
        }
        return result;
    }

    private sealed record Plan(Space Space, int SpaceW, int SpaceH, UvGrid? Own, Dictionary<(Region, uint), byte[]> Caps, Dictionary<(ulong, int, int), UvGrid> Maps, Dictionary<int, UvGrid> Records);

    public sealed class Target(byte[] rgba, int w, int h)
    {
        public byte[] Rgba { get; } = rgba;
        public int W { get; } = w;
        public int H { get; } = h;
        public int Layers { get; set; }

        public static Target? Of(DecodedTexture? t) => t is { } x && x.Width > 0 && x.Height > 0 && x.Rgba.Length >= 4 * x.Width * x.Height
            ? new Target((byte[])x.Rgba.Clone(), (int)x.Width, (int)x.Height)
            : null;

        public static Target Flat(int w, int h, byte r, byte g, byte b)
        {
            var rgba = new byte[4 * w * h];
            for (int o = 0; o < rgba.Length; o += 4)
            {
                rgba[o] = r;
                rgba[o + 1] = g;
                rgba[o + 2] = b;
                rgba[o + 3] = 255;
            }
            return new Target(rgba, w, h);
        }

        public DecodedTexture Texture(ulong key) => new() { Rgba = Rgba, Width = (uint)W, Height = (uint)H, Mip = 0, Key = key };
    }

    public sealed class Targets
    {
        public Target? Normal { get; init; }
        public Target? Spec { get; init; }
        public bool GltfSpec { get; init; }
        public Target? Spec2 { get; init; }
    }

    private readonly record struct Sampled(float U, float V, float Du, float Dv, Vector3 Colour, float K);

    private static Vector4? ConstWord(DecorationLayer l, uint flag, int slot)
    {
        uint word = l.ConstExtra[slot];
        if ((l.Flags & flag) == 0 || word == 0) return null;
        return new Vector4(word & 0xff, (word >> 8) & 0xff, (word >> 16) & 0xff, word >> 24) / 255f;
    }

    public static (float X, float Y)[] NormalRotation(DecorationLayer l, float u, float v)
    {
        float su = (l.Flags & FoldU) != 0 && u > 0.5f ? -1f : 1f, sv = (l.Flags & FoldV) != 0 && v > 0.5f ? -1f : 1f;
        var z = l.Zone;
        float[] m = (l.Flags & SkipUvTransform) != 0 ? [1f, 0, 0, 0, 1f, 0, 0, 0, 1f] : l.Matrix;
        float j00 = z[0] * su * m[0] + z[1] * sv * m[3];
        float j01 = z[3] * su * m[0] + z[4] * sv * m[3];
        float j10 = z[0] * su * m[1] + z[1] * sv * m[4];
        float j11 = z[3] * su * m[1] + z[4] * sv * m[4];
        static (float, float) Unit(float a, float b, (float, float) fallback)
        {
            float len = MathF.Sqrt(a * a + b * b);
            return len > 1e-6f ? (a / len, b / len) : fallback;
        }
        var r0 = Unit(j00, j01, (1f, 0f));
        var r1 = Unit(j10, j11, (0f, 1f));
        return [(r0.Item1, r1.Item1), (r0.Item2, r1.Item2)];
    }

    public static (byte R, byte G, byte B) BlendNormal(byte r, byte g, byte b, float nx, float ny, float sb, float w, bool replace)
    {
        if (w <= 0) return (r, g, b);
        float ox, oy, oz;
        if (replace)
        {
            float bx = r / 255f * 2 - 1, by = g / 255f * 2 - 1;
            float bz = b == 0 ? MathF.Sqrt(MathF.Max(1 - bx * bx - by * by, 0)) : b / 255f * 2 - 1;
            float bl = MathF.Sqrt(bx * bx + by * by + bz * bz);
            if (bl > 1e-6f) (bx, by, bz) = (bx / bl, by / bl, bz / bl);
            else (bx, by, bz) = (0, 0, 1);
            float sz = MathF.Sqrt(MathF.Max(1 - nx * nx - ny * ny, 0));
            (ox, oy, oz) = (bx + (nx - bx) * w, by + (ny - by) * w, bz + (sz - bz) * w);
        }
        else
        {
            float tx = r / 255f * 2 - 1, ty = g / 255f * 2 - 1;
            float tz = b == 0 ? MathF.Sqrt(MathF.Max(1 - tx * tx - ty * ty, 0)) + 1 : MathF.Max(b / 255f * 2, 1e-5f);
            float ux = -nx * w, uy = -ny * w, uz = 1 + (sb * 2 - 2) * w;
            float d = tx * ux + ty * uy + tz * uz;
            (ox, oy, oz) = (d / tz * tx + nx * w, d / tz * ty + ny * w, d - uz);
        }
        float ol = MathF.Max(MathF.Sqrt(ox * ox + oy * oy + oz * oz), 1e-6f);
        static byte Q(float c) => (byte)MathF.Round(Math.Clamp(c * 0.5f + 0.5f, 0f, 1f) * 255f);
        return (Q(ox / ol), Q(oy / ol), Q(oz / ol));
    }

    private static byte Lerp(byte d, float s, float k) => (byte)MathF.Round((d / 255f + (Math.Clamp(s, 0f, 1f) - d / 255f) * k) * 255f);

    private static void Pass(Target target, Func<int, int, int, int, Sampled?> eval, Action<byte[], int, Sampled> write)
    {
        Parallel.For(0, target.H, y =>
        {
            for (int x = 0; x < target.W; x++)
                if (eval(x, y, target.W, target.H) is { } sp) write(target.Rgba, 4 * (y * target.W + x), sp);
        });
        target.Layers++;
    }

    private static bool Paint(byte[] rgba, int w, int h, List<Drawn> layers, Plan plan, Decals decals, uint? tone, DecorationReport report, Targets? pbr = null)
    {
        bool any = false;
        var empty = new UvGrid(plan.SpaceW, plan.SpaceH);
        var emptyRecord = new UvGrid(w, h);
        foreach (var drawn in layers)
        {
            report.Layer();
            var l = drawn.Layer;
            bool skipAlbedo = (l.Flags & SkipAlbedo) != 0;
            if (skipAlbedo && pbr is null) continue;
            if (IsMakeup(l))
            {
                if (tone is not { } t)
                {
                    report.MakeupWithoutTone();
                    continue;
                }
                l = l with { Inks = [.. l.Inks.Select((ink, i) => ink >> 24 != 0 ? MakeupInk(ink, l.Makeup[i], t) : ink)] };
            }
            bool constant = (l.Flags & ConstDiffuse) != 0;
            Image? tex = null;
            if (!constant)
            {
                tex = decals.Get(l.Diffuse);
                if (tex is null && !skipAlbedo)
                {
                    report.MissingDecal();
                    continue;
                }
                if (tex is not null && !skipAlbedo && !l.Inks.Any(c => c >> 24 != 0) && tex.IsMask)
                {
                    report.UncolouredMask();
                    continue;
                }
            }
            var maskLayer = drawn.MaskLayer;
            var maskImage = maskLayer is not null ? decals.Get(maskLayer.Diffuse) : null;
            if (maskImage is null) maskLayer = null;
            (Vector3 Colour, float Alpha)? constRgba = null;
            if (constant)
            {
                uint cd = l.ConstDiffuse;
                static float Q(float x) => MathF.Truncate(Math.Clamp(SrgbToLinear(x), 0f, 1f) * 255f + 0.5f) / 255f;
                constRgba = (Saturate(new Vector3(Q((cd & 0xff) / 255f), Q(((cd >> 8) & 0xff) / 255f), Q(((cd >> 16) & 0xff) / 255f)), l.Saturation), (cd >> 24) / 255f);
            }
            else if (skipAlbedo && tex is null) constRgba = (Vector3.Zero, 1f);
            var inks = l.Inks.Select(InkStops).ToArray();
            bool wrapU = (l.Flags & WrapU) != 0, wrapV = (l.Flags & WrapV) != 0, dither = (l.Flags & StochasticDither) != 0, skipUv = (l.Flags & SkipUvTransform) != 0;
            bool sheet = PedDecorations.IsIdentity(l.Matrix) && PedDecorations.IsIdentity(l.Zone);
            var layerSpace = sheet ? Space.Part : plan.Space;
            var source = Source.Space;
            UvGrid? grid = null;
            if (drawn.Projected is { } p && p.At == (plan.Space == Space.Part ? 0 : 1))
            {
                source = p.At == p.Carry ? Source.Own : Source.Map;
                if (source == Source.Map) grid = plan.Maps.GetValueOrDefault((p.Id, p.At, p.Carry)) ?? empty;
            }
            else if (drawn.GarmentSet is { } gs)
            {
                source = Source.MappedRecord;
                grid = plan.Records.GetValueOrDefault(gs) ?? emptyRecord;
            }
            byte[]? cap = drawn.Region is { } rk ? plan.Caps.GetValueOrDefault(rk) : null;
            var layer = l;
            Sampled? Eval(int x, int y, int tw, int th)
            {
                float tu = (x + 0.5f) / tw, tv = (y + 0.5f) / th;
                int gx = tw == w ? x : Math.Min((int)MathF.Floor(tu * w), w - 1), gy = th == h ? y : Math.Min((int)MathF.Floor(tv * h), h - 1);
                int ti = gy * w + gx;
                Vector2 own;
                if (plan.Own is { } og)
                {
                    if (!og.Has[ti]) return null;
                    own = og.Uv[ti];
                }
                else own = new Vector2(tu, tv);
                int sx = Math.Clamp((int)MathF.Floor(own.X * plan.SpaceW), 0, plan.SpaceW - 1), sy = Math.Clamp((int)MathF.Floor(own.Y * plan.SpaceH), 0, plan.SpaceH - 1);
                int si = sy * plan.SpaceW + sx;
                float su, sv;
                if (source == Source.Space) (su, sv) = layerSpace == Space.BodyUpper ? (2 * own.X, own.Y) : (own.X, own.Y);
                else if (source == Source.MappedRecord)
                {
                    if (!grid!.Has[ti]) return null;
                    (su, sv) = (grid.Uv[ti].X, grid.Uv[ti].Y);
                }
                else (su, sv) = (own.X, own.Y);
                if (ZoneUv(layer, su, sv) is not var (u, v)) return null;
                if (source == Source.Map)
                {
                    if (!grid!.Has[si]) return null;
                    (u, v) = (grid.Uv[si].X, grid.Uv[si].Y);
                }
                if (!InsideClip(layer.Clip, u, v)) return null;
                float fu = (layer.Flags & FoldU) != 0 ? 0.5f - MathF.Abs(u - 0.5f) : u, fv = (layer.Flags & FoldV) != 0 ? 0.5f - MathF.Abs(v - 0.5f) : v;
                float du, dv;
                if (skipUv) (du, dv) = (fu, fv);
                else if (DecalUv(layer.Matrix, fu, fv) is var (mu, mv)) (du, dv) = (mu, mv);
                else return null;
                if ((layer.Flags & SeamWrap) != 0)
                {
                    static float Shift(float s, float m) => s + m < 1 ? s + m : s - m > 0 ? s - m : s;
                    (du, dv) = (Shift(du, layer.Matrix[0]), Shift(dv, layer.Matrix[4]));
                }
                Vector3 colour;
                float alpha;
                if (constRgba is { } cr) (colour, alpha) = cr;
                else
                {
                    if (!wrapU && du is < 0f or > 1f || !wrapV && dv is < 0f or > 1f) return null;
                    (colour, alpha) = Shade(layer, inks, tex!.ShaderSampleWrapped(du, dv, wrapU, wrapV));
                }
                float coverage = layer.Opacity;
                if (cap is not null) coverage = MathF.Min(coverage, cap[si] / 255f);
                if (maskLayer is not null)
                {
                    float factor = 1f;
                    var mt = (maskLayer.Flags & SkipUvTransform) != 0 ? (u, v) : DecalUv(maskLayer.Matrix, u, v);
                    if (mt is var (mu2, mv2))
                    {
                        float a = maskImage!.ShaderSampleWrapped(mu2, mv2, (maskLayer.Flags & WrapU) != 0, (maskLayer.Flags & WrapV) != 0).W;
                        if ((maskLayer.Flags & MaskInverted) != 0) a = 1 - a;
                        factor = 1 - (1 - a) * maskLayer.Opacity;
                    }
                    coverage *= factor;
                }
                float k = Math.Clamp(alpha * coverage, 0f, 1f);
                if (k <= 0) return null;
                if (dither)
                {
                    float hash = Euclid(127507f * MathF.Cos(23.1407f * du + 2.66514f * dv), 1f);
                    k = k >= hash ? alpha : 0f;
                    if (k <= 0) return null;
                }
                return new Sampled(u, v, du, dv, colour, k);
            }
            if (!skipAlbedo)
            {
                int touched = 0;
                Parallel.For(0, h, y =>
                {
                    bool rowTouched = false;
                    for (int x = 0; x < w; x++)
                    {
                        if (Eval(x, y, w, h) is not { } sp) continue;
                        int o = 4 * (y * w + x);
                        for (int c = 0; c < 3; c++)
                        {
                            float s = SrgbToLinear(rgba[o + c] / 255f);
                            float d = BlendChannel(layer.Flags, s, Math.Clamp(sp.Colour[c], 0f, 1f));
                            rgba[o + c] = (byte)MathF.Round(LinearToSrgb(s + (d - s) * sp.K) * 255f);
                        }
                        rowTouched = true;
                    }
                    if (rowTouched) Volatile.Write(ref touched, 1);
                });
                if (touched != 0)
                {
                    report.Paint();
                    any = true;
                }
            }
            if (pbr is null) continue;
            if (pbr.Normal is { } normal)
            {
                var cn = ConstWord(layer, ConstNormal, 0);
                var ntex = (layer.Flags & ConstNormal) != 0 ? null : decals.Get(layer.Slot(1));
                bool replace = (layer.Flags & NormalReplace) != 0 || cn is not null && (layer.Flags & NormalLerp) != 0;
                bool identity = cn is { } ci && !replace && MathF.Abs(ci.X - 0.5f) < 0.01f && MathF.Abs(ci.Y - 0.5f) < 0.01f && ci.Z > 0.99f;
                if (!identity && (cn is not null || ntex is not null))
                    Pass(normal, Eval, (px, o, sp) =>
                    {
                        float rx, ry, sb;
                        if (cn is { } c) (rx, ry, sb) = (c.X * 2 - 1, c.Y * 2 - 1, c.Z);
                        else
                        {
                            var s = ntex!.SampleWrapped(sp.Du, sp.Dv, wrapU, wrapV);
                            (rx, ry, sb) = (s.X * 2 - 1, s.Y * 2 - 1, 1f);
                        }
                        var rot = NormalRotation(layer, sp.U, sp.V);
                        float nx = rot[0].X * rx + rot[0].Y * ry, ny = rot[1].X * rx + rot[1].Y * ry;
                        (px[o], px[o + 1], px[o + 2]) = BlendNormal(px[o], px[o + 1], px[o + 2], nx, ny, sb, sp.K, replace);
                        px[o + 3] = 255;
                    });
            }
            if (pbr.Spec is { } spec)
            {
                var cs = ConstWord(layer, ConstSpec, 1);
                var stex = (layer.Flags & ConstSpec) != 0 ? null : decals.Get(layer.Slot(2));
                bool gltf = pbr.GltfSpec;
                if (cs is not null || stex is not null)
                    Pass(spec, Eval, (px, o, sp) =>
                    {
                        var s = cs ?? stex!.SampleWrapped(sp.Du, sp.Dv, wrapU, wrapV);
                        if (gltf)
                        {
                            px[o + 1] = Lerp(px[o + 1], s.Y, sp.K);
                            px[o + 2] = Lerp(px[o + 2], s.X, sp.K);
                        }
                        else
                        {
                            px[o] = Lerp(px[o], s.X, sp.K);
                            px[o + 1] = Lerp(px[o + 1], s.Y, sp.K);
                            if (cs is null || s.Z > 0) px[o + 2] = Lerp(px[o + 2], s.Z, sp.K);
                            else if (skipAlbedo && sp.K > 0.1f) px[o + 2] = 126;
                        }
                        px[o + 3] = 255;
                    });
            }
            if (pbr.Spec2 is { } spec2)
            {
                var c2 = ConstWord(layer, ConstSpec2, 3);
                var s2tex = (layer.Flags & ConstSpec2) != 0 ? null : decals.Get(layer.Slot(4));
                if (c2 is not null || s2tex is not null)
                    Pass(spec2, Eval, (px, o, sp) =>
                    {
                        var s = c2 ?? s2tex!.SampleWrapped(sp.Du, sp.Dv, wrapU, wrapV);
                        px[o] = Lerp(px[o], s.X, sp.K);
                        px[o + 1] = (byte)MathF.Round(Math.Clamp(s.Y, 0f, 1f) * 255f);
                        px[o + 2] = Lerp(px[o + 2], s.Z, sp.K);
                        px[o + 3] = 255;
                    });
            }
        }
        return any || pbr is { } done && (done.Normal?.Layers > 0 || done.Spec?.Layers > 0 || done.Spec2?.Layers > 0);
    }

    private static ulong KeyOf(ulong baseKey, IReadOnlyList<Decoration> found, int side)
    {
        ulong h = 0xcbf2_9ce4_8422_2325UL ^ baseKey;
        foreach (var d in found) h = (h ^ d.Name) * 0x100_0000_01b3UL;
        return (h ^ (ulong)(side + 1) ^ 0x4445_434f_0000_0000UL) * 0x100_0000_01b3UL;
    }

    private static Dictionary<int, UvGrid> RecordGrids(List<Drawn> layers, List<(DecodedMesh, List<uint>)> meshes, int w, int h)
    {
        var grids = new Dictionary<int, UvGrid>();
        foreach (int set in layers.Select(d => d.GarmentSet).OfType<int>().Distinct())
        {
            var tris = Pairs(meshes, 0, set);
            var grid = UvGrid.Raster(w, h, tris);
            grid.Dilate(tris.Select(t => new[] { t[0].At, t[1].At, t[2].At }), 8);
            grids[set] = grid;
        }
        return grids;
    }

    public static bool BakeGarment(IReadOnlyList<DecodedMesh> group, IReadOnlyList<Decoration> found, Decals decals, DecorationReport report)
    {
        if (group.Count == 0 || group[0].Texture is not { } baseTexture || found.Count == 0) return false;
        int w = (int)baseTexture.Width, h = (int)baseTexture.Height;
        if (baseTexture.Rgba.Length < 4 * w * h) return false;
        var layers = Layers(found, skin: false);
        var meshes = group.Select(m => (m, m.Indices)).ToList();
        var plan = new Plan(Space.Part, w, h, null, [], [], RecordGrids(layers, meshes, w, h));
        var rgba = (byte[])baseTexture.Rgba.Clone();
        var (wantNormal, wantSpec, _) = Wanted(layers);
        var pbr = new Targets
        {
            Normal = wantNormal ? Target.Of(group[0].NormalMap) ?? Target.Flat(w, h, 128, 128, 255) : null,
            Spec = wantSpec ? Target.Of(group[0].MetalRoughness) ?? Target.Flat(w, h, 255, 217, 0) : null,
            GltfSpec = true,
        };
        if (!Paint(rgba, w, h, layers, plan, decals, null, report, pbr)) return false;
        ulong key = KeyOf(baseTexture.Key, found, 0);
        var baked = new DecodedTexture { Rgba = rgba, Width = (uint)w, Height = (uint)h, Mip = baseTexture.Mip, Key = key };
        report.Texture();
        foreach (var m in group)
        {
            m.Texture = baked;
            Store(m, pbr, key, gltf: true);
        }
        return true;
    }

    private static (bool Normal, bool Spec, bool Spec2) Wanted(List<Drawn> layers)
    {
        bool normal = false, spec = false, spec2 = false;
        foreach (var d in layers)
        {
            var l = d.Layer;
            normal |= ConstWord(l, ConstNormal, 0) is not null || (l.Flags & ConstNormal) == 0 && l.Slot(1) != 0;
            spec |= ConstWord(l, ConstSpec, 1) is not null || (l.Flags & ConstSpec) == 0 && l.Slot(2) != 0;
            spec2 |= ConstWord(l, ConstSpec2, 3) is not null || (l.Flags & ConstSpec2) == 0 && l.Slot(4) != 0;
        }
        return (normal, spec, spec2);
    }

    private static void Store(DecodedMesh m, Targets pbr, ulong key, bool gltf)
    {
        if (pbr.Normal is { Layers: > 0 } n) m.NormalMap = n.Texture(key ^ 0x4e52_4d00_0000_0000UL);
        if (pbr.Spec is { Layers: > 0 } s)
        {
            var t = s.Texture(key ^ 0x5350_4543_0000_0000UL);
            if (gltf) m.MetalRoughness = t;
            else m.SpecularMap = t;
        }
        if (pbr.Spec2 is { Layers: > 0 } s2) m.SkinDetail = s2.Texture(key ^ 0x5350_3200_0000_0000UL);
    }

    private static Targets SkinTargets(DecodedMesh first, List<Drawn> layers)
    {
        var (normal, spec, spec2) = Wanted(layers);
        int w = (int)first.Texture!.Value.Width, h = (int)first.Texture!.Value.Height;
        return new Targets
        {
            Normal = normal ? Target.Of(first.NormalMap) ?? Target.Flat(w, h, 128, 128, 255) : null,
            Spec = spec ? Target.Of(first.SpecularMap) : null,
            Spec2 = spec2 ? Target.Of(first.SkinDetail) : null,
        };
    }

    public static List<DecodedMesh> BakeSkin(IReadOnlyList<DecodedMesh> group, IReadOnlyList<Decoration> found, PedDecorations catalogue, Decals decals, uint? tone, DecorationReport report)
    {
        if (group.Count == 0 || group[0].Texture is not { } baseTexture || found.Count == 0) return [];
        int w = (int)baseTexture.Width, h = (int)baseTexture.Height;
        if (baseTexture.Rgba.Length < 4 * w * h) return [];
        var layers = Layers(found, skin: true);
        var all = group.Select(m => (m, m.Indices)).ToList();
        bool body = found.Any(d => PedDecorations.SlotOf(d.Category) == DecorationSlot.BodyUpper);
        bool legs = found.Any(d => PedDecorations.SlotOf(d.Category) == DecorationSlot.BodyLower && d.Projection != 0);
        var split = body ? Pairs(all, 0, 3) : [];
        var space = body && IsSplitLayout([.. split.SelectMany(t => t)]) ? Space.BodyUpper : legs && Pairs(all, 0, 1).Count > 0 ? Space.SecondSet : Space.Part;
        int layout = space == Space.Part ? 0 : 1;
        int spaceW = space == Space.BodyUpper ? 2 * w : w, spaceH = h;
        var caps = new Dictionary<(Region, uint), byte[]>();
        var wanted = layers.Select(d => d.Region).OfType<(Region, uint)>().Distinct().ToList();
        if (wanted.Count > 0)
        {
            var corners = Corners(all, layout);
            foreach (var (r, m) in wanted) caps[(r, m)] = RegionCap(spaceW, spaceH, corners, r, m);
        }
        var maps = new Dictionary<(ulong, int, int), UvGrid>();
        foreach (var (id, at, carry) in layers.Select(d => d.Projected).OfType<(ulong, int, int)>().Where(p => p.Item2 == layout && p.Item2 != p.Item3).Distinct())
        {
            if (catalogue.Projection(id) is not { } mesh) continue;
            var grid = UvGrid.Raster(spaceW, spaceH, mesh.Pairs(at, carry));
            grid.Dilate(mesh.AtTriangles(at), 8);
            maps[(id, at, carry)] = grid;
        }
        var records = RecordGrids(layers, all, w, h);
        var sides = new List<List<(DecodedMesh Mesh, List<uint> Indices)>>();
        if (space == Space.BodyUpper)
        {
            var left = new List<(DecodedMesh, List<uint>)>();
            var right = new List<(DecodedMesh, List<uint>)>();
            foreach (var m in group)
            {
                var a = new List<uint>();
                var b = new List<uint>();
                var u3 = Set(m, 3);
                for (int t = 0; t + 2 < m.Indices.Count; t += 3)
                {
                    float c = u3 is null ? 0f : (u3[(int)m.Indices[t]].U + u3[(int)m.Indices[t + 1]].U + u3[(int)m.Indices[t + 2]].U) / 3f;
                    var target = c < 0.5f ? a : b;
                    target.Add(m.Indices[t]);
                    target.Add(m.Indices[t + 1]);
                    target.Add(m.Indices[t + 2]);
                }
                left.Add((m, a));
                right.Add((m, b));
            }
            sides.Add(left);
            sides.Add(right);
        }
        else sides.Add(all);
        var textures = new DecodedTexture?[sides.Count];
        var targets = new Targets[sides.Count];
        for (int s = 0; s < sides.Count; s++)
        {
            UvGrid? own = null;
            if (layout == 1)
            {
                own = UvGrid.Raster(w, h, Pairs(sides[s], 0, 1));
                own.Fill();
            }
            var rgba = (byte[])baseTexture.Rgba.Clone();
            targets[s] = SkinTargets(group[0], layers);
            if (!Paint(rgba, w, h, layers, new Plan(space, spaceW, spaceH, own, caps, maps, records), decals, tone, report, targets[s])) continue;
            report.Texture();
            textures[s] = new DecodedTexture { Rgba = rgba, Width = (uint)w, Height = (uint)h, Mip = baseTexture.Mip, Key = KeyOf(baseTexture.Key, found, s) };
        }
        var added = new List<DecodedMesh>();
        if (textures.All(t => t is null)) return added;
        if (sides.Count == 1)
        {
            foreach (var m in group)
            {
                m.Texture = textures[0];
                Store(m, targets[0], textures[0]!.Value.Key, gltf: false);
            }
            return added;
        }
        foreach (var (m, indices) in sides[1])
        {
            if (indices.Count == 0) continue;
            var copy = m.WithIndices(indices);
            if (textures[1] is { } right)
            {
                copy.Texture = right;
                Store(copy, targets[1], right.Key, gltf: false);
            }
            added.Add(copy);
        }
        foreach (var (m, indices) in sides[0])
        {
            if (textures[0] is { } left)
            {
                m.Texture = left;
                Store(m, targets[0], left.Key, gltf: false);
            }
            m.Indices = indices;
        }
        return added;
    }
}
