/* RAGEFORGE - Shading Models */

using System.Numerics;
using RageForge.Core.Hashing;

namespace RageForge.Gta6.Model;

public enum SurfaceKind : byte
{
    Standard,
    Glass,
    Window,
    Water,
    Paint,
    Emissive,
}

public readonly record struct MaterialLook(int Model, SurfaceKind Surface, Vector4 Sheen, Vector4 Coat, Vector4 Lobes, Vector4 Scatter, Vector4 Glow)
{
    public static readonly MaterialLook None = new(-1, SurfaceKind.Standard, Vector4.Zero, Vector4.Zero, Vector4.Zero, Vector4.Zero, new Vector4(1f, 1f, 1f, 1f));

    public bool Known => Model >= 0;
}

public static partial class ShadingModels
{
    public const int Standard = 0;
    public const int Clearcoat = 1;
    public const int Anisotropy = 2;
    public const int Iridescence = 3;
    public const int Emissive = 4;
    public const int Translucency = 5;
    public const int Sheen = 7;
    public const int Retroreflection = 9;
    public const int Diffraction = 11;
    public const int ClearcoatAnisotropy = 13;
    public const int ClearcoatDiffraction = 14;
    public const int ClearcoatIridescence = 16;
    public const int ClearcoatGlints = 17;
    public const int SheenAnisotropy = 18;
    public const int SheenAnisotropyScattering = 19;
    public const int SheenIridescence = 20;
    public const int Eye = 21;
    public const int EyeRetroreflection = 22;
    public const int TerrainGlintsTranslucency = 27;
    public const int BlurTransmission = 28;
    public const int Skin = 29;

    private const uint SpecularFresnel = 0x27b9_b2fa;
    private const uint LayerFresnel = 0x0f0e_a676;
    private const uint Fresnel = 0xb5fe_3acb;
    private const uint GrazingRoughness = 0x8f29_6ec1;
    private const uint SheenBlend = 0x803a_49c2;
    private const uint SheenColour = 0x574b_9ecb;
    private const uint SheenRoughness = 0xa199_7d41;
    private const uint AnimalSheenBlend = 0x236d_4ff4;
    private const uint AnimalSheenColour = 0x0046_746c;
    private const uint FilmIor = 0xe299_0fcc;
    private const uint FilmThickness = 0x9e64_d03b;
    private const uint AnisotropySlope = 0xba8a_371c;
    private const uint EmissiveTint = 0x7ab0_fd74;
    private const float CorneaF0 = 0.02504f;

    private static readonly HashSet<string> PaintNames =
    [
        "standard_vehicle_2lyr", "standard_vehicle_2lyr_lod", "standard_vehicle_2lyr_cutout", "standard_vehicle_2lyr_clearcoat", "standard_vehicle_2lyr_sheen",
        "standard_vehicle_2lyr_secmo", "standard_vehicle_2lyr_prop", "standard_vehicle_2lyr_prop_secmo", "standard_vehicle_2lyr_wheel_inst", "standard_vehicle_wheel_2lyr",
    ];

    private static readonly HashSet<string> WindowNames =
    [
        "standard_vehicle_2lyr_alpha", "standard_vehicle_glass", "standard_vehicle_glass_crack", "standard_vehicle_glass_windshield", "windshield_wipermask",
        "standard_window", "standard_window_ground",
    ];

    private static readonly HashSet<string> WaterNames = ["standard_alpha_water", "standard_alpha_waterfall", "water_micro_geom"];

    private static readonly Dictionary<uint, string> NameOf = KnownNames.ToDictionary(Joaat.Hash, n => n);

    public static string? Name(uint shader) => NameOf.GetValueOrDefault(shader);

