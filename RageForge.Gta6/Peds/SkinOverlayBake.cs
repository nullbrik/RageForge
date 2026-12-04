/* RAGEFORGE - Skin Overlay Bake */

using System.Numerics;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Peds;

public static class SkinOverlayBake
{
    private const int OverlaySet = 2;

    public static DecodedTexture? Bake(DecodedTexture albedo, IReadOnlyList<DecodedMesh> meshes, IReadOnlyList<OverlayLayer> layers, Vector3 chromophore, SkinAlbedoLut? lut, Func<ulong, DecodedTexture?> load) =>
        Bake(albedo, null, meshes, layers, chromophore, lut, load).Albedo;

    public static (DecodedTexture? Albedo, DecodedTexture? Normal) Bake(DecodedTexture albedo, DecodedTexture? normal, IReadOnlyList<DecodedMesh> meshes, IReadOnlyList<OverlayLayer> layers, Vector3 chromophore, SkinAlbedoLut? lut, Func<ulong, DecodedTexture?> load)
    {
        int w = (int)albedo.Width, h = (int)albedo.Height;
        if (layers.Count == 0 || w == 0 || h == 0 || albedo.Rgba.Length < 4 * w * h) return (null, null);
        var map = UvRaster.Build(w, h, meshes
            .Where(m => m.Uvs.Count > OverlaySet && m.Uvs[0].Uv.Count == m.Positions.Count && m.Uvs[OverlaySet].Uv.Count == m.Positions.Count)
            .Select(m => ((IReadOnlyList<Vec2>)m.Uvs[0].Uv, (IReadOnlyList<Vec2>)m.Uvs[OverlaySet].Uv, (IReadOnlyList<uint>)m.Indices)));
        if (map is null) return (null, null);
        var textures = new Dictionary<ulong, DecodedTexture?>();
        DecodedTexture? Texture(ulong hash)
        {
            if (hash == 0) return null;
            if (!textures.TryGetValue(hash, out var t)) textures[hash] = t = load(hash);
            return t;
        }
        foreach (var l in layers)
        {
            Texture(l.Mask);
            Texture(l.Tile);
            Texture(l.Normal);
        }
        var linear = new float[3 * w * h];
        for (int o = 0; o < w * h; o++)
            for (int c = 0; c < 3; c++)
                linear[3 * o + c] = UvRaster.ToLinear(albedo.Rgba[4 * o + c] / 255f);
        var dirty = new bool[w * h];

        var chromo = layers.Where(l => l.Mode is 4 or 5 && l.Opacity > 0 && (l.Mask == 0 || textures[l.Mask] is not null)).ToArray();
        if (chromo.Length > 0 && lut is not null)
        {
            var baseColour = lut.Of(chromophore);
            Parallel.For(0, h, y =>
            {
                Span<float> s = stackalloc float[4];
                for (int x = 0; x < w; x++)
                {
                    int o = y * w + x;
                    if (!map.Set[o]) continue;
                    float u = map.U[o], v = map.V[o];
                    var current = chromophore;
                    bool any = false;
                    foreach (var l in chromo)
                    {
                        float m = MaskAt(l, Texture(l.Mask), u, v, s);
                        if (m <= 1e-4f) continue;
                        float weight;
                        if (l.Mode == 5)
                        {
                            float raw = 1f;
                            if (Texture(l.Tile) is { } tile)
                            {
                                var tuv = TileUv(l, u, v);
                                UvRaster.Sample(tile, tuv.X, tuv.Y, true, s);
                                raw = Math.Clamp(s[0], 0f, 1f);
                            }
                            weight = Math.Clamp(l.Opacity * m * Shape(l, m, Math.Clamp(raw * l.TileScale, 0f, 1f), true), 0f, 1f);
                        }
                        else
                        {
                            weight = Math.Clamp(l.Opacity * l.LayerOpacity * m, 0f, 1f);
                        }
                        if (weight <= 1e-4f) continue;
                        current = Vector3.Clamp(current + l.Shift * weight, Vector3.Zero, Vector3.One);
                        any = true;
                    }
                    if (!any) continue;
                    var shifted = lut.Of(current);
                    linear[3 * o] *= Ratio(shifted.X, baseColour.X);
                    linear[3 * o + 1] *= Ratio(shifted.Y, baseColour.Y);
                    linear[3 * o + 2] *= Ratio(shifted.Z, baseColour.Z);
                    dirty[o] = true;
                }
            });
        }

        foreach (var l in layers.Where(l => l.Mode is 2 or 3 or 6 or 8 && l.Opacity > 0))
        {
            var mask = Texture(l.Mask);
            if (l.Mask != 0 && mask is null) continue;
            var tile = Texture(l.Tile);
            if (l.Tile != 0 && tile is null && l.Mode is 6 or 8) continue;
            var stops = l.Gradient ? l.Inks.Select(i => Stops(i, l.DarkRange, l.BrightRange)).ToArray() : null;
            float tr = (l.Tint & 0xff) / 255f, tg = ((l.Tint >> 8) & 0xff) / 255f, tb = ((l.Tint >> 16) & 0xff) / 255f, ta = (l.Tint >> 24) / 255f;
            var tint = new Vector3(UvRaster.ToLinear(tr), UvRaster.ToLinear(tg), UvRaster.ToLinear(tb));
            bool tinted = ta > 0 && (tr > 0 || tg > 0 || tb > 0);
            float amount = Math.Clamp(l.TintAmount, 0f, 1f);
            Parallel.For(0, h, y =>
            {
                Span<float> s = stackalloc float[4];
                Span<float> ts = stackalloc float[4];
                for (int x = 0; x < w; x++)
                {
                    int o = y * w + x;
                    if (!map.Set[o]) continue;
                    float u = map.U[o], v = map.V[o];
                    float m = MaskAt(l, mask, u, v, s);
                    if (m <= 1e-4f) continue;
                    if (tile is { } t)
                    {
                        var tuv = TileUv(l, u, v);
                        UvRaster.Sample(t, tuv.X, tuv.Y, true, ts);
                    }
                    else
                    {
                        ts.Fill(1f);
                    }
                    var albedoNow = new Vector3(linear[3 * o], linear[3 * o + 1], linear[3 * o + 2]);
                    Vector3 target;
                    float weight;
                    switch (l.Mode)
                    {
                        case 2 or 3:
                            weight = Math.Clamp(l.Opacity * l.LayerOpacity * m * Math.Clamp(ts[0] * l.TileScale, 0f, 1f) * ta, 0f, 1f);
                            target = tint * (Vector3.One + (albedoNow - Vector3.One) * amount);
                            break;
                        case 6:
                            weight = Math.Clamp(l.Opacity * m * Shape(l, m, Math.Clamp(ts[3] * l.TileScale, 0f, 1f), false), 0f, 1f);
                            target = Ink(stops, ts) * (Vector3.One + (albedoNow - Vector3.One) * amount);
                            break;
                        default:
                            weight = Math.Clamp(l.Opacity * m * Math.Clamp(ts[0] * l.TileScale, 0f, 1f), 0f, 1f);
                            target = tinted ? tint : new Vector3(ts[0] * ts[0], ts[1] * ts[1], ts[2] * ts[2]);
                            break;
                    }
                    if (weight <= 1e-4f) continue;
                    var result = albedoNow + (target - albedoNow) * weight;
                    linear[3 * o] = result.X;
                    linear[3 * o + 1] = result.Y;
                    linear[3 * o + 2] = result.Z;
                    dirty[o] = true;
                }
            });
        }

        var bumped = normal is { } nt ? Bump(nt, map, w, h, layers.Where(l => l.Mode is 1 or 2 or 5 or 6 or 8 && l.Normal != 0 && MathF.Abs(l.NormalStrength) > 1e-4f && l.Opacity > 0).ToArray(), Texture) : null;
        ulong print = Fingerprint(layers, chromophore);
        var bumpedTexture = bumped is null ? (DecodedTexture?)null
            : new DecodedTexture { Rgba = bumped, Width = normal!.Value.Width, Height = normal.Value.Height, Mip = normal.Value.Mip, Key = normal.Value.Key ^ 0x534b_4e4d_0000_0000UL ^ print };
        if (Array.IndexOf(dirty, true) < 0) return (null, bumpedTexture);
        var rgba = (byte[])albedo.Rgba.Clone();
        for (int o = 0; o < w * h; o++)
            if (dirty[o])
                for (int c = 0; c < 3; c++)
                    rgba[4 * o + c] = (byte)(UvRaster.ToSrgb(linear[3 * o + c]) * 255f + 0.5f);
        return (new DecodedTexture { Rgba = rgba, Width = albedo.Width, Height = albedo.Height, Mip = albedo.Mip, Key = albedo.Key ^ 0x534b_4f56_0000_0000UL ^ print }, bumpedTexture);
    }

