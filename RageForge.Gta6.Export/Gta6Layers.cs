/* RAGEFORGE - GTA VI Layered Materials */

using System.Numerics;
using System.Text.Json;
using RageForge.Core.Hashing;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Export;

public sealed record LayerOverlay(DecodedTexture Texture, Vector2[] Uv, float[] Alpha, ulong Key, bool KeepTextureAlpha);

public sealed record LayerPlan(string Family, DecodedTexture Base, Vector2[] BaseUv, ulong BaseKey, IReadOnlyList<LayerOverlay> Overlays, string Extras);

public static class Gta6Layers
{
    public static readonly uint Layer0Colour = Joaat.Hash("lyr0diffusetex");
    public static readonly uint Layer1Colour = Joaat.Hash("lyr1diffusetex");
    public static readonly uint BlendMask = Joaat.Hash("controltexturetex");
    public static readonly uint Lookup = Joaat.Hash("lookuptexture");
    public static readonly uint[] GroundColour = [.. Enumerable.Range(0, 4).Select(k => Joaat.Hash($"diffusetexture_layer{k}"))];

    public const uint BlendSoftness = 0xcbc6_c5b3;
    public const uint BlendIntensity = 0xba3b_95db;
    public const uint BlendOffset = 0x2926_5d05;
    public const uint MaskWeights = 0x59eb_15c5;
    public const uint MaskInvert = 0xf208_e5ee;
    public const uint MaskUvPair = 0xf500_70cc;
    public const uint Layer2Alpha = 0xd6de_9e14;
    public const uint FirstUvScaleBias = 0x4344_d2cc;
    public const uint SecondUvScaleBias = 0x9eca_aa1e;
    public const uint LayerUvSet = 0x724b_ed95;
    public const uint LookupUvSet = 0xf354_f896;
    public const float GroundTiling = 128f;

    public static Vector2[]? UvOfSlot(DecodedMesh m, uint slot) =>
        m.Uvs.FirstOrDefault(u => u.Slot == slot).Uv is { } uv && uv.Count == m.Positions.Count ? [.. uv.Select(t => new Vector2(t.U, t.V))] : null;

    public static Vector2[]? UvSet(DecodedMesh m, int set) => set switch
    {
        0 => UvOfSlot(m, 3) ?? (m.Uvs.Count > 0 && m.Uvs[0].Uv.Count == m.Positions.Count ? [.. m.Uvs[0].Uv.Select(t => new Vector2(t.U, t.V))] : null),
        1 => UvOfSlot(m, 4),
        2 => UvOfSlot(m, 14),
        _ => null,
    };

    public static Vector4 Sample(DecodedTexture t, Vector2 uv)
    {
        int w = (int)t.Width, h = (int)t.Height;
        if (w <= 0 || h <= 0 || t.Rgba.Length < 4 * w * h) return Vector4.Zero;
        float x = (uv.X - MathF.Floor(uv.X)) * w - 0.5f, y = (uv.Y - MathF.Floor(uv.Y)) * h - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        Vector4 Texel(int px, int py)
        {
            px = ((px % w) + w) % w;
            py = ((py % h) + h) % h;
            int o = 4 * (py * w + px);
            return new Vector4(t.Rgba[o], t.Rgba[o + 1], t.Rgba[o + 2], t.Rgba[o + 3]) / 255f;
        }
        var top = Vector4.Lerp(Texel(x0, y0), Texel(x0 + 1, y0), fx);
        var bottom = Vector4.Lerp(Texel(x0, y0 + 1), Texel(x0 + 1, y0 + 1), fx);
        return Vector4.Lerp(top, bottom, fy);
    }

    public static float[][] Sequential(float[][] weights)
    {
        int layers = weights.Length, n = layers == 0 ? 0 : weights[0].Length;
        var alpha = new float[layers][];
        for (int k = 0; k < layers; k++) alpha[k] = new float[n];
        for (int v = 0; v < n; v++)
        {
            float sum = 0;
            for (int k = 0; k < layers; k++)
            {
                float wk = MathF.Max(0f, weights[k][v]);
                sum += wk;
                alpha[k][v] = sum > 1e-6f ? Math.Clamp(wk / sum, 0f, 1f) : 0f;
            }
        }
        return alpha;
    }