    public static int ModelOf(string name)
    {
        switch (name)
        {
            case "ped_standard_eye" or "ped_standard_eye_emissive": return Eye;
            case "ped_standard_eye_retroreflect": return EyeRetroreflection;
            case "ped_standard_head" or "ped_standard_lod_head" or "ped_standard_skin" or "ped_standard_lod_skin" or "ped_standard_skin_tattoo_bake": return Skin;
            case "standard_blur_transmission": return BlurTransmission;
            case "standard_clearcoat_glints" or "standard_clearcoat_glints_dirt": return ClearcoatGlints;
            case "standard_clearcoat_diffraction": return ClearcoatDiffraction;
            case "ped_standard_sheen_iridescence": return SheenIridescence;
            case "ped_standard_animal": return SheenAnisotropyScattering;
            case "standard_vehicle_2lyr_licenseplate": return Retroreflection;
            case "standard_vehicle_2lyr_emissive_brakedisc_inst": return Standard;
        }
        bool Has(string part) => name.Contains(part, StringComparison.Ordinal);
        bool cloth = Has("fabric") || Has("cloth") || Has("sheen");
        if (Has("clearcoat")) return Has("anisotropy") ? ClearcoatAnisotropy : Has("iridescence") ? ClearcoatIridescence : Clearcoat;
        if (cloth) return Has("anisotropy") ? SheenAnisotropy : Sheen;
        if (Has("retroreflection")) return Retroreflection;
        if (Has("diffraction")) return Diffraction;
        if (Has("iridescence")) return Iridescence;
        if (Has("anisotropy")) return Anisotropy;
        if (name.StartsWith("trees_", StringComparison.Ordinal) || name.StartsWith("grass_", StringComparison.Ordinal) || Has("foliage")) return Translucency;
        if (Has("emissive") || name == "standard_vehicle_adverts") return Emissive;
        return Standard;
    }

    public static SurfaceKind SurfaceOf(string name, int model)
    {
        if (WaterNames.Contains(name)) return SurfaceKind.Water;
        if (WindowNames.Contains(name)) return SurfaceKind.Window;
        if (PaintNames.Contains(name)) return SurfaceKind.Paint;
        if (name.Contains("glass", StringComparison.Ordinal) || name.Contains("alpha_liquid", StringComparison.Ordinal) || model == BlurTransmission
            || name.StartsWith("standard_vehicle_alpha", StringComparison.Ordinal) || name is "standard_vehicle_iridescence_alpha" or "weapon_muv_alpha")
            return SurfaceKind.Glass;
        return model == Emissive ? SurfaceKind.Emissive : SurfaceKind.Standard;
    }

    public static MaterialLook WaterLook => Build(Standard, SurfaceKind.Water, string.Empty, new Dictionary<uint, uint[]>());

    public static MaterialLook Classify(uint shader, IReadOnlyDictionary<uint, uint[]> constants)
    {
        if (shader == 0) return MaterialLook.None;
        string? name = Name(shader);
        int model = name is null ? Standard : ModelOf(name);
        if (model == Skin) return MaterialLook.None;
        var surface = name is null ? SurfaceKind.Standard : SurfaceOf(name, model);
        return Build(model, surface, name ?? string.Empty, constants);
    }

    private static float? Scalar(IReadOnlyDictionary<uint, uint[]> constants, uint hash)
    {
        if (!constants.TryGetValue(hash, out var words) || words.Length == 0) return null;
        float v = BitConverter.UInt32BitsToSingle(words[0]);
        return float.IsFinite(v) ? v : null;
    }

    private static Vector3? Colour(IReadOnlyDictionary<uint, uint[]> constants, uint hash)
    {
        if (!constants.TryGetValue(hash, out var words) || words.Length < 3) return null;
        var c = new Vector3(BitConverter.UInt32BitsToSingle(words[0]), BitConverter.UInt32BitsToSingle(words[1]), BitConverter.UInt32BitsToSingle(words[2]));
        return float.IsFinite(c.X) && float.IsFinite(c.Y) && float.IsFinite(c.Z) && c.X >= 0f && c.Y >= 0f && c.Z >= 0f ? c : null;
    }

