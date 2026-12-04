/* RAGEFORGE - Garment Bake */

using System.Collections.Concurrent;
using System.Numerics;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Peds;

public enum GarmentKind : byte
{
    Opaque,
    Cutout,
    Glass,
}

public sealed record GarmentPart(DecodedMesh Mesh, GarmentKind Kind, float HardAlpha);

public sealed record GarmentBaked(DecodedTexture Colour, DecodedTexture Surface, DecodedTexture? Normal, ulong WeaveMap, Vector4 Weave);

public static class GarmentBake
{
    private const int Target = 2048;
    private const int Grow = 4;
    private const byte Empty = 255;
    private static readonly (int X, int Y)[] Neighbours = [(1, 0), (-1, 0), (0, 1), (0, -1)];
    private static readonly ConcurrentDictionary<(ulong, int), Channel?> Channels = new();
    private static readonly ConcurrentDictionary<ulong, Picture?> Pictures = new();
    private static readonly HashSet<uint> SrgbFormats = [29, 72, 75, 78, 91, 99];

    private sealed class Channel
    {
        private readonly (int W, int H, byte[] P)[] _mips;

        public Channel(int w, int h, byte[] p)
        {
            var mips = new List<(int, int, byte[])> { (w, h, p) };
            while (w > 1 || h > 1)
            {
                int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
                var n = new byte[nw * nh];
                for (int y = 0; y < nh; y++)
                    for (int x = 0; x < nw; x++)
                    {
                        int x0 = Math.Min(2 * x, w - 1), x1 = Math.Min(2 * x + 1, w - 1), y0 = Math.Min(2 * y, h - 1), y1 = Math.Min(2 * y + 1, h - 1);
                        n[y * nw + x] = (byte)((p[y0 * w + x0] + p[y0 * w + x1] + p[y1 * w + x0] + p[y1 * w + x1] + 2) / 4);
                    }
                mips.Add((nw, nh, n));
                (w, h, p) = (nw, nh, n);
            }
            _mips = [.. mips];
            Mean = _mips[^1].P[0] / 255f;
        }

        public float Mean { get; }

        private float Level(int l, float u, float v)
        {
            var (w, h, p) = _mips[l];
            float x = u * w - 0.5f, y = v * h - 0.5f;
            float x0 = MathF.Floor(x), y0 = MathF.Floor(y);
            float fx = x - x0, fy = y - y0;
            int ix = Wrap((int)x0, w), iy = Wrap((int)y0, h), jx = Wrap((int)x0 + 1, w), jy = Wrap((int)y0 + 1, h);
            float top = p[iy * w + ix] + (p[iy * w + jx] - p[iy * w + ix]) * fx;
            float bottom = p[jy * w + ix] + (p[jy * w + jx] - p[jy * w + ix]) * fx;
            return (top + (bottom - top) * fy) / 255f;
        }

        public float Sample(float u, float v, float foot)
        {
            if (!float.IsFinite(u) || !float.IsFinite(v)) return Mean;
            float lod = MathF.Min(MathF.Log2(MathF.Max(foot * _mips[0].W, 1f)), _mips.Length - 1);
            int l = (int)lod;
            float a = Level(l, u, v);
            return l + 1 >= _mips.Length ? a : a + (Level(l + 1, u, v) - a) * (lod - l);
        }
    }

    private sealed class Picture
    {
        private readonly (int W, int H, byte[] P)[] _mips;
        private readonly bool _srgb;

        public Picture(int w, int h, byte[] p, bool srgb)
        {
            _srgb = srgb;
            var mips = new List<(int, int, byte[])> { (w, h, p) };
            while (w > 1 || h > 1)
            {
                int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
                var n = new byte[nw * nh * 4];
                for (int y = 0; y < nh; y++)
                    for (int x = 0; x < nw; x++)
                    {
                        int x0 = Math.Min(2 * x, w - 1), x1 = Math.Min(2 * x + 1, w - 1), y0 = Math.Min(2 * y, h - 1), y1 = Math.Min(2 * y + 1, h - 1);
                        for (int c = 0; c < 4; c++)
                            n[4 * (y * nw + x) + c] = (byte)((p[4 * (y0 * w + x0) + c] + p[4 * (y0 * w + x1) + c] + p[4 * (y1 * w + x0) + c] + p[4 * (y1 * w + x1) + c] + 2) / 4);
                    }
                mips.Add((nw, nh, n));
                (w, h, p) = (nw, nh, n);
            }
            _mips = [.. mips];
        }

