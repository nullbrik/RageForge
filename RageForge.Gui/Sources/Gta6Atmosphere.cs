/* RAGEFORGE - GTA VI Atmosphere */

using System;
using System.Numerics;
using RageForge.Core.Lighting;
using RageForge.Gui.Controls;

namespace RageForge.Gui.Sources;

public static class Gta6Atmosphere
{
    private const string FogDensityName = "local_atmosphere_fog_density";
    private const float MinimumFog = 1e-4f;
    private const string FogHeightName = "local_atmosphere_fog_height";
    private const string FogFalloffName = "local_atmosphere_fog_falloff";

    public static Atmosphere From(Timecycle cycle, Timecycle reference, double hours)
    {
        var baseline = Atmosphere.At(hours);
        float Ratio(string name)
        {
            if (!cycle.Has(name) || !reference.Has(name)) return 1f;
            float r = reference.Value(name, hours);
            return r > 1e-4f ? Math.Clamp(cycle.Value(name, hours) / r, 0f, 3f) : 1f;
        }
        var sunTint = Hue(cycle.Colour("light_dir_col", hours) * cycle.Colour("sky_scattering_sun_col", hours));
        var skyTint = Hue(cycle.Colour("sky_scattering_sky_col", hours));
        float sun = Ratio("light_dir_mult") * Ratio("sky_scattering_sun_intensity_multiplier");
        float strength = MathF.Max(baseline.LightColor.X, MathF.Max(baseline.LightColor.Y, baseline.LightColor.Z));
        return baseline with
        {
            LightColor = sunTint * strength * sun,
            SunColor = baseline.SunColor * sunTint,
            Zenith = baseline.Zenith * skyTint,
            Horizon = baseline.Horizon * skyTint,
            SkyAmbient = baseline.SkyAmbient * Hue(cycle.Colour("ambient_sky_color_mult", hours)) * Ratio("ambient_sky_intensity"),
            GroundAmbient = baseline.GroundAmbient * Ratio("ambient_bounce_intensity"),
            HdrScale = baseline.Night,
            CloudCover = Math.Clamp(cycle.HighLevel("cloud_cover") ?? 0f, 0f, 1f),
            FogDensity = cycle.Has(FogDensityName) ? MathF.Max(cycle.Value(FogDensityName, hours), MinimumFog) : baseline.FogDensity,
            Medium = SkyMedium.From(cycle, hours),
            FogHeight = cycle.Has(FogHeightName) ? cycle.Value(FogHeightName, hours) : 0f,
            FogFalloff = cycle.Has(FogFalloffName) ? MathF.Max(cycle.Value(FogFalloffName, hours), 0f) : 0f,
        };
    }

    private static Vector3 Hue(Vector3 c)
    {
        c = Vector3.Max(c, Vector3.Zero);
        float max = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        return max > 1e-4f ? c / max : Vector3.One;
    }
}