    private static MaterialLook Build(int model, SurfaceKind surface, string name, IReadOnlyDictionary<uint, uint[]> constants)
    {
        var sheen = Vector4.Zero;
        var coat = Vector4.Zero;
        var lobes = Vector4.Zero;
        var scatter = Vector4.Zero;
        var glow = new Vector4(1f, 1f, 1f, 1f);
        const float FilmMicrons = 0.45f, FilmIndex = 1.38f, CoatRoughness = 0.08f, SheenDefault = 0.65f;

        switch (model)
        {
            case Clearcoat or ClearcoatGlints: coat = new Vector4(1f, CoatRoughness, 0f, 0f); break;
            case Anisotropy: scatter.Z = 0.5f; break;
            case Iridescence: coat = new Vector4(0f, 0f, FilmMicrons, FilmIndex); break;
            case Translucency: scatter = new Vector4(0.5f, 0.55f, 0f, 0f); break;
            case Sheen: sheen = new Vector4(SheenDefault, SheenDefault, SheenDefault, 0.55f); break;
            case Retroreflection: lobes.X = 0.85f; break;
            case Diffraction: lobes.Y = 0.75f; break;
            case ClearcoatAnisotropy: coat = new Vector4(1f, CoatRoughness, 0f, 0f); scatter.Z = 0.5f; break;
            case ClearcoatDiffraction: coat = new Vector4(1f, CoatRoughness, 0f, 0f); lobes.Y = 0.75f; break;
            case ClearcoatIridescence: coat = new Vector4(1f, CoatRoughness, FilmMicrons, FilmIndex); break;
            case SheenAnisotropy: sheen = new Vector4(SheenDefault, SheenDefault, SheenDefault, 0.55f); scatter.Z = 0.5f; break;
            case SheenAnisotropyScattering: scatter = new Vector4(0.3f, 0.35f, 0f, 0f); break;
            case SheenIridescence: sheen = new Vector4(SheenDefault, SheenDefault, SheenDefault, 0.55f); coat = new Vector4(0f, 0f, FilmMicrons, FilmIndex); break;
            case Eye: lobes = new Vector4(0f, 0f, CorneaF0, 1f); break;
            case EyeRetroreflection: lobes = new Vector4(0.65f, 0f, CorneaF0, 1f); break;
            case TerrainGlintsTranslucency: scatter = new Vector4(0.35f, 0.45f, 0f, 0f); break;
            case BlurTransmission: scatter.W = 0.85f; break;
        }
        if (surface == SurfaceKind.Paint && coat.X <= 0f) coat = coat with { X = 1f, Y = CoatRoughness };

        if (lobes.W <= 0f && (Scalar(constants, Fresnel) ?? Scalar(constants, SpecularFresnel) ?? Scalar(constants, LayerFresnel)) is { } fresnel)
            lobes.Z = Math.Clamp(0.04f + 0.04f * fresnel, 0f, 0.98f);

        bool cloth = name.Contains("fabric", StringComparison.Ordinal) || name.Contains("cloth", StringComparison.Ordinal) || name.Contains("sheen", StringComparison.Ordinal);
        if (cloth)
        {
            float blend = Math.Clamp(Scalar(constants, SheenBlend) ?? 0.5f, 0f, 1f);
            var colour = Colour(constants, SheenColour) ?? Vector3.One;
            float rough = Math.Clamp(Scalar(constants, SheenRoughness) ?? 0.5f, 0.05f, 1f);
            sheen = blend > 0.01f ? new Vector4(Vector3.Min(colour * blend, Vector3.One), rough) : Vector4.Zero;
        }
        else if (model == SheenAnisotropyScattering)
        {
            float blend = Math.Clamp(Scalar(constants, AnimalSheenBlend) ?? 0f, 0f, 1f);
            var colour = Colour(constants, AnimalSheenColour) ?? Vector3.Zero;
            if (blend > 0.01f && MathF.Max(colour.X, MathF.Max(colour.Y, colour.Z)) > 1e-4f)
                sheen = new Vector4(Vector3.Min(colour * blend, Vector3.One), 0.45f);
        }

        if (name.Contains("iridescence", StringComparison.Ordinal))
        {
            float ior = Math.Clamp(Scalar(constants, FilmIor) ?? 1.3f, 1f, 3f);
            float raw = Scalar(constants, FilmThickness) ?? 0.6f;
            float microns = Math.Clamp(raw <= 10f ? raw : raw / 1000f, 0.1f, 2f);
            coat = coat with { Z = microns, W = ior };
        }

        if (name.Contains("anisotropy", StringComparison.Ordinal) || model == SheenAnisotropyScattering)
        {
            float slope = Math.Clamp(MathF.Abs(Scalar(constants, AnisotropySlope) ?? 0f), 0f, 1f);
            if (slope > 0.01f) scatter.Z = slope;
            else if (model != SheenAnisotropyScattering) scatter.Z = 0.5f;
        }

        if (Colour(constants, EmissiveTint) is { } tint && MathF.Max(tint.X, MathF.Max(tint.Y, tint.Z)) > 1e-4f)
            glow = new Vector4(tint, 1f);
        glow.W = Math.Clamp(Scalar(constants, GrazingRoughness) ?? 0f, -1f, 1f);

        return new MaterialLook(model, surface, sheen, coat, lobes, scatter, glow);
    }
}