        private Vector4 Level(int l, float u, float v)
        {
            var (w, h, p) = _mips[l];
            float x = u * w - 0.5f, y = v * h - 0.5f;
            float x0 = MathF.Floor(x), y0 = MathF.Floor(y);
            float fx = x - x0, fy = y - y0;
            int ix = Wrap((int)x0, w), iy = Wrap((int)y0, h), jx = Wrap((int)x0 + 1, w), jy = Wrap((int)y0 + 1, h);
            Vector4 At(int px, int py)
            {
                int o = 4 * (py * w + px);
                return new Vector4(p[o], p[o + 1], p[o + 2], p[o + 3]);
            }
            var c = Vector4.Lerp(Vector4.Lerp(At(ix, iy), At(jx, iy), fx), Vector4.Lerp(At(ix, jy), At(jx, jy), fx), fy) / 255f;
            return _srgb ? new Vector4(ToLinear(c.X), ToLinear(c.Y), ToLinear(c.Z), c.W) : c;
        }

        public Vector4 Sample(float u, float v, float foot)
        {
            if (!float.IsFinite(u) || !float.IsFinite(v)) return default;
            float lod = MathF.Min(MathF.Log2(MathF.Max(foot * _mips[0].W, 1f)), _mips.Length - 1);
            int l = (int)lod;
            var a = Level(l, u, v);
            return l + 1 >= _mips.Length ? a : Vector4.Lerp(a, Level(l + 1, u, v), lod - l);
        }
    }

    private readonly record struct Stops(Vector3 Dark, Vector3 Middle, Vector3 Light, float Alpha);

    private sealed record Place(float ScaleU, float ScaleV, float Sin, float Cos, float ShiftU, float ShiftV)
    {
        public static Place Of(FabricPlace p) => new(p.ScaleU, p.ScaleV, MathF.Sin(p.Rotation), MathF.Cos(p.Rotation), p.ShiftU, p.ShiftV);

        public float Reach => MathF.Max(MathF.Abs(ScaleU), MathF.Abs(ScaleV));

        public Vector2 Apply(Vector2 uv)
        {
            float u = uv.X * ScaleU, v = uv.Y * ScaleV;
            return new Vector2(u * Cos - v * Sin + ShiftU, u * Sin + v * Cos + ShiftV);
        }
    }

    private sealed record Layer(Channel Mask, Stops? Tint, Stops? Tint2, float Roughness, float RoughnessWeight, float Metallic, float MetallicWeight, bool Invert, Place Place)
    {
        public float At(Vector2 uv, float foot)
        {
            var p = Place.Apply(uv);
            float m = Mask.Sample(p.X, p.Y, foot * Place.Reach);
            return Invert ? 1f - m : m;
        }
    }

    private sealed record Pattern(Picture Map, float Opacity, Place Place, Stops?[] Tints, Stops?[] Tints2);

    private sealed record Sub(FabricSub Source, Stops Tint, Stops? Tint2, Channel? Grey, Channel? Rough, Channel? Metal, Channel? Cover, Place Tile, Pattern? Pattern, Layer[] Layers);

    private static int Wrap(int i, int n) => ((i % n) + n) % n;

