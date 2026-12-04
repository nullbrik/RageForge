/* RAGEFORGE - GTA VI glTF Materials */

using System.Numerics;
using System.Text.Json;
using RageForge.Core.Hashing;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Export;

public readonly record struct SubsurfaceProfile(uint ScatterColour, float ScatterDistance, float Thin, float Thick, float Exponent)
{
    public const float Isotropic = 2f * 0.17182f;

    public static readonly SubsurfaceProfile SkinDefault = new(0xff0d_21ff, 1.5f, 0.5f, 40f, 1.3f);

    public Vector3 Radii
    {
        get
        {
            uint colour = ScatterColour;
            float distance = ScatterDistance;
            float R(int shift) => MathF.Max(MathF.Pow(((colour >> shift) & 0xff) / 255f, 2f) * distance, 1e-5f);
            return new Vector3(R(0), R(8), R(16));
        }
    }

    public float Thickness(float t) => Thin + (Thick - Thin) * MathF.Pow(1f - Math.Clamp(t, 0f, 1f), Exponent);

    public Vector3 Transmittance(float t)
    {
        float s = Thickness(t);
        var d = Radii;
        static float T(float e) => 0.25f * (e * e * e + 3f * e);
        return new Vector3(T(MathF.Exp(-0.480898f * s / d.X)), T(MathF.Exp(-0.480898f * s / d.Y)), T(MathF.Exp(-0.480898f * s / d.Z)));
    }

    public byte[]? Bake(DecodedTexture spec, float bias)
    {
        var lut = new byte[256 * 4];
        for (int r = 0; r < 256; r++)
        {
            float t = Math.Clamp(r / 255f - bias, 0f, 1f);
            if (t <= 0f) continue;
            var tr = Transmittance(t);
            float m = MathF.Max(tr.X, MathF.Max(tr.Y, tr.Z));
            if (m <= 0f) continue;
            lut[4 * r] = Gta6Materials.Srgb8(tr.X / m);
            lut[4 * r + 1] = Gta6Materials.Srgb8(tr.Y / m);
            lut[4 * r + 2] = Gta6Materials.Srgb8(tr.Z / m);
            lut[4 * r + 3] = (byte)(Math.Clamp(Isotropic * m, 0f, 1f) * 255f + 0.5f);
        }
        var rgba = new byte[spec.Rgba.Length];
        bool any = false;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            int r = spec.Rgba[i];
            Buffer.BlockCopy(lut, 4 * r, rgba, i, 4);
            any |= lut[4 * r + 3] > 0;
        }
        return any ? PngWriter.Write(rgba, spec.Width, spec.Height) : null;
    }
}

public sealed class Gta6Materials(TextureCatalog? catalog)
{
    public const uint SpecularSlot = 0xc6f4_6e79;
    public const uint LayerMaterialSlot = 0x2bb2_ede8;
    public const uint EmissiveSlot = 0x8e0d_63ee;
    public const uint OcclusionParam = 0x4d1e_cedd;
    public const uint TranslucencyBiasParam = 0x3819_99f3;
    public const uint FresnelParam = 0xb5fe_3acb;
    public const uint SpecularFresnelParam = 0x27b9_b2fa;
    public const uint LayerFresnelParam = 0x0f0e_a676;
    public const uint EmissiveMultiplierParam = 0x5eeb_ed48;
    public const uint EmissiveTintParam = 0x7ab0_fd74;
    public const float EmissiveNitsPerUnit = 100f;
    public const float EmissiveMaxStrength = 100f;

    private static readonly string[] FamilyNames =
    [
        "standard", "standard_alpha", "standard_cutout", "standard_decal", "standard_dirt", "standard_inst", "standard_alpha_inst", "standard_cutout_inst",
        "standard_secmo", "standard_alpha_secmo", "standard_cutout_secmo", "standard_interior", "standard_emissive", "standard_emissive_layer",
        "standard_2lyr", "standard_2lyr_pxm", "standard_2lyr_ground", "standard_2lyr_pxm_ground", "standard_2lyr_pxm_decal_ground",
        "standard_2lyr_interior", "standard_2lyr_pxm_interior", "prop_batch", "prop_batch_dirt", "prop_2lyr_batch", "weapon_standard",
        "ped_standard", "ped_standard_cloth", "standard_uber_4lyr", "standard_alpha_water", "standard_alpha_waterfall", "water_micro_geom",
    ];

    private static readonly string[] SpecularExcluded =
    [
        "vehicle", "windshield", "_muv", "_skin", "_head", "_eye", "_garment_", "face_mask", "water", "liquid", "blur_transmission", "looking_glass",
        "particle", "haze", "_3lyr", "_4lyr", "terrain_lod", "structure_lod", "_slod",
    ];

