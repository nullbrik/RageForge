/* RAGEFORGE - Material */

namespace RageForge.Rage.Models;

public enum ShadingModel : byte
{
    Opaque,
    Cutout,
    Translucent,
    Decal,
    Glass,
    Water,
    Skin,
    Hair,
    Eye,
    Paint,
    Terrain,
    Vegetation,
    Emissive,
}

public enum TextureRole : byte
{
    Albedo,
    Normal,
    Specular,
    MetalRoughness,
    Detail,
    Mask,
    Emissive,
    TintPalette,
    Lookup,
    TerrainLayer,
    Other,
}

public readonly record struct MaterialTexture(TextureRole Role, uint Slot, string? Name, ulong Hash, int Layer = 0);

public sealed record Material
{
    public required uint EffectHash { get; init; }
    public string? EffectName { get; init; }
    public ShadingModel Shading { get; init; }
    public IReadOnlyDictionary<uint, float[]> Parameters { get; init; } = new Dictionary<uint, float[]>();
    public IReadOnlyList<MaterialTexture> Textures { get; init; } = [];

    public MaterialTexture? Texture(TextureRole role, int layer = 0)
    {
        foreach (var t in Textures)
            if (t.Role == role && t.Layer == layer)
                return t;
        return null;
    }

    public float[]? Parameter(uint hash) => Parameters.GetValueOrDefault(hash);
}