    public static float ToLinear(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f);
    }

    public static float ToSrgb(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x <= 0.0031308f ? x * 12.92f : 1.055f * MathF.Pow(x, 1f / 2.4f) - 0.055f;
    }

    private static Stops StopsOf(uint colour)
    {
        var lin = new Vector3(ToLinear((colour & 0xff) / 255f), ToLinear(((colour >> 8) & 0xff) / 255f), ToLinear(((colour >> 16) & 0xff) / 255f));
        float v = MathF.Max(lin.X, MathF.Max(lin.Y, lin.Z));
        var light = v > 0 ? (0.55f * (lin / v - Vector3.One) + Vector3.One) * (0.55f * v + 0.45f) : new Vector3(0.45f);
        return new Stops(lin * 0.1f, lin, light, (colour >> 24) / 255f);
    }

    private static Stops? Tinted(uint? colour) => colour is { } c && c >> 24 != 0 ? StopsOf(c) : null;

    private static Vector3 Gradient(in Stops s, float g) => g < 0.5f ? Vector3.Lerp(s.Dark, s.Middle, 2f * g) : Vector3.Lerp(s.Middle, s.Light, 2f * (g - 0.5f));

    private static float Overlay(float a, float b) => a < 0.5f ? 2f * a * b : 1f - 2f * (1f - a) * (1f - b);

    private static float Pivoted(float c, float g, float pivot) => c < pivot ? g * c / pivot : 1f - (1f - g) * (1f - c) / (1f - pivot);

    private static Channel? ChannelOf(TextureCatalog catalog, ulong hash, int c) => hash == 0 ? null : Channels.GetOrAdd((hash, c), _ =>
    {
        if (catalog.Decode(hash) is not { } t || t.Width == 0 || t.Height == 0 || t.Rgba.Length < 4L * t.Width * t.Height) return null;
        var p = new byte[t.Width * t.Height];
        for (int i = 0; i < p.Length; i++) p[i] = t.Rgba[4 * i + c];
        return new Channel((int)t.Width, (int)t.Height, p);
    });

    private static Picture? PictureOf(TextureCatalog catalog, ulong hash) => hash == 0 ? null : Pictures.GetOrAdd(hash, _ =>
    {
        if (catalog.Decode(hash) is not { } t || t.Width == 0 || t.Height == 0 || t.Rgba.Length < 4L * t.Width * t.Height) return null;
        return new Picture((int)t.Width, (int)t.Height, t.Rgba[..(int)(4 * t.Width * t.Height)], catalog.Find(hash) is { } info && SrgbFormats.Contains(info.DxgiFormat));
    });

    private static Sub? Prepare(TextureCatalog catalog, FabricSub? s)
    {
        if (s is null) return null;
        var tile = Place.Of(new FabricPlace(s.Scale, s.Scale, s.Rotation, 0f, 0f));
        Pattern? pattern = null;
        if (s.Pattern is { } pat && PictureOf(catalog, pat.Map) is { } map)
            pattern = new Pattern(map, pat.Opacity, Place.Of(pat.Place), [.. pat.Tints.Select(Tinted)], [.. pat.Tints2.Select(Tinted)]);
        var layers = new List<Layer>();
        foreach (var l in s.Layers)
        {
            if (ChannelOf(catalog, l.Mask, 0) is not { } mask) continue;
            Stops? tint = l.Tint is { } t && l.Opacity > 0 ? StopsOf(t) with { Alpha = l.Opacity * (t >> 24) / 255f } : null;
            Stops? tint2 = l.Tint2 is { } t2 && t2 >> 24 != 0 && l.Opacity > 0 ? StopsOf(t2) with { Alpha = l.Opacity * (t2 >> 24) / 255f } : null;
            if ((tint?.Alpha ?? 0) <= 0 && l.RoughnessOpacity <= 0 && l.MetallicOpacity <= 0) continue;
            layers.Add(new Layer(mask, tint is { Alpha: > 0 } ? tint : null, tint2, l.Roughness, l.RoughnessOpacity, l.Metallic, l.MetallicOpacity, l.Invert, Place.Of(l.Place)));
        }
        return new Sub(s, StopsOf(s.Colour), s.Colour2 is { } c2 ? StopsOf(c2) : null, ChannelOf(catalog, s.MaterialMap, 1), ChannelOf(catalog, s.MaterialMap, 0),
            s.MetalFromMap ? ChannelOf(catalog, s.MaterialMap, 2) : null, ChannelOf(catalog, s.MaterialMap, 3), tile, pattern, [.. layers]);
    }

    private static Vector3 Evaluate(Sub sub, in Stops stops, bool second, float g, Vector2 uv, float foot)
    {
        var c = Gradient(stops, g) * stops.Alpha + new Vector3((1f - stops.Alpha) * g);
        if (sub.Pattern is { } pat)
        {
            var p = pat.Place.Apply(uv);
            var rgba = pat.Map.Sample(p.X, p.Y, foot * pat.Place.Reach);
            var tints = second && pat.Tints2[0] is not null ? pat.Tints2 : pat.Tints;
            Vector3 printed;
            if (tints[0] is { } t0)
            {
                float gp = Overlay(g, rgba.Y);
                printed = Vector3.Lerp(new Vector3(rgba.X, rgba.Y, rgba.Z), Gradient(t0, gp), t0.Alpha);
                if (tints[1] is { } t1) printed = Vector3.Lerp(printed, Gradient(t1, gp), Math.Clamp(t1.Alpha * rgba.X, 0f, 1f));
                if (tints[2] is { } t2) printed = Vector3.Lerp(printed, Gradient(t2, gp), Math.Clamp(t2.Alpha * rgba.Z, 0f, 1f));
            }
            else
                printed = new Vector3(Overlay(g, rgba.X), Overlay(g, rgba.Y), Overlay(g, rgba.Z));
            c = Vector3.Lerp(c, printed, Math.Clamp(pat.Opacity * rgba.W, 0f, 1f));
        }
        foreach (var l in sub.Layers)
        {
            if ((second ? l.Tint2 : l.Tint) is not { } tint) continue;
            c = Vector3.Lerp(c, Gradient(tint, g), Math.Clamp(l.At(uv, foot) * tint.Alpha, 0f, 1f));
        }
        return c;
    }

    private static Vector3 Albedo(Sub sub, GarmentFabric fabric, Vector2 uv, float foot, bool flat, bool gutter, Vector4? stages)
    {
        var spec = stages ?? Vector4.Zero;
        bool wantSecond = fabric.AlbedoVariation > 0 && spec.X > 0 && sub.Tint2 is not null;
        Vector3 c;
        Vector3? second = null;
        if (gutter)
        {
            c = sub.Tint.Middle;
            if (wantSecond) second = sub.Tint2!.Value.Middle;
        }
        else
        {
            var p = sub.Tile.Apply(uv);
            float g = sub.Grey is null ? 0.5f : flat ? sub.Grey.Mean : sub.Grey.Sample(p.X, p.Y, foot * sub.Tile.Reach);
            c = Evaluate(sub, sub.Tint, false, g, uv, foot);
            if (wantSecond) second = Evaluate(sub, sub.Tint2!.Value, true, g, uv, foot);
        }
        if (second is { } b)
            c = Vector3.Lerp(c, b, Math.Clamp(fabric.AlbedoVariation * spec.X, 0f, 1f));
        if (stages is null) return c;
        var s = sub.Source;
        if (s.CurvatureBlend != 0)
        {
            float g = Math.Clamp(spec.Y, 0f, 1f);
            float curve = 0.5f;
            if (s.CurvatureMultiplier != 0)
            {
                float k = MathF.Pow(2f * (g < 0.5f ? g : 1f - g), s.CurvatureMultiplier);
                curve = g < 0.5f ? 0.5f * k : 1f - 0.5f * k;
            }
            float lin = ToLinear(curve), pivot = Math.Clamp(ToLinear(fabric.CurvatureMidtone), 1e-4f, 1f - 1e-4f);
            c = new Vector3(
                c.X + (Pivoted(c.X, lin, pivot) - c.X) * s.CurvatureBlend,
                c.Y + (Pivoted(c.Y, lin, pivot) - c.Y) * s.CurvatureBlend,
                c.Z + (Pivoted(c.Z, lin, pivot) - c.Z) * s.CurvatureBlend);
        }
        if (s.AbrasionBlend != 0)
        {
            float delta = 2f * (spec.Z - fabric.AbrasionMidtone);
            var lit = Vector3.Clamp(c + new Vector3(delta), Vector3.Zero, Vector3.One);
            c += (lit - c) * s.AbrasionBlend;
        }
        return c;
    }

    private static (float Rough, float Metal) Surface(Sub sub, GarmentFabric fabric, Vector2 uv, float foot, bool gutter, float? spec2)
    {
        var s = sub.Source;
        var p = sub.Tile.Apply(uv);
        float tf = foot * sub.Tile.Reach;
        float r = sub.Rough is null ? 0.5f : gutter ? sub.Rough.Mean : sub.Rough.Sample(p.X, p.Y, tf);
        r = Math.Clamp(r * s.RoughnessMultiplier, 0f, 1f);
        float m = s.MetalFromMap && sub.Metal is { } metal ? gutter ? metal.Mean : metal.Sample(p.X, p.Y, tf) : s.Metallic;
        m = Math.Clamp(m, 0f, 1f);
        if (spec2 is { } g && s.RoughnessBlend > 0)
        {
            float pivot = Math.Clamp(fabric.RoughnessMidtone, 1e-4f, 1f - 1e-4f);
            r = Math.Clamp(r + (Pivoted(r, Math.Clamp(g, 0f, 1f), pivot) - r) * s.RoughnessBlend, 0f, 1f);
        }
        if (gutter) return (r, m);
        foreach (var l in sub.Layers)
        {
            if (l.RoughnessWeight <= 0 && l.MetallicWeight <= 0) continue;
            float mask = l.At(uv, foot);
            if (l.RoughnessWeight > 0) r = Math.Clamp(r + (l.Roughness - r) * Math.Clamp(mask * l.RoughnessWeight, 0f, 1f), 0f, 1f);
            if (l.MetallicWeight > 0) m = Math.Clamp(m + (l.Metallic - m) * Math.Clamp(mask * l.MetallicWeight, 0f, 1f), 0f, 1f);
        }
        return (r, m);
    }

    private static Vector4 Bilinear(DecodedTexture t, float u, float v)
    {
        int w = (int)t.Width, h = (int)t.Height;
        float x = Math.Clamp(u * w - 0.5f, 0f, w - 1), y = Math.Clamp(v * h - 0.5f, 0f, h - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
        float fx = x - x0, fy = y - y0;
        Vector4 At(int px, int py)
        {
            int o = 4 * (py * w + px);
            return new Vector4(t.Rgba[o], t.Rgba[o + 1], t.Rgba[o + 2], t.Rgba[o + 3]);
        }
        return Vector4.Lerp(Vector4.Lerp(At(x0, y0), At(x1, y0), fx), Vector4.Lerp(At(x0, y1), At(x1, y1), fx), fy) / 255f;
    }

    private static float HardAlpha(float alpha, float hard)
    {
        float a = Math.Clamp(alpha, 0f, 1f), h = Math.Clamp(hard, 0f, 1f);
        if (h <= 0) return a;
        float e = MathF.Max(1f - h, 1e-4f);
        float lo = Math.Clamp(0.5f - e, 0f, 1f), hi = Math.Clamp(0.5f + e, 0f, 1f);
        return a + (Math.Clamp((a - lo) / (hi - lo), 0f, 1f) - a) * h;
    }

    private static bool Fits(DecodedTexture? t) => t is { Width: > 0, Height: > 0 } x && x.Rgba.Length >= 4L * x.Width * x.Height;

    private delegate void Texel(int k, float b1, float b2);

    private static void Raster(Vector2 a, Vector2 b, Vector2 c, int w, int h, Texel paint)
    {
        var p0 = new Vector2(a.X * w, a.Y * h);
        var p1 = new Vector2(b.X * w, b.Y * h);
        var p2 = new Vector2(c.X * w, c.Y * h);
        float area = (p1.X - p0.X) * (p2.Y - p0.Y) - (p2.X - p0.X) * (p1.Y - p0.Y);
        if (!float.IsFinite(area) || MathF.Abs(area) < 1e-6f) return;
        int x0 = (int)MathF.Floor(MathF.Min(p0.X, MathF.Min(p1.X, p2.X))), x1 = (int)MathF.Ceiling(MathF.Max(p0.X, MathF.Max(p1.X, p2.X)));
        int y0 = (int)MathF.Floor(MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y))), y1 = (int)MathF.Ceiling(MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y)));
        if (x1 - x0 > w || y1 - y0 > h) return;
        float slack = 0.5f / MathF.Max(MathF.Sqrt(MathF.Abs(area)), 1f);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float qx = x + 0.5f, qy = y + 0.5f;
                float b1 = ((qx - p0.X) * (p2.Y - p0.Y) - (p2.X - p0.X) * (qy - p0.Y)) / area;
                float b2 = ((p1.X - p0.X) * (qy - p0.Y) - (qx - p0.X) * (p1.Y - p0.Y)) / area;
                if (b1 < -slack || b2 < -slack || b1 + b2 > 1f + slack) continue;
                paint(Wrap(y, h) * w + Wrap(x, w), b1, b2);
            }
    }

    private static List<Vec2>? UvSet(DecodedMesh m, int set) => m.Uvs.Count > set && m.Uvs[set].Uv.Count == m.Positions.Count ? m.Uvs[set].Uv : null;

    private static Vector2 V(Vec2 v) => new(v.U, v.V);

    public static GarmentBaked? Bake(TextureCatalog catalog, GarmentFabric fabric, IReadOnlyList<GarmentPart> parts, DecodedTexture? spec, DecodedTexture? shade, DecodedTexture? spec2, DecodedTexture? ids,
        PedStitches? stitches, DecodedTexture? normal, ulong key)
    {
        if (!Fits(spec)) spec = null;
        if (!Fits(shade)) shade = null;
        if (!Fits(spec2)) spec2 = null;
        if (!Fits(ids)) ids = null;
        if (spec is null && shade is null) return null;
        var source = spec ?? shade!.Value;
        int up = Math.Max(1, Target / (int)Math.Max(source.Width, source.Height));
        int w = (int)source.Width * up, h = (int)source.Height * up, n = w * h;
        var uv = new Vector2[n];
        var foot = new float[n];
        var sub = new byte[n];
        var owner = new short[n];
        Array.Fill(sub, Empty);
        for (int pi = 0; pi < parts.Count && pi < short.MaxValue; pi++)
        {
            var m = parts[pi].Mesh;
            if (UvSet(m, 0) is not { } uv0 || UvSet(m, 1) is not { } uv1) continue;
            var colors = m.Colors is { } cs && cs.Length == 4 * m.Positions.Count ? cs : null;
            short part = (short)pi;
            for (int t = 0; t + 2 < m.Indices.Count; t += 3)
            {
                int i0 = (int)m.Indices[t], i1 = (int)m.Indices[t + 1], i2 = (int)m.Indices[t + 2];
                if (i0 >= uv0.Count || i1 >= uv0.Count || i2 >= uv0.Count) continue;
                Vector2 a = V(uv0[i0]), b = V(uv0[i1]), c = V(uv0[i2]);
                Vector2 ta = V(uv1[i0]), tb = V(uv1[i1]), tc = V(uv1[i2]);
                byte s = colors is null ? (byte)0 : (byte)((colors[4 * i0 + 1] >> 2) & 7);
                float area = ((b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y)) * w * h;
                if (!float.IsFinite(area) || MathF.Abs(area) < 1e-6f) continue;
                float px1 = (b.X - a.X) * w, py1 = (b.Y - a.Y) * h, px2 = (c.X - a.X) * w, py2 = (c.Y - a.Y) * h;
                Vector2 dA = tb - ta, dB = tc - ta;
                var dx = (dA * py2 - dB * py1) / area;
                var dy = (dB * px1 - dA * px2) / area;
                float f = MathF.Max(dx.Length(), dy.Length());
                Raster(a, b, c, w, h, (k, b1, b2) =>
                {
                    uv[k] = ta + dA * b1 + dB * b2;
                    foot[k] = f;
                    sub[k] = s;
                    owner[k] = part;
                });
            }
        }
        if (Array.TrueForAll(sub, s => s == Empty)) return null;
        var filled = (byte[])sub.Clone();
        for (int pass = 0; pass < Grow; pass++)
        {
            var prev = (byte[])filled.Clone();
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int k = y * w + x;
                    if (prev[k] != Empty) continue;
                    foreach (var (ox, oy) in Neighbours)
                    {
                        int j = Wrap(y + oy, h) * w + Wrap(x + ox, w);
                        if (prev[j] == Empty) continue;
                        (uv[k], foot[k], filled[k], owner[k]) = (uv[j], foot[j], prev[j], owner[j]);
                        break;
                    }
                }
            });
        }
        var subs = fabric.Subs.Select(s => Prepare(catalog, s)).ToArray();
        int SubAt(int k)
        {
            if (ids is { } id)
            {
                int x = k % w, y = k / w;
                int ix = (int)((long)x * id.Width / w), iy = (int)((long)y * id.Height / h);
                return Math.Clamp((id.Rgba[4 * (iy * (int)id.Width + ix)] * 63 + 127) / 255, 0, 7);
            }
            return filled[k] == Empty ? 0 : filled[k];
        }
        Sub? SubOf(int s) => s < subs.Length && subs[s] is { } own ? own : subs.FirstOrDefault(x => x is not null);
        bool detail = parts.All(p => p.Kind == GarmentKind.Opaque);
        int main = -1;
        if (detail)
        {
            var count = new int[ClothingLibrary.SubMaterials];
            for (int k = 0; k < n; k++)
                if (filled[k] != Empty) count[SubAt(k)]++;
            for (int s = 0; s < count.Length; s++)
                if (count[s] > 0 && s < subs.Length && subs[s]?.Grey is not null && (main < 0 || count[s] > count[main])) main = s;
        }
        var colour = new byte[4 * n];
        var surface = new byte[4 * n];
        Parallel.For(0, h, y =>
        {
            float v = (y + 0.5f) / h;
            for (int x = 0; x < w; x++)
            {
                int k = y * w + x, o = 4 * k;
                int s = SubAt(k);
                bool gutter = filled[k] == Empty, flat = s == main;
                var part = parts[owner[k]];
                float u = (x + 0.5f) / w;
                var sp = spec is { } st ? Bilinear(st, u, v) : new Vector4(0f, 0.5f, 0.5f, 1f);
                float? g2 = spec2 is { } s2 ? Bilinear(s2, u, v).Y : null;
                Vector3 c;
                if (SubOf(s) is { } rec)
                {
                    c = Albedo(rec, fabric, uv[k], foot[k], flat, gutter, spec is null ? null : sp);
                    var (rough, metal) = Surface(rec, fabric, uv[k], foot[k], gutter, g2);
                    surface[o] = 255;
                    surface[o + 1] = (byte)(rough * 255 + 0.5f);
                    surface[o + 2] = (byte)(metal * 255 + 0.5f);
                    surface[o + 3] = 255;
                }
                else
                {
                    c = new Vector3(0.5f);
                    surface[o] = 255;
                    surface[o + 1] = 255;
                    surface[o + 3] = 255;
                }
                float gain = spec is null ? shade!.Value.Rgba[4 * ((y / up) * (int)shade.Value.Width + x / up) + 1] / 125f : 1f;
                colour[o] = (byte)Math.Min(255f, ToSrgb(c.X) * gain * 255 + 0.5f);
                colour[o + 1] = (byte)Math.Min(255f, ToSrgb(c.Y) * gain * 255 + 0.5f);
                colour[o + 2] = (byte)Math.Min(255f, ToSrgb(c.Z) * gain * 255 + 0.5f);
                float cover = 1f;
                if (part.Kind != GarmentKind.Opaque && !gutter && s < subs.Length && subs[s] is { Cover: { } cv } cs)
                {
                    var tp = cs.Tile.Apply(uv[k]);
                    cover = cv.Sample(tp.X, tp.Y, foot[k] * cs.Tile.Reach);
                }
                float alpha = part.Kind switch
                {
                    GarmentKind.Cutout => HardAlpha(MathF.Min(sp.W, cover), part.HardAlpha),
                    GarmentKind.Glass => Math.Clamp(sp.W * cover, 0f, 1f),
                    _ => main < 0 || flat && !gutter ? 1f : 0f,
                };
                colour[o + 3] = (byte)(alpha * 255 + 0.5f);
            }
        });
        DecodedTexture? stitchedNormal = null;
        if (stitches is not null && fabric.StitchBlend > 0)
            stitchedNormal = Stitch(parts, stitches, fabric, w, h, colour, surface, normal, key);
        var colourTexture = new DecodedTexture { Rgba = colour, Width = (uint)w, Height = (uint)h, Mip = 0, Key = key };
        var surfaceTexture = new DecodedTexture { Rgba = surface, Width = (uint)w, Height = (uint)h, Mip = 0, Key = key ^ 0x4d52_0000_0000_0000UL };
        var weave = main >= 0 && subs[main] is { } ms ? new Vector4(ms.Source.Scale, ms.Source.Rotation, ms.Grey!.Mean, 1f) : Vector4.Zero;
        return new GarmentBaked(colourTexture, surfaceTexture, stitchedNormal, main >= 0 ? subs[main]!.Source.MaterialMap : 0, weave);
    }

    private static DecodedTexture? Stitch(IReadOnlyList<GarmentPart> parts, PedStitches atlas, GarmentFabric fabric, int w, int h, byte[] colour, byte[] surface, DecodedTexture? normal, ulong key)
    {
        int n = w * h;
        var at = new Vector2[n];
        Array.Fill(at, new Vector2(float.NaN));
        bool any = false;
        static float Edge(Vector2 a, Vector2 b, Vector2 c) => MathF.Max(Vector2.Distance(a, b), MathF.Max(Vector2.Distance(b, c), Vector2.Distance(c, a)));
        foreach (var part in parts)
        {
            var m = part.Mesh;
            if (UvSet(m, 0) is not { } uv0 || UvSet(m, 2) is not { } uv2) continue;
            for (int t = 0; t + 2 < m.Indices.Count; t += 3)
            {
                int i0 = (int)m.Indices[t], i1 = (int)m.Indices[t + 1], i2 = (int)m.Indices[t + 2];
                if (i0 >= uv0.Count || i1 >= uv0.Count || i2 >= uv0.Count) continue;
                Vector2 a = V(uv0[i0]), b = V(uv0[i1]), c = V(uv0[i2]);
                Vector2 sa = V(uv2[i0]), sb = V(uv2[i1]), sc = V(uv2[i2]);
                var lo = Vector2.Min(sa, Vector2.Min(sb, sc));
                var hi = Vector2.Max(sa, Vector2.Max(sb, sc));
                var span = hi - lo;
                if (!float.IsFinite(span.X) || !float.IsFinite(span.Y) || span.X < 1e-4f && span.Y < 1e-4f) continue;
                float e0 = Edge(a, b, c), e2 = Edge(sa, sb, sc);
                if (!float.IsFinite(e0) || !float.IsFinite(e2) || e2 < 0.5f * e0) continue;
                Vector2 dA = sb - sa, dB = sc - sa;
                Raster(a, b, c, w, h, (k, b1, b2) =>
                {
                    at[k] = sa + dA * b1 + dB * b2;
                    any = true;
                });
            }
        }
        if (!any) return null;
        var tints = fabric.StitchTints.Select(Tinted).ToArray();
        float blend = fabric.StitchBlend;
        int painted = 0;
        Parallel.For(0, h, y =>
        {
            int local = 0;
            for (int x = 0; x < w; x++)
            {
                int k = y * w + x, o = 4 * k;
                var p = at[k];
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y)) continue;
                var d = PedStitches.Sample(atlas.Colour, p.X, p.Y);
                float weight = Math.Clamp(blend * d.W, 0f, 1f);
                if (weight <= 1e-4f) continue;
                local++;
                if (tints[0] is { } t0)
                {
                    float g = Math.Clamp(d.Y, 0f, 1f);
                    var thread = Vector3.Lerp(new Vector3(ToLinear(g)), Gradient(t0, g), t0.Alpha);
                    if (tints[1] is { } t1) thread = Vector3.Lerp(thread, Gradient(t1, g), Math.Clamp(t1.Alpha * d.X, 0f, 1f));
                    if (tints[2] is { } t2) thread = Vector3.Lerp(thread, Gradient(t2, g), Math.Clamp(t2.Alpha * d.Z, 0f, 1f));
                    for (int c = 0; c < 3; c++)
                    {
                        float baseColour = ToLinear(colour[o + c] / 255f);
                        float mixed = baseColour + ((c == 0 ? thread.X : c == 1 ? thread.Y : thread.Z) - baseColour) * weight;
                        colour[o + c] = (byte)(ToSrgb(mixed) * 255 + 0.5f);
                    }
                }
                var ma = PedStitches.Sample(atlas.Surface, p.X, p.Y);
                float rough = surface[o + 1] / 255f, metal = surface[o + 2] / 255f;
                surface[o + 1] = (byte)(Math.Clamp(rough + (ma.Y - rough) * weight, 0f, 1f) * 255 + 0.5f);
                surface[o + 2] = (byte)(Math.Clamp(metal + (ma.X - metal) * weight, 0f, 1f) * 255 + 0.5f);
            }
            Interlocked.Add(ref painted, local);
        });
        if (painted == 0) return null;
        int nw, nh;
        byte[] np;
        if (normal is { } nm && Fits(nm))
        {
            (nw, nh) = ((int)nm.Width, (int)nm.Height);
            np = nm.Rgba[..(4 * nw * nh)];
        }
        else
        {
            (nw, nh) = (Math.Min(w, 1024), Math.Min(h, 1024));
            np = new byte[4 * nw * nh];
            for (int i = 0; i < nw * nh; i++)
                (np[4 * i], np[4 * i + 1], np[4 * i + 2], np[4 * i + 3]) = ((byte)128, (byte)128, (byte)255, (byte)255);
        }
        Parallel.For(0, nh, y =>
        {
            int sy = Math.Clamp((int)((y + 0.5f) / nh * h), 0, h - 1);
            for (int x = 0; x < nw; x++)
            {
                int sx = Math.Clamp((int)((x + 0.5f) / nw * w), 0, w - 1);
                var p = at[sy * w + sx];
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y)) continue;
                float weight = Math.Clamp(blend * PedStitches.Sample(atlas.Colour, p.X, p.Y).W, 0f, 1f);
                if (weight <= 1e-4f) continue;
                var sn = PedStitches.Sample(atlas.Normal, p.X, p.Y);
                int o = 4 * (y * nw + x);
                float bx = np[o] / 255f * 2f - 1f, by = np[o + 1] / 255f * 2f - 1f;
                var baseNormal = new Vector3(bx, by, MathF.Sqrt(MathF.Max(1f - bx * bx - by * by, 0f)) + 1f);
                float dx = (sn.X * 2f - 1f) * weight, dy = (sn.Y * 2f - 1f) * weight;
                var detail = new Vector3(-dx, -dy, MathF.Sqrt(MathF.Max(1f - dx * dx - dy * dy, 0f)));
                var r = Vector3.Normalize(baseNormal * Vector3.Dot(baseNormal, detail) / baseNormal.Z - detail);
                np[o] = (byte)(Math.Clamp(r.X * 0.5f + 0.5f, 0f, 1f) * 255 + 0.5f);
                np[o + 1] = (byte)(Math.Clamp(r.Y * 0.5f + 0.5f, 0f, 1f) * 255 + 0.5f);
                np[o + 2] = (byte)(Math.Clamp(r.Z * 0.5f + 0.5f, 0f, 1f) * 255 + 0.5f);
                np[o + 3] = 255;
            }
        });
        return new DecodedTexture { Rgba = np, Width = (uint)nw, Height = (uint)nh, Mip = 0, Key = key ^ 0x4e52_0000_0000_0000UL };
    }
}
