/* RAGEFORGE - GTA V Atmosphere */

using System.Numerics;
using RageForge.Gta5.Maps;
using RageForge.Gui.Controls;

namespace RageForge.Gui.Sources;

public static class Gta5Atmosphere
{
    private const float Adaptation = 0.6f;
    private const float LightScale = 0.145f;
    private const float AmbientScale = 0.2f;
    private const float SkyScale = 0.17f;
    private const float FogReference = 5f;
    private const float AdaptedKey = 1.1f;
    private const float MaxAdaptation = 3f;

    public static Atmosphere From(Gta5Timecycle cycle, double hours)
    {
        var baseline = Atmosphere.At(hours);
        float sky = Adapt(cycle.Value("sky_hdr", hours)) * SkyScale;
        var zenith = Positive(cycle.Colour("sky_zenith_col", hours)) * sky;
        var horizon = Positive(cycle.Colour("sky_azimuth_east_col", hours)) * sky;
        var light = Positive(cycle.Colour("light_dir_col", hours)) * Adapt(cycle.Value("light_dir_mult", hours)) * LightScale;
        var up = Positive(cycle.Colour("light_natural_amb_up_col", hours)) * Adapt(cycle.Value("light_natural_amb_up_intensity", hours)) * AmbientScale;
        var down = Positive(cycle.Colour("light_natural_amb_down_col", hours)) * Adapt(cycle.Value("light_natural_amb_down_intensity", hours)) * AmbientScale;
        float key = Luminance(light) * 0.5f + Luminance(up);
        float adapt = Math.Clamp(AdaptedKey / MathF.Max(key, 1e-3f), 1f, MaxAdaptation);
        light *= adapt;
        up *= adapt;
        down *= adapt;
        zenith *= MathF.Sqrt(adapt);
        horizon *= MathF.Sqrt(adapt);
        float fog = cycle.Has("fog_density") ? Math.Clamp(cycle.Value("fog_density", hours) / FogReference, 0.3f, 8f) : 1f;
        return baseline with
        {
            LightColor = light,
            Zenith = zenith,
            Horizon = horizon,
            SkyAmbient = up,
            GroundAmbient = down,
            FogDensity = baseline.FogDensity * fog,
        };
    }

    private static float Adapt(float value) => MathF.Pow(MathF.Max(value, 0f), Adaptation);

    private static Vector3 Positive(Vector3 v) => Vector3.Max(v, Vector3.Zero);

    private static float Luminance(Vector3 c) => c.X * 0.2126f + c.Y * 0.7152f + c.Z * 0.0722f;
}