    private static readonly Dictionary<uint, string> Families = FamilyNames.Distinct().ToDictionary(Joaat.Hash, n => n);

    private readonly Dictionary<object, byte[]?> _png = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(object, string), byte[]?> _derived = [];
    private readonly Dictionary<ulong, DecodedTexture?> _decoded = [];
    private readonly Dictionary<MaterialKey, int> _index = [];

    public List<GltfMaterial> Materials { get; } = [];

    public static string? ShaderName(uint shader) => ShadingModels.Name(shader) ?? Families.GetValueOrDefault(shader);

    public static byte Srgb8(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        float s = c <= 0.0031308f ? 12.92f * c : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
        return (byte)(s * 255f + 0.5f);
    }

    public static float Linear(byte c)
    {
        float x = c / 255f;
        return x <= 0.04045f ? x / 12.92f : MathF.Pow((x + 0.055f) / 1.055f, 2.4f);
    }

    public static float? Scalar(IReadOnlyDictionary<uint, uint[]> constants, uint hash)
    {
        if (!constants.TryGetValue(hash, out var words) || words.Length == 0) return null;
        float v = BitConverter.UInt32BitsToSingle(words[0]);
        return float.IsFinite(v) ? v : null;
    }

    public static float[]? Vector(IReadOnlyDictionary<uint, uint[]> constants, uint hash)
    {
        if (!constants.TryGetValue(hash, out var words) || words.Length == 0) return null;
        var v = words.Select(BitConverter.UInt32BitsToSingle).ToArray();
        return v.All(float.IsFinite) ? v : null;
    }

    public static float? IorOfFresnel(float fresnel)
    {
        if (!float.IsFinite(fresnel)) return null;
        float f0 = Math.Clamp(0.04f + 0.04f * fresnel, 0f, 0.98f);
        float s = MathF.Sqrt(f0);
        float ior = (1f + s) / (1f - s);
        return float.IsFinite(ior) && MathF.Abs(ior - 1.5f) > 0.02f ? MathF.Round(ior * 1000f) / 1000f : null;
    }

    public static (float Strength, string Source) EmissiveStrength(float? multiplier)
    {
        if (multiplier is not { } m || !float.IsFinite(m) || m < 0f) return (1f, "default");
        if (m == 0f) return (1f, "runtime");
        float s = m / EmissiveNitsPerUnit;
        return s > EmissiveMaxStrength ? (EmissiveMaxStrength, "capped") : (s, "multiplier");
    }

    public static ulong ParamHash(DecodedMesh m, uint param) => m.TextureParams.FirstOrDefault(p => p.Param == param).Hash;

    public static uint? SpecularSlotOf(string? name)
    {
        if (name is null) return null;
        if (SpecularExcluded.Any(x => name.Contains(x, StringComparison.Ordinal))) return null;
        if (name.StartsWith("trees_", StringComparison.Ordinal) || name.StartsWith("grass_", StringComparison.Ordinal) || name.StartsWith("trunk_", StringComparison.Ordinal)) return null;
        if (name == "weapon" || name.StartsWith("weapon_muv", StringComparison.Ordinal) || name.StartsWith("weapon_garment", StringComparison.Ordinal) || name.StartsWith("weapon_slod", StringComparison.Ordinal)) return null;
        if (name.StartsWith("standard_2lyr", StringComparison.Ordinal) || name.StartsWith("prop_2lyr", StringComparison.Ordinal) || name.StartsWith("prop_batch_2lyr", StringComparison.Ordinal)
            || name.StartsWith("prop_batch_standard_2lyr", StringComparison.Ordinal))
            return LayerMaterialSlot;
        if (name == "standard" || name.StartsWith("standard_", StringComparison.Ordinal) || name == "ped_standard" || name.StartsWith("ped_standard_", StringComparison.Ordinal)
            || name.StartsWith("prop_batch", StringComparison.Ordinal) || name.StartsWith("weapon_standard", StringComparison.Ordinal) || name.StartsWith("terrain_decal", StringComparison.Ordinal))
            return SpecularSlot;
        return null;
    }

    public DecodedTexture? Decode(ulong hash)
    {
        if (hash == 0 || catalog is null) return null;
        if (!_decoded.TryGetValue(hash, out var t)) _decoded[hash] = t = catalog.Decode(hash);
        return t;
    }

    public byte[]? Png(DecodedTexture? t)
    {
        if (t is not { Width: > 0 } tex) return null;
        if (!_png.TryGetValue(tex.Rgba, out var png)) _png[tex.Rgba] = png = PngWriter.Write(tex.Rgba, tex.Width, tex.Height);
        return png;
    }

