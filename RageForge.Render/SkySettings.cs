/* RAGEFORGE - Sky Settings */

using System.Numerics;

namespace RageForge.Render;

public sealed record SkyMediumData(Vector4 Rayleigh, Vector4 Mie, Vector4 MieExtra, Vector4 Ozone, Vector4 OzoneShape, Vector4 Planet);

public sealed record SkyTables(float[] Transmittance, int TransmittanceWidth, int TransmittanceHeight, float[] Multi, int MultiSize)
{
    public object Identity { get; init; } = new();
}

public sealed record PhysicalSkyData
{
    public required SkyTables Tables { get; init; }
    public required SkyMediumData Medium { get; init; }
    public required Vector3[] Sh { get; init; }
    public Vector3 SunDirection { get; init; } = Vector3.UnitY;
    public Vector3 MoonDirection { get; init; } = Vector3.UnitY;
    public float MoonWeight { get; init; } = 0.03f;
    public Vector3 SunGlow { get; init; }
    public float Norm { get; init; } = 1f;
    public float Night { get; init; }
    public float CloudCover { get; init; }
    public bool DrawBackground { get; init; } = true;
}

public sealed record GradientSkyData(Vector3 Sun, Vector3 SunColour, Vector3 Zenith, Vector3 Horizon, float Night, float CloudCover);

public sealed record SkySettings
{
    public Vector3 KeyDirection { get; init; } = Vector3.Normalize(new Vector3(0.45f, 0.75f, 0.35f));
    public Vector3 KeyColour { get; init; } = new(1f, 0.95f, 0.88f);
    public Vector3 FillDirection { get; init; } = Vector3.UnitY;
    public float FillStrength { get; init; }
    public Vector3 SkyAmbient { get; init; } = new(0.30f, 0.33f, 0.38f);
    public Vector3 GroundAmbient { get; init; } = new(0.16f, 0.15f, 0.14f);
    public Vector3 Background { get; init; } = new(0.11f, 0.11f, 0.125f);
    public bool Studio { get; init; } = true;
    public PhysicalSkyData? Physical { get; init; }
    public GradientSkyData? Gradient { get; init; }
    public Vector3 FogColour { get; init; }
    public float FogDensity { get; init; }
    public float FogHeight { get; init; }
    public float FogFalloff { get; init; }
}