    private static byte[]? Bump(DecodedTexture normal, UvRaster map, int w, int h, OverlayLayer[] layers, Func<ulong, DecodedTexture?> texture)
    {
        int nw = (int)normal.Width, nh = (int)normal.Height;
        if (layers.Length == 0 || nw == 0 || nh == 0 || normal.Rgba.Length < 4 * nw * nh) return null;
        var rgba = (byte[])normal.Rgba.Clone();
        int changed = 0;
        Parallel.For(0, nh, y =>
        {
            Span<float> s = stackalloc float[4];
            int sy = Math.Min((int)((long)y * h / nh), h - 1);
            for (int x = 0; x < nw; x++)
            {
                int sx = Math.Min((int)((long)x * w / nw), w - 1);
                int si = sy * w + sx;
                if (!map.Set[si]) continue;
                float u = map.U[si], v = map.V[si];
                float dx = 0, dy = 0;
                foreach (var l in layers)
                {
                    if (texture(l.Normal) is not { } tile) continue;
                    float raw = 1f;
                    if (l.Mask != 0)
                    {
                        if (texture(l.Mask) is not { } mask) continue;
                        UvRaster.Sample(mask, u, v, false, s);
                        raw = Math.Clamp(s[0], 0f, 1f);
                    }
                    float m = Math.Clamp(raw * l.MaskScale, 0f, 1f);
                    if (m <= 1e-4f) continue;
                    float weight = Math.Clamp(l.Opacity * m, 0f, 1f);
                    if (weight <= 1e-4f) continue;
                    var tuv = TileUv(l, u, v);
                    UvRaster.Sample(tile, tuv.X, tuv.Y, true, s);
                    float lx = (s[0] * 2 - 1) * l.NormalStrength * weight, ly = (s[1] * 2 - 1) * l.NormalStrength * weight;
                    if (l.Scale.X < 0) lx = -lx;
                    if (l.Scale.Y < 0) ly = -ly;
                    float angle = l.Rotation * MathF.PI / 180f, sin = MathF.Sin(angle), cos = MathF.Cos(angle);
                    dx += cos * lx - sin * ly;
                    dy += sin * lx + cos * ly;
                }
                if (MathF.Abs(dx) <= 1e-5f && MathF.Abs(dy) <= 1e-5f) continue;
                int o = 4 * (y * nw + x);
                float bx = rgba[o] / 255f * 2 - 1, by = rgba[o + 1] / 255f * 2 - 1;
                float bz = rgba[o + 2] == 0 ? MathF.Sqrt(MathF.Max(1 - bx * bx - by * by, 0)) : MathF.Max(rgba[o + 2] / 255f * 2 - 1, 0);
                float nx = bx + dx, ny = by + dy, len = MathF.Max(MathF.Sqrt(nx * nx + ny * ny + bz * bz), 1e-5f);
                rgba[o] = (byte)(Math.Clamp(nx / len * 0.5f + 0.5f, 0f, 1f) * 255f + 0.5f);
                rgba[o + 1] = (byte)(Math.Clamp(ny / len * 0.5f + 0.5f, 0f, 1f) * 255f + 0.5f);
                rgba[o + 2] = (byte)(Math.Clamp(bz / len * 0.5f + 0.5f, 0f, 1f) * 255f + 0.5f);
                Volatile.Write(ref changed, 1);
            }
        });
        return changed != 0 ? rgba : null;
    }

