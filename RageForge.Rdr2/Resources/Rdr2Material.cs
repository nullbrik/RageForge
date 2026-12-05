/* RAGEFORGE - RDR2 Material */

using RageForge.Core.Hashing;
using RageForge.Rdr2.Names;

namespace RageForge.Rdr2.Resources;

public enum Rdr2Pass
{
    Opaque,
    Alpha,
    Decal,
    Cutout,
    Water,
}

public enum Rdr2MaterialLayout
{
    Standard,
    Character,
    Terrain,
}

public sealed record Rdr2Material(
    string Shader,
    Rdr2Pass Pass,
    Rdr2MaterialLayout Layout,
    string? Albedo,
    string? Normal,
    string? MaterialA,
    string? MaterialB,
    string? Detail,
    string? TintPalette,
    float Bumpiness,
    float Emissive,
    bool DoubleSided)
{
    public string? WaterFog { get; init; }

    public static readonly uint[] WaterFogParams = Hashes("fogtexture", "fogsampler");
    public static readonly uint[] AlbedoParams = Hashes("diffusetex", "lyr0diffusetex", "diffusetexture_layer0", "dirtdiffusetex", "diffusetex2", "diffusetexture");
    public static readonly uint[] NormalParams = Hashes("bumptex", "bumptexture", "lyr0normaltex", "bumptexture_layer0", "normaltex");
    public static readonly uint[] MaterialAParams = Hashes("speculartex", "speculartexture", "lyr0materialatex", "materialmapatexture_layer0", "materialatex");
    public static readonly uint[] MaterialBParams = Hashes("speculartex2", "lyr0materialbtex", "materialbtexture", "materialbtex");
    public static readonly uint[] DetailParams = Hashes("detailtexture");
    public static readonly uint[] TintParams = Hashes("tintpalettetex");
    public static readonly uint BumpinessParam = Joaat.Hash("bumpiness");
    public static readonly uint[] EmissiveParams = Hashes("emissivemultiplier", "intensity");

    private static readonly HashSet<uint> CharacterShaders =
    [
        .. Hashes("ped", "ped_standard", "horse_standard", "ped_slod_tint", "ped_hair_cutout_alpha"),
    ];

    private static uint[] Hashes(params string[] names) => [.. names.Select(Joaat.Hash)];

    public static string ShaderName(uint hash, Rdr2Names? names) => names?.Find(hash) ?? $"0x{hash:X8}";

    public static Rdr2MaterialLayout LayoutOf(uint shaderHash, string? shaderName)
    {
        if (shaderName is { } n)
        {
            if (n.StartsWith("ped", StringComparison.OrdinalIgnoreCase) || n.StartsWith("horse_", StringComparison.OrdinalIgnoreCase))
                return Rdr2MaterialLayout.Character;
            if (n.StartsWith("terrain_", StringComparison.OrdinalIgnoreCase))
                return Rdr2MaterialLayout.Terrain;
        }
        return CharacterShaders.Contains(shaderHash) ? Rdr2MaterialLayout.Character : Rdr2MaterialLayout.Standard;
    }

    public static Rdr2Pass PassOf(int bucket, string? shaderName)
    {
        if (shaderName is { } n && n.StartsWith("water_", StringComparison.OrdinalIgnoreCase))
            return Rdr2Pass.Water;
        return bucket switch
        {
            1 => Rdr2Pass.Alpha,
            2 => Rdr2Pass.Decal,
            3 => Rdr2Pass.Cutout,
            6 => Rdr2Pass.Water,
            _ => Rdr2Pass.Opaque,
        };
    }

    public static Rdr2Material From(Rdr2Shader shader, Rdr2Names? names = null)
    {
        var shaderName = names?.Find(shader.NameHash);
        string? First(uint[] candidates)
        {
            foreach (var c in candidates)
                if (shader.Texture(c) is { } t)
                    return t;
            return null;
        }
        float bump = shader.Constant(BumpinessParam) is [var b, ..] && float.IsFinite(b) ? b : 1f;
        float emissive = 0f;
        foreach (var e in EmissiveParams)
            if (shader.Constant(e) is [var v, ..] && float.IsFinite(v))
            {
                emissive = v;
                break;
            }
        var pass = PassOf(shader.Bucket, shaderName);
        bool grass = shaderName?.StartsWith("grass", StringComparison.OrdinalIgnoreCase) == true;
        return new Rdr2Material(
            shaderName ?? $"0x{shader.NameHash:X8}",
            pass,
            LayoutOf(shader.NameHash, shaderName),
            First(AlbedoParams),
            First(NormalParams),
            First(MaterialAParams),
            First(MaterialBParams),
            First(DetailParams),
            First(TintParams),
            bump,
            emissive,
            pass == Rdr2Pass.Cutout && !grass)
        {
            WaterFog = pass == Rdr2Pass.Water ? First(WaterFogParams) : null,
        };
    }

    public static byte[] MaterialAToMetalRoughness(ReadOnlySpan<byte> rgba, Rdr2MaterialLayout layout)
    {
        var result = new byte[rgba.Length];
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            byte metal = rgba[i];
            byte rough = rgba[i + 1];
            byte occlusion = layout == Rdr2MaterialLayout.Character ? rgba[i + 3] : rgba[i + 2];
            result[i] = occlusion;
            result[i + 1] = rough;
            result[i + 2] = metal;
            result[i + 3] = 255;
        }
        return result;
    }
}
