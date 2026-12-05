/* RAGEFORGE - Render Material */

using System.Numerics;

namespace RageForge.Render;

public enum ShadingModel
{
    Default,
    MetalRough,
    Skin,
    Cornea,
    Strand,
}

public enum AlphaMode
{
    Opaque,
    Cutout,
    Coverage,
    Blend,
}

public readonly record struct SurfaceLook(int Model, int Surface, Vector4 Sheen, Vector4 Coat, Vector4 Lobes, Vector4 Scatter, Vector4 Glow)
{
    public static readonly SurfaceLook None = new(-1, 0, Vector4.Zero, Vector4.Zero, Vector4.Zero, Vector4.Zero, Vector4.One);

    public bool Known => Model >= 0;
}

public sealed record PaintLook(float Metal, float Roughness, float ClearCoat, float ClearCoatRoughness, float FlakeCoverage, float FlakeSize,
    float FlakeOrientation, float FilmThickness, float FilmIor, float Sheen, float Wear)
{
    public bool Painted { get; init; } = true;
    public Func<double, Vector3[]>? Lamps { get; init; }
}

public sealed record PaintOverrideLook(Vector3? Colour, PaintLook? Finish, float Wear)
{
    public bool Lights { get; init; }
    public bool ConfigWear { get; init; } = true;
    public float Primer { get; init; }
}

public sealed record PartWearLook(RenderTexture Table, RenderTexture? Mask, RenderTexture? Primer, RenderTexture? Detail, bool Levels)
{
    public RenderTexture? Dust { get; init; }
    public RenderTexture? Material { get; init; }

    public static float Code(PartWearLook wear, PaintOverrideLook? over) =>
        (over?.ConfigWear ?? true) && wear.Levels ? -1f - Math.Clamp(over?.Primer ?? 0f, 0f, 1f) : Math.Clamp(over?.Wear ?? 0f, 0f, 1f);
}

public sealed record StrandLook(bool Ramped, bool StandardBsdf, float FresnelScale, Vector3 Centre, Func<float, int, int>? Indices)
{
    public Func<float, int, int>? ShadowIndices { get; init; }
    public Func<float, int, int>? DepthIndices { get; init; }
}

public sealed class RenderMaterial
{
    public RenderTexture? Albedo { get; init; }
    public RenderTexture? Normal { get; init; }
    public RenderTexture? Specular { get; init; }
    public RenderTexture? DetailRegion { get; init; }
    public RenderTexture? DetailNormal { get; init; }
    public RenderTexture? DetailControl { get; init; }
    public RenderTexture? Weave { get; init; }
    public ShadingModel Shading { get; init; }
    public AlphaMode Alpha { get; init; }
    public bool Decal { get; init; }
    public float Bumpiness { get; init; } = 1f;
    public float SpecularIntensity { get; init; }
    public float Emissive { get; init; }
    public Vector4 DetailSettings { get; init; }
    public Vector4 WeaveSettings { get; init; }
    public Vector4 Sheen { get; init; }
    public float SheenRoughness { get; init; }
    public SurfaceLook Look { get; init; } = SurfaceLook.None;
    public byte TextureGap { get; init; }
    public RenderTexture? TerrainMask { get; init; }
    public RenderTexture?[] TerrainLayers { get; init; } = [];
    public PaintLook? Paint { get; init; }
    public PartWearLook? Wear { get; init; }
    public StrandLook? Strand { get; init; }
}