    private static float Ratio(float shifted, float baseline) => baseline > 1e-5f ? Math.Clamp(shifted / baseline, 0f, 4f) : 1f;

    private static float MaskAt(OverlayLayer l, DecodedTexture? mask, float u, float v, Span<float> s)
    {
        float raw = 1f;
        if (mask is { } t)
        {
            UvRaster.Sample(t, u, v, false, s);
            raw = Math.Clamp(s[0], 0f, 1f);
        }
        return Math.Clamp(raw * l.MaskScale, 0f, 1f);
    }

    private static Vector2 TileUv(OverlayLayer l, float u, float v)
    {
        float angle = l.Rotation * MathF.PI / 180f;
        float sin = MathF.Sin(angle), cos = MathF.Cos(angle);
        return new Vector2((cos * u - sin * v) * l.Scale.X + l.Offset.X, (sin * u + cos * v) * l.Scale.Y + l.Offset.Y);
    }

    private static float Shape(OverlayLayer l, float m, float t, bool layerOpacity)
    {
        if (MathF.Abs(l.Bias) > 1e-4f || MathF.Abs(l.Exponent - 1) > 1e-4f)
        {
            float denom = Math.Clamp(1 - (MathF.Pow(m, MathF.Max(l.Exponent, 0.01f)) + l.Bias), 0f, 1f);
            return denom > 1e-4f ? Math.Clamp(t / denom, 0f, 1f) : t;
        }
        if (layerOpacity && l.LayerOpacity > 1e-4f && l.LayerOpacity < 0.999f) return Math.Clamp(t / l.LayerOpacity, 0f, 1f);
        return t;
    }

