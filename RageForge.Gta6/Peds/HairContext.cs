/* RAGEFORGE - Hair Context */

using System.Numerics;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Peds;

public enum HairContextKind
{
    Dry,
    Wet,
    UnderWater,
    Messy,
    UpsideDown,
    Worn,
    Windy,
}

public readonly record struct Affine(float Multiply, float Add)
{
    public static readonly Affine Identity = new(1, 0);

    public float Apply(float v) => v * Multiply + Add;

    public bool IsIdentity => MathF.Abs(Multiply - 1) <= 1e-4f && MathF.Abs(Add) <= 1e-5f;
}

public sealed record StrandContext(string Name)
{
    public static readonly StrandContext Neutral = new("Default_NoChange");

    public Affine LinearDensity { get; init; } = Affine.Identity;
    public Affine CollisionFriction { get; init; } = Affine.Identity;
    public Affine SimulationThickness { get; init; } = Affine.Identity;
    public Affine FtlDamping { get; init; } = Affine.Identity;
    public Affine VelocityDamping { get; init; } = Affine.Identity;
    public Affine VelocityClamping { get; init; } = Affine.Identity;
    public Affine HalfAirDrag { get; init; } = Affine.Identity;
    public Affine AirOcclusion { get; init; } = Affine.Identity;
    public Affine AirTurbulence { get; init; } = Affine.Identity;
    public Affine MaxSoftness { get; init; } = Affine.Identity;
    public Affine MaxLocalSoftness { get; init; } = Affine.Identity;
    public float StyleScale { get; init; } = 1;
    public float FlyawayClumpBias { get; init; }
    public Vector2 ClumpProfile { get; init; } = Vector2.One;
    public Affine ClumpRadiusLength { get; init; } = Affine.Identity;
    public Affine ClumpRadiusWidth { get; init; } = Affine.Identity;
    public Affine ClumpDirectionRandomness { get; init; } = Affine.Identity;
    public Affine ClumpCurlAmplitude { get; init; } = Affine.Identity;
    public Affine ClumpCurlFrequency { get; init; } = Affine.Identity;
    public Affine ClumpCurlFrizzStart { get; init; } = Affine.Identity;
    public Affine ClumpFrizzAmplitude { get; init; } = Affine.Identity;
    public Affine ClumpFrizzFrequency { get; init; } = Affine.Identity;
    public Affine FlyawayDirectionRandomness { get; init; } = Affine.Identity;
    public Affine FlyawayCurlAmplitude { get; init; } = Affine.Identity;
    public Affine FlyawayCurlFrequency { get; init; } = Affine.Identity;
    public Affine FlyawayCurlFrizzStart { get; init; } = Affine.Identity;
    public Affine FlyawayFrizzAmplitude { get; init; } = Affine.Identity;
    public Affine FlyawayFrizzFrequency { get; init; } = Affine.Identity;

    public bool Styled =>
        MathF.Abs(StyleScale - 1) > 1e-4f || MathF.Abs(FlyawayClumpBias) > 1e-4f || MathF.Abs(ClumpProfile.X - 1) > 1e-4f
        || !ClumpRadiusLength.IsIdentity || !ClumpRadiusWidth.IsIdentity || !ClumpDirectionRandomness.IsIdentity || !ClumpCurlAmplitude.IsIdentity
        || !ClumpFrizzAmplitude.IsIdentity || !FlyawayDirectionRandomness.IsIdentity || !FlyawayCurlAmplitude.IsIdentity || !FlyawayFrizzAmplitude.IsIdentity;

    public static StrandContext From(HairContextSetup setup)
    {
        Affine A(string name) => setup.Modifiers.TryGetValue(name, out var m) ? new Affine(m.Multiply, m.Add) : Affine.Identity;
        return new StrandContext(setup.Name)
        {
            LinearDensity = A("LinearDensity"),
            CollisionFriction = A("CollisionFriction"),
            SimulationThickness = A("SimulationThickness"),
            FtlDamping = A("FtlDamping"),
            VelocityDamping = A("VelocityDamping"),
            VelocityClamping = A("VelocityClamping"),
            HalfAirDrag = A("HalfAirDragCoeff"),
            AirOcclusion = A("AirOcclusionStrength"),
            AirTurbulence = A("AirTurbulenceScale"),
            MaxSoftness = A("MaxSoftnessCompliance"),
            MaxLocalSoftness = A("MaxLocalSoftnessCompliance"),
            StyleScale = setup.Value("StyleScale", 1),
            FlyawayClumpBias = setup.Value("FlyawayClumpBias", 0),
            ClumpProfile = setup.Modifiers.TryGetValue("ClumpProfileMultiplier", out var p) ? new Vector2(p.Multiply, p.Add) : Vector2.One,
            ClumpRadiusLength = A("ClumpRadiusLengthMultiplier"),
            ClumpRadiusWidth = A("ClumpRadiusWidthMultiplier"),
            ClumpDirectionRandomness = A("ClumpDirectionRandomness"),
            ClumpCurlAmplitude = A("ClumpCurlAmplitude"),
            ClumpCurlFrequency = A("ClumpCurlFrequency"),
            ClumpCurlFrizzStart = A("ClumpCurlFrizzStart"),
            ClumpFrizzAmplitude = A("ClumpFrizzAmplitude"),
            ClumpFrizzFrequency = A("ClumpFrizzFrequency"),
            FlyawayDirectionRandomness = A("FlyawayDirectionRandomness"),
            FlyawayCurlAmplitude = A("FlyawayCurlAmplitude"),
            FlyawayCurlFrequency = A("FlyawayCurlFrequency"),
            FlyawayCurlFrizzStart = A("FlyawayCurlFrizzStart"),
            FlyawayFrizzAmplitude = A("FlyawayFrizzAmplitude"),
            FlyawayFrizzFrequency = A("FlyawayFrizzFrequency"),
        };
    }