    public byte[]? Derived(DecodedTexture? t, string kind, Func<DecodedTexture, byte[]?> make)
    {
        if (t is not { Width: > 0 } tex) return null;
        var key = ((object)tex.Rgba, kind);
        if (!_derived.TryGetValue(key, out var png)) _derived[key] = png = make(tex);
        return png;
    }

    public static byte[] Channels(DecodedTexture t, Func<byte, byte, byte, byte, (byte R, byte G, byte B, byte A)> map)
    {
        var rgba = new byte[t.Rgba.Length];
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            var (r, g, b, a) = map(t.Rgba[i], t.Rgba[i + 1], t.Rgba[i + 2], t.Rgba[i + 3]);
            rgba[i] = r;
            rgba[i + 1] = g;
            rgba[i + 2] = b;
            rgba[i + 3] = a;
        }
        return PngWriter.Write(rgba, t.Width, t.Height);
    }

    private readonly record struct MaterialKey(object? Texture, object? Normal, GltfAlpha Alpha, object? Surface, object? Specular, uint Shader, object Constants, bool Skin, bool Cornea,
        Vector4 Sheen, object? Paint, object? Params, string? Variant, bool Cable);

    public int Of(DecodedMesh m, string name, bool textured, string? variant = null, Func<GltfMaterial, GltfMaterial>? adjust = null)
    {
        var alpha = m.TextureCutout ? GltfAlpha.Mask : m.IsTranslucent ? GltfAlpha.Blend : GltfAlpha.Opaque;
        var texture = textured ? m.Texture : null;
        var normal = textured ? m.NormalMap : null;
        var key = new MaterialKey(texture?.Rgba, normal?.Rgba, alpha, m.MetalRoughness?.Rgba, m.SpecularMap?.Rgba, m.Shader, m.Constants, m.Skin, m.Cornea, m.Sheen, m.Paint, m.TextureParams, variant, m.IsCable);
        if (_index.TryGetValue(key, out int known)) return known;
        var material = Build(m, name, texture, normal, alpha, textured);
        if (adjust is not null) material = adjust(material);
        Materials.Add(material);
        _index[key] = Materials.Count - 1;
        return Materials.Count - 1;
    }

    private GltfMaterial Build(DecodedMesh m, string name, DecodedTexture? texture, DecodedTexture? normal, GltfAlpha alpha, bool textured)
    {
        string? shader = ShaderName(m.Shader);
        var look = ShadingModels.Classify(m.Shader, m.Constants);
        var pbr = new GltfPbr(DoubleSided: m.IsCable);
        var extras = new Dictionary<string, object?> { ["shader_hash"] = m.Shader.ToString("x8") };
        if (shader is not null) extras["shader"] = shader;
        if (m.IsCable) extras["cable"] = new Dictionary<string, object?> { ["half_width"] = Cable.Radius, ["note"] = "zero-width wire widened into two crossed ribbons" };

        if (m.Skin && textured && (m.SpecularMap ?? Decode(ParamHash(m, SpecularSlot))) is { } skinSpec)
        {
            float occlusion = Math.Clamp(Scalar(m.Constants, OcclusionParam) ?? 0f, 0f, 1f);
            float bias = Scalar(m.Constants, TranslucencyBiasParam) ?? 0f;
            var sss = Derived(skinSpec, $"sss{bias:R}", s => SubsurfaceProfile.SkinDefault.Bake(s, bias));
            pbr = pbr with
            {
                MetallicRoughnessPng = Png(skinSpec),
                Metallic = 0,
                Roughness = 1,
                Specular = m.SpecularIntensity > 0 ? m.SpecularIntensity : 1f,
                OcclusionPng = occlusion > 0 ? Derived(skinSpec, "occlusion", s => Channels(s, (_, _, b, _) => (b, b, b, 255))) : null,
                OcclusionStrength = occlusion,
                DiffuseTransmissionPng = sss,
                DiffuseTransmission = sss is null ? null : 1f,
            };
            extras["skin"] = new Dictionary<string, object?> { ["translucency_bias"] = bias, ["occlusion"] = occlusion, ["profile"] = "skin_default", ["subsurface"] = sss is not null };
        }
        else if (m.Cornea && textured && (m.SpecularMap ?? Decode(ParamHash(m, SpecularSlot))) is { } eyeSpec)
        {
            float fresnel = Scalar(m.Constants, FresnelParam) ?? Scalar(m.Constants, SpecularFresnelParam) ?? 0f;
            pbr = pbr with { MetallicRoughnessPng = Png(eyeSpec), Metallic = 0, Roughness = 1, Specular = Math.Clamp(1f + fresnel, 0f, 25f) };
        }
        else if (textured && m.MetalRoughness is { } surface)
        {
            pbr = pbr with { MetallicRoughnessPng = Png(surface), Metallic = 1, Roughness = 1 };
        }
        else if (textured && SpecularSlotOf(shader) is { } slot && Decode(ParamHash(m, slot)) is { } spec)
        {
            pbr = pbr with { MetallicRoughnessPng = Derived(spec, "mr", s => Channels(s, (r, g, _, _) => (255, g, r, 255))), Metallic = 1, Roughness = 1 };
        }

        if (!m.Skin && !m.Cornea && (Scalar(m.Constants, SpecularFresnelParam) ?? Scalar(m.Constants, LayerFresnelParam)) is { } fr && IorOfFresnel(fr) is { } ior)
            pbr = pbr with { Ior = ior };

        if (m.Sheen.W > 0.01f)
            pbr = pbr with { SheenColor = Vector3.Min(new Vector3(m.Sheen.X, m.Sheen.Y, m.Sheen.Z) * m.Sheen.W, Vector3.One), SheenRoughness = m.SheenRoughness };
        else if (look.Sheen.X + look.Sheen.Y + look.Sheen.Z > 1e-4f)
            pbr = pbr with { SheenColor = new Vector3(look.Sheen.X, look.Sheen.Y, look.Sheen.Z), SheenRoughness = look.Sheen.W };
        if (look.Coat.X > 0f) pbr = pbr with { Clearcoat = look.Coat.X, ClearcoatRoughness = look.Coat.Y };
        if (look.Coat.Z > 0f) pbr = pbr with { Iridescence = 1f, IridescenceIor = MathF.Round(look.Coat.W * 1000f) / 1000f, IridescenceThickness = MathF.Round(look.Coat.Z * 1000f) };
        if (look.Scatter.Z > 0f) pbr = pbr with { Anisotropy = MathF.Round(look.Scatter.Z * 1000f) / 1000f };
        if (look.Scatter.W > 0f) pbr = pbr with { Transmission = look.Scatter.W };

        if (m.Paint is { } paint)
        {
            pbr = pbr with { Metallic = pbr.MetallicRoughnessPng is null ? paint.Metal : pbr.Metallic, Roughness = pbr.MetallicRoughnessPng is null ? paint.Roughness : pbr.Roughness };
            if (paint.ClearCoat > 0f) pbr = pbr with { Clearcoat = paint.ClearCoat, ClearcoatRoughness = paint.ClearCoatRoughness };
            extras["paint"] = paint.Label;
        }

        switch (look.Surface)
        {
            case SurfaceKind.Water:
                pbr = pbr with { Ior = 1.333f, Transmission = 0.85f, Roughness = pbr.MetallicRoughnessPng is null ? 0.05f : pbr.Roughness, BaseColorFactor = texture is null ? new Vector4(0.1f, 0.2f, 0.25f, 0.6f) : null };
                alpha = GltfAlpha.Blend;
                extras["water"] = new Dictionary<string, object?> { ["ior"] = 1.333, ["fresnel_f0"] = 0.02 };
                break;
            case SurfaceKind.Glass or SurfaceKind.Window:
                pbr = pbr with { Roughness = pbr.MetallicRoughnessPng is null ? 0.05f : pbr.Roughness, BaseColorFactor = texture is null ? new Vector4(0.08f, 0.09f, 0.1f, 0.35f) : null };
                if (texture is null) alpha = GltfAlpha.Blend;
                break;
            case SurfaceKind.Paint when m.Paint is null:
                pbr = pbr with { Metallic = 0.6f, Roughness = 0.25f, BaseColorFactor = texture is null ? new Vector4(0.55f, 0.55f, 0.55f, 1f) : null };
                break;
            case SurfaceKind.Emissive:
            {
                var map = Decode(ParamHash(m, EmissiveSlot));
                var (strength, source) = EmissiveStrength(Scalar(m.Constants, EmissiveMultiplierParam));
                var tint = Vector(m.Constants, EmissiveTintParam) is { Length: >= 3 } tv && tv[0] >= 0 && tv[1] >= 0 && tv[2] >= 0 && tv.Take(3).Any(x => x > 0.001f)
                    ? new Vector3(tv[0], tv[1], tv[2]) : Vector3.One;
                var emissive = Png(map) ?? Png(texture);
                if (emissive is not null)
                {
                    pbr = pbr with { EmissivePng = emissive, Emissive = tint, EmissiveStrength = strength };
                    extras["emissive"] = new Dictionary<string, object?> { ["strength"] = strength, ["source"] = source, ["map"] = map is not null ? "emissive" : "colour" };
                }
                break;
            }
        }
        return new GltfMaterial(name, Png(texture), Png(normal), alpha, pbr with { Extras = JsonSerializer.Serialize(extras) });
    }
}