    private static Vector3 Hue(float h)
    {
        float Channel(float offset)
        {
            float f = h + offset;
            f -= MathF.Floor(f);
            return Math.Clamp(MathF.Abs(f * 6 - 3), 1f, 2f) - 1;
        }
        return new Vector3(Channel(0), Channel(2f / 3f), Channel(1f / 3f));
    }

    private static Vector4[]? Stops(uint ink, float dark, float bright)
    {
        if (ink >> 24 == 0) return null;
        float h = (ink & 0xff) / 255f, s = ((ink >> 8) & 0xff) / 255f, v = ((ink >> 16) & 0xff) / 255f, a = (ink >> 24) / 255f;
        var ramp = Hue(h);
        float dr = dark > 0 ? dark : 0.10f, br = bright > 0 ? bright : 0.55f;
        Vector4 Stop(float value, float saturation, float alpha)
        {
            float C(float r) => UvRaster.ToLinear(Math.Clamp(value * (1 + (r - 1) * saturation), 0f, 1f));
            return new Vector4(C(ramp.X), C(ramp.Y), C(ramp.Z), alpha);
        }
        return [Stop(dr * v, s, 1), Stop(v, s, a), Stop(1 - br + br * v, br * s, 1)];
    }

    private static Vector3 Gradient(Vector4[] stops, float g)
    {
        var (a, b, t) = g < 0.5f ? (stops[0], stops[1], Math.Clamp(g * 2, 0f, 1f)) : (stops[1], stops[2], Math.Clamp((g - 0.5f) * 2, 0f, 1f));
        var c = Vector4.Lerp(a, b, t);
        return new Vector3(c.X, c.Y, c.Z);
    }

    private static Vector3 Ink(Vector4[]?[]? stops, ReadOnlySpan<float> ts)
    {
        var plain = new Vector3(ts[0] * ts[0], ts[1] * ts[1], ts[2] * ts[2]);
        if (stops is null) return plain;
        var c = stops[0] is { } first ? Gradient(first, ts[1]) * first[1].W : stops[1] is not null || stops[2] is not null ? Vector3.Zero : plain;
        foreach (var (s, channel) in new[] { (stops[1], ts[0]), (stops[2], ts[2]) })
        {
            if (s is null) continue;
            float iw = Math.Clamp(s[1].W * channel, 0f, 1f);
            c = Gradient(s, ts[1]) * iw + c * (1 - iw);
        }
        return c;
    }

    private static ulong Fingerprint(IReadOnlyList<OverlayLayer> layers, Vector3 chromophore)
    {
        ulong hash = 0xcbf2_9ce4_8422_2325UL;
        void Mix(ulong x) => hash = (hash ^ x) * 0x0100_0000_01b3UL;
        Mix(BitConverter.SingleToUInt32Bits(chromophore.X + 3 * chromophore.Y + 7 * chromophore.Z));
        foreach (var l in layers)
        {
            Mix(l.Mask);
            Mix(l.Tile);
            Mix(l.Normal);
            Mix(BitConverter.SingleToUInt32Bits(l.Opacity));
            Mix(l.Mode);
        }
        return hash & 0x0000_ffff_ffff_ffffUL;
    }
}