    public static int? Slot(HairContextKind kind) => kind switch
    {
        HairContextKind.Wet => 0,
        HairContextKind.UnderWater => 1,
        HairContextKind.Messy => 2,
        HairContextKind.UpsideDown => 3,
        HairContextKind.Worn => 4,
        HairContextKind.Windy => 5,
        _ => null,
    };

    public static string? SetupName(HairContextKind kind, bool animal) => (kind, animal) switch
    {
        (HairContextKind.Wet, false) => "Default_Wet_Standard",
        (HairContextKind.Wet, true) => "Fur_Default_Wet_Standard",
        (HairContextKind.Windy, false) => "Default_Wind_Standard",
        (HairContextKind.Windy, true) => "Fur_Default_Wind_Standard",
        (HairContextKind.Messy, false) => "Default_Messy_Standard",
        (HairContextKind.Messy, true) => "Fur_Default_Messy_Standard",
        (HairContextKind.UnderWater, false) => "Default_UnderWater_Standard",
        (HairContextKind.UnderWater, true) => "Fur_Default_UnderWater_Standard",
        (HairContextKind.UpsideDown, false) => "Default_UpsideDown_Standard",
        (HairContextKind.UpsideDown, true) => "Default_UpsideDown_MidLength",
        _ => null,
    };

    public static StrandContext Resolve(HairStrandTables? tables, uint groomPreset, HairContextKind kind, bool animal)
    {
        if (tables is null || Slot(kind) is not { } slot) return Neutral;
        if (tables.Context(groomPreset, slot) is { } own) return From(own);
        return SetupName(kind, animal) is { } name && tables.Context(HairStrandTables.NameHash(name), slot) is { } fallback ? From(fallback) : Neutral;
    }
}

public sealed class StrandMaterialMap
{
    private readonly int _width;
    private readonly int _height;
    private readonly byte[] _rgba;

    public StrandMaterialMap(int width, int height, byte[] rgba)
    {
        if (width <= 0 || height <= 0 || rgba.Length < width * height * 4) throw new ArgumentException("material map size does not match its pixels", nameof(rgba));
        _width = width;
        _height = height;
        _rgba = rgba;
    }

    public static StrandMaterialMap? Of(DecodedTexture? texture) =>
        texture is { Width: > 0, Height: > 0 } t && t.Rgba.Length >= t.Width * t.Height * 4 ? new StrandMaterialMap((int)t.Width, (int)t.Height, t.Rgba) : null;

    public Vector4 Sample(float u, float v)
    {
        float fx = (u - MathF.Floor(u)) * _width - 0.5f, fy = (v - MathF.Floor(v)) * _height - 0.5f;
        float flx = MathF.Floor(fx), fly = MathF.Floor(fy);
        int x0 = ((int)flx % _width + _width) % _width, y0 = ((int)fly % _height + _height) % _height;
        int x1 = (x0 + 1) % _width, y1 = (y0 + 1) % _height;
        float tx = fx - flx, ty = fy - fly;
        Vector4 Px(int x, int y)
        {
            int o = (y * _width + x) * 4;
            return new Vector4(_rgba[o], _rgba[o + 1], _rgba[o + 2], _rgba[o + 3]) / 255f;
        }
        return Px(x0, y0) * ((1 - tx) * (1 - ty)) + Px(x1, y0) * (tx * (1 - ty)) + Px(x0, y1) * ((1 - tx) * ty) + Px(x1, y1) * (tx * ty);
    }

    public Vector3 Steps(float u, float v)
    {
        var c = Sample(u, v);
        float sum = c.X + c.Y + c.Z + c.W + 1.1920929e-7f;
        return new Vector3(c.X / sum, (c.X + c.Y) / sum, (c.X + c.Y + c.Z) / sum);
    }
}