    public static float TwoLayerWeight(float c, float h, float softness, float intensity, float offset)
    {
        float t = Math.Clamp(c * (1f + h), 0f, 1f);
        float k = 1f / MathF.Max(0.001f, softness * softness);
        float s = Math.Clamp(t / MathF.Max(0.01f, t + k * (1f - t)), 0f, 1f);
        float m = MathF.Min(intensity, 3f);
        return Math.Clamp(s * m + offset, 0f, 1f);
    }

    public static LayerPlan? Plan(DecodedMesh m, Gta6Materials materials) => TwoLayer(m, materials) ?? FourLayer(m, materials) ?? Terrain(m);

    private static LayerPlan? TwoLayer(DecodedMesh m, Gta6Materials materials)
    {
        ulong h0 = Gta6Materials.ParamHash(m, Layer0Colour), h1 = Gta6Materials.ParamHash(m, Layer1Colour);
        if (h1 == 0 || (Gta6Materials.ShaderName(m.Shader) ?? "").Contains("vehicle", StringComparison.Ordinal)) return null;
        var uv0 = UvSet(m, 0);
        var uv1 = UvSet(m, 1) ?? uv0;
        if (uv0 is null || uv1 is null || materials.Decode(h1) is not { } layer2) return null;
        if ((h0 != 0 ? materials.Decode(h0) : m.Texture) is not { } base0) return null;
        var c = m.Constants;
        float softness = Gta6Materials.Scalar(c, BlendSoftness) ?? 1f;
        float intensity = Gta6Materials.Scalar(c, BlendIntensity) ?? 1f;
        float offset = Gta6Materials.Scalar(c, BlendOffset) ?? 0f;
        var maskWeights = Gta6Materials.Vector(c, MaskWeights) is { Length: 4 } mw ? new Vector4(mw[0], mw[1], mw[2], mw[3]) : Vector4.Zero;
        bool invert = (Gta6Materials.Scalar(c, MaskInvert) ?? 0f) != 0f;
        bool maskOnFirst = Gta6Materials.Scalar(c, MaskUvPair) == 1f;
        bool keepAlpha = (Gta6Materials.Scalar(c, Layer2Alpha) ?? 0f) != 0f;
        var mask = materials.Decode(Gta6Materials.ParamHash(m, BlendMask));
        var maskUv = maskOnFirst ? uv0 : uv1;
        int n = m.Positions.Count;
        var w = new float[n];
        var colours1 = m.Colors1 is { } c1 && c1.Length == 4 * n ? c1 : null;
        for (int v = 0; v < n; v++)
        {
            float cv = colours1 is null ? 0f : colours1[4 * v] / 255f;
            float hv = mask is { } mt && maskWeights != Vector4.Zero ? Vector4.Dot(Sample(mt, maskUv[v]), maskWeights) : 0f;
            if (invert) hv = 1f - hv;
            w[v] = TwoLayerWeight(cv, hv, softness, intensity, offset);
        }
        var extras = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["family"] = "two_layer",
            ["blend"] = "w = saturate(s * min(intensity, 3) + offset), s = sharpen(saturate(c * (1 + h)), softness); c = second vertex colour red, h = blend mask; layer 2 drawn over the base with alpha w",
            ["softness"] = softness, ["intensity"] = intensity, ["offset"] = offset, ["mask"] = mask is not null, ["layer2_alpha"] = keepAlpha,
        });
        return new LayerPlan("two_layer", base0, uv0, h0, [new LayerOverlay(layer2, uv1, w, h1, keepAlpha)], extras);
    }

    private static LayerPlan? FourLayer(DecodedMesh m, Gta6Materials materials)
    {
        var hashes = GroundColour.Select(p => Gta6Materials.ParamHash(m, p)).ToArray();
        ulong lookupHash = Gta6Materials.ParamHash(m, Lookup);
        if (hashes[0] == 0 || hashes.Count(h => h != 0) < 2 || lookupHash == 0 || materials.Decode(lookupHash) is not { } lookup) return null;
        var uv0 = UvSet(m, 0);
        if (uv0 is null) return null;
        var uv1 = UvSet(m, 1);
        var c = m.Constants;
        var first = Gta6Materials.Vector(c, FirstUvScaleBias) is { Length: 4 } f ? f : null;
        var second = Gta6Materials.Vector(c, SecondUvScaleBias) is { Length: 4 } s ? s : null;
        var pick = Gta6Materials.Vector(c, LayerUvSet) is { Length: 4 } p ? p : null;
        int lookupSet = (int)(Gta6Materials.Scalar(c, LookupUvSet) ?? 1f) - 1;
        var lookupUv = UvSet(m, Math.Clamp(lookupSet, 0, 2)) ?? uv0;
        int n = m.Positions.Count;
        Vector2[] LayerUv(int k)
        {
            if (first is null || second is null || pick is null) return [.. uv0.Select(t => t * GroundTiling)];
            bool useFirst = pick[k] == 1f || uv1 is null;
            var t = useFirst ? first : second;
            var src = useFirst ? uv0 : uv1!;
            return [.. src.Select(q => new Vector2(q.X * t[0] + t[2], q.Y * t[1] + t[3]))];
        }
        var weights = new float[4][];
        for (int k = 0; k < 4; k++) weights[k] = new float[n];
        var colours1 = m.Colors1 is { } c1 && c1.Length == 4 * n ? c1 : null;
        for (int v = 0; v < n; v++)
        {
            var l = Sample(lookup, lookupUv[v]);
            var rgb = new Vector3(l.X, l.Y, l.Z);
            if (colours1 is not null)
            {
                float a = colours1[4 * v + 3] / 255f;
                rgb = Vector3.Lerp(rgb, new Vector3(colours1[4 * v], colours1[4 * v + 1], colours1[4 * v + 2]) / 255f, a);
            }
            rgb = Vector3.Clamp(rgb, Vector3.Zero, Vector3.One);
            weights[0][v] = rgb.X;
            weights[1][v] = rgb.Y;
            weights[2][v] = rgb.Z;
            weights[3][v] = Math.Clamp(1f - rgb.X - rgb.Y - rgb.Z, 0f, 1f);
        }
        var textures = hashes.Select(materials.Decode).ToArray();
        if (textures[0] is not { } base0) return null;
        var alpha = Sequential(weights);
        var overlays = new List<LayerOverlay>();
        for (int k = 1; k < 4; k++)
            if (textures[k] is { } t && alpha[k].Any(x => x > 0.004f))
                overlays.Add(new LayerOverlay(t, LayerUv(k), alpha[k], hashes[k], false));
        var extras = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["family"] = "four_layer",
            ["weights"] = "lookup texture r, g, b for layers 0, 1, 2 and the remainder for layer 3, replaced by the second vertex colour where its alpha says; sampled per vertex",
            ["uv_from_constants"] = first is not null && second is not null && pick is not null,
            ["layers"] = textures.Count(t => t is not null),
        });
        return new LayerPlan("four_layer", base0, LayerUv(0), hashes[0], overlays, extras);
    }

    private static LayerPlan? Terrain(DecodedMesh m)
    {
        if (m.Terrain is not { LayerUv: { } layerUv } terrain || layerUv.Count != m.Positions.Count || UvSet(m, 0) is not { } uv0) return null;
        var layers = terrain.Layers;
        DecodedTexture? L(int k) => k < layers.Length ? layers[k] : null;
        if (L(0) is not { } l0) return null;
        DecodedTexture? l1 = L(1) ?? l0;
        DecodedTexture? l2 = L(2) ?? l0;
        DecodedTexture? l3 = L(3) ?? l2;
        int n = m.Positions.Count;
        var weights = new float[4][];
        for (int k = 0; k < 4; k++) weights[k] = new float[n];
        for (int v = 0; v < n; v++)
        {
            var s = Sample(terrain.Mask, uv0[v]);
            weights[0][v] = (1 - s.Z) * (1 - s.Y);
            weights[1][v] = s.Z * (1 - s.Y);
            weights[2][v] = (1 - s.Z) * s.Y;
            weights[3][v] = s.Z * s.Y;
        }
        var luv = layerUv.Select(t => new Vector2(t.U, t.V)).ToArray();
        var alpha = Sequential(weights);
        var overlays = new List<LayerOverlay>();
        var list = new DecodedTexture?[] { l0, l1, l2, l3 };
        for (int k = 1; k < 4; k++)
            if (list[k] is { } t && !ReferenceEquals(t.Rgba, list[k - 1]?.Rgba) && alpha[k].Any(x => x > 0.004f))
                overlays.Add(new LayerOverlay(t, luv, alpha[k], t.Key, false));
        var extras = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["family"] = "terrain",
            ["weights"] = "blend mask blue mixes layers 0-1 and 2-3, green mixes the two pairs; sampled per vertex",
            ["layers"] = layers.Count(t => t is not null),
        });
        return new LayerPlan("terrain", l0, luv, l0.Key, overlays, extras);
    }
}
