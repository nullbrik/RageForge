/* RAGEFORGE - RDR2 Terrain Blend */

using System.Numerics;
using RageForge.Core.Hashing;

namespace RageForge.Rdr2.Resources;

public enum Rdr2TerrainParams
{
    Default = 0,
    HeightBlend = 1,
    AlbedoRoughness = 2,
}

public sealed record Rdr2Terrain(
    string?[] Albedo,
    string?[] Normal,
    string?[] MaterialA,
    string? Lookup,
    string? Tint,
    string? TintNormal,
    string? Height,
    Vector4 Bumpiness,
    Vector4 UvScaleBias,
    Vector4 UvSet,
    int LookupUvSet,
    Vector4 HeightScale,
    Vector4 HeightBias,
    Rdr2TerrainParams Params,
    Vector4 TintIntensity,
    Vector4 TintBlend)
{
    public const int Layers = 4;
    public const float HeightRange = 0.1f;

    public static readonly uint[] AlbedoParams = Hashes("diffusetexture_layer0", "diffusetexture_layer1", "diffusetexture_layer2", "diffusetexture_layer3");
    public static readonly uint[] NormalParams = Hashes("bumptexture_layer0", "bumptexture_layer1", "bumptexture_layer2", "bumptexture_layer3");
    public static readonly uint[] MaterialAParams = Hashes("materialmapatexture_layer0", "materialmapatexture_layer1", "materialmapatexture_layer2", "materialmapatexture_layer3");
    public static readonly uint LookupParam = Joaat.Hash("lookuptexture");
    public static readonly uint TintParam = Joaat.Hash("tinttexture");
    public static readonly uint TintNormalParam = Joaat.Hash("tintbumptexture");
    public static readonly uint HeightParam = Joaat.Hash("heighttexturex");
    public static readonly uint BumpinessParam = Joaat.Hash("bumpiness");
    public static readonly uint UvScaleBiasParam = Joaat.Hash("uvscalebias");
    public static readonly uint UvSetParam = Joaat.Hash("uvset");
    public static readonly uint LookupUvSetParam = Joaat.Hash("lookupuvset");
    public static readonly uint HeightScaleParam = Joaat.Hash("hbbrangescale1234");
    public static readonly uint HeightBiasParam = Joaat.Hash("hbbrangebias1234");
    public static readonly uint TintIntensityParam = Joaat.Hash("tintintensity");
    public static readonly uint TintBlendParam = Joaat.Hash("tintblendamount");

    private static uint[] Hashes(params string[] names) => [.. names.Select(Joaat.Hash)];

    public static bool IsUber(string? shaderName) => shaderName?.StartsWith("terrain_uber_", StringComparison.OrdinalIgnoreCase) == true;

    public static Rdr2TerrainParams ParamsOf(string shaderName) =>
        shaderName.Equals("terrain_uber_4lyr", StringComparison.OrdinalIgnoreCase) ? Rdr2TerrainParams.AlbedoRoughness
        : shaderName.Contains("_hbb", StringComparison.OrdinalIgnoreCase) ? Rdr2TerrainParams.HeightBlend
        : Rdr2TerrainParams.Default;

    public static Rdr2Terrain? From(Rdr2Shader shader, string? shaderName)
    {
        if (!IsUber(shaderName)) return null;
        string?[] Textures(uint[] names) => [.. names.Select(shader.Texture)];
        var intensity = shader.Constant(TintIntensityParam);
        var blend = shader.Constant(TintBlendParam);
        bool tinted = shader.Texture(TintParam) is not null && intensity is { Length: > 0 } && blend is { Length: > 0 };
        return new Rdr2Terrain(
            Textures(AlbedoParams),
            Textures(NormalParams),
            Textures(MaterialAParams),
            shader.Texture(LookupParam),
            shader.Texture(TintParam),
            shader.Texture(TintNormalParam),
            shader.Texture(HeightParam),
            Vector(shader.Constant(BumpinessParam), Vector4.One),
            Vector(shader.Constant(UvScaleBiasParam), new Vector4(1f, 1f, 0f, 0f)),
            Vector(shader.Constant(UvSetParam), Vector4.One),
            shader.Constant(LookupUvSetParam) is [var l, ..] && float.IsFinite(l) ? (int)MathF.Round(l) : 1,
            Vector(shader.Constant(HeightScaleParam), Vector4.One),
            Vector(shader.Constant(HeightBiasParam), Vector4.Zero),
            ParamsOf(shaderName!),
            tinted ? Vector(intensity, Vector4.Zero) : Vector4.Zero,
            tinted ? Vector(blend, Vector4.Zero) : Vector4.Zero);
    }

    public static Vector4 Vector(float[]? values, Vector4 fallback)
    {
        if (values is null || values.Length == 0) return fallback;
        float At(int i, float f) => i < values.Length && float.IsFinite(values[i]) ? values[i] : f;
        return new Vector4(At(0, fallback.X), At(1, fallback.Y), At(2, fallback.Z), At(3, fallback.W));
    }

    public bool UsesThirdUv => LookupUvSet == 3 || UvSet.X == 3f || UvSet.Y == 3f || UvSet.Z == 3f || UvSet.W == 3f;

    public static Vector2 LookupUv(int lookupUvSet, Vector2 uv0, Vector2 uv1, Vector2 uv2) => lookupUvSet switch
    {
        2 => uv1,
        3 => uv2,
        _ => uv0,
    };

    public static Vector2 LayerUv(float uvSet, Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector4 scaleBias) =>
        uvSet == 2f ? uv1 : uvSet == 3f ? uv2 : uv0 * new Vector2(scaleBias.X, scaleBias.Y) + new Vector2(scaleBias.Z, scaleBias.W);

    public static Vector4 Masks(Vector3 lookup, Vector4 vertex) =>
        new(Vector3.Lerp(lookup, new Vector3(vertex.X, vertex.Y, vertex.Z), vertex.W), 0f);

    public static Vector4 Weights(Vector4 masks, Vector4 heights, Vector4 scale, Vector4 bias, Vector4 present)
    {
        masks.W = Math.Clamp(1f - (masks.X + masks.Y + masks.Z), 0f, 1f);
        var f = masks * (heights + bias) * scale * present;
        float top = MathF.Max(MathF.Max(f.X, f.Y), MathF.Max(f.Z, f.W)) - HeightRange;
        f = Vector4.Max(f - new Vector4(top), Vector4.Zero) * present;
        float sum = f.X + f.Y + f.Z + f.W;
        return sum > 0f ? f / sum : Vector4.Zero;
    }

    public static Vector3 Tinted(Vector3 albedo, Vector3 tint, float materialAlpha, float blend, float intensity)
    {
        float f = Math.Clamp(materialAlpha * blend, 0f, 1f);
        return Vector3.Lerp(albedo, tint * (intensity / (intensity + 1f)), f);
    }

    public static (float Occlusion, float Roughness) Surface(Rdr2TerrainParams mode, Vector4 materialA, float albedoAlpha) => mode switch
    {
        Rdr2TerrainParams.HeightBlend => (Math.Clamp(materialA.X, 0f, 1f), Math.Clamp(materialA.Y, 0f, 1f)),
        Rdr2TerrainParams.AlbedoRoughness => (Math.Clamp(materialA.X, 0f, 1f), Math.Clamp(albedoAlpha, 0f, 1f)),
        _ => (1f, Math.Clamp(materialA.Y, 0f, 1f)),
    };
}
