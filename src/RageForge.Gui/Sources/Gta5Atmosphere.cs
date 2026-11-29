/* RAGEFORGE - GTA V Atmosphere */

using System.Numerics;
using RageForge.Gta5.Maps;
using RageForge.Gui.Controls;

namespace RageForge.Gui.Sources;

public static class Gta5Atmosphere
{
    private const float Adaptation = 0.6f;
    private const float NoonKey = 33f;
    private const float SkyScale = 0.17f;
    private const float FogReference = 5f;
    private const float AdaptedKey = 1.1f;
    private const float MaxAdaptation = 20f;
    private const float MaxSkyAdaptation = 3f;

    private static readonly (string R, string G, string B) ZenithCol = Names("sky_zenith_col");
    private static readonly (string R, string G, string B) EastCol = Names("sky_azimuth_east_col");
    private static readonly (string R, string G, string B) LightCol = Names("light_dir_col");
    private static readonly (string R, string G, string B) UpCol = Names("light_natural_amb_up_col");
    private static readonly (string R, string G, string B) DownCol = Names("light_natural_amb_down_col");
    private static readonly (string R, string G, string B) DirAmbCol = Names("light_directional_amb_col");
    private static readonly (string R, string G, string B) ArtUpCol = Names("light_artificial_ext_up_col");
    private static readonly (string R, string G, string B) ArtDownCol = Names("light_artificial_ext_down_col");

    private static (string, string, string) Names(string prefix) => (prefix + "_r", prefix + "_g", prefix + "_b");

    private static Vector3 Colour(Gta5Timecycle cycle, (string R, string G, string B) names, double hours) =>
        cycle.Colour(names.R, names.G, names.B, hours);

    public static Atmosphere From(Gta5Timecycle cycle, double hours)
    {
        var baseline = Atmosphere.At(hours);
        float sky = Adapt(cycle.Value("sky_hdr", hours)) * SkyScale;
        var zenith = Positive(Colour(cycle, ZenithCol, hours)) * sky;
        var horizon = Positive(Colour(cycle, EastCol, hours)) * sky;
        var light = Positive(Colour(cycle, LightCol, hours)) * Positive(cycle.Value("light_dir_mult", hours));
        var up = Positive(Colour(cycle, UpCol, hours)) * Positive(cycle.Value("light_natural_amb_up_intensity", hours) * Mult(cycle, "light_natural_amb_up_intensity_mult", hours));
        var down = Positive(Colour(cycle, DownCol, hours)) * Positive(cycle.Value("light_natural_amb_down_intensity", hours));
        var dirAmb = Positive(Colour(cycle, DirAmbCol, hours))
            * Positive(cycle.Value("light_directional_amb_intensity", hours) * Mult(cycle, "light_directional_amb_intensity_mult", hours));
        var artUp = Positive(Colour(cycle, ArtUpCol, hours)) * Positive(cycle.Value("light_artificial_ext_up_intensity", hours));
        var artDown = Positive(Colour(cycle, ArtDownCol, hours)) * Positive(cycle.Value("light_artificial_ext_down_intensity", hours));
        float key = Luminance(light) * 0.5f + Luminance(up) + Luminance(dirAmb);
        float exposure = AdaptedKey / MathF.Max(key, NoonKey / MaxAdaptation);
        light *= exposure;
        up *= exposure;
        down *= exposure;
        dirAmb *= exposure;
        artUp *= exposure;
        artDown *= exposure;
        float boost = Math.Clamp(exposure * NoonKey / AdaptedKey, 1f, MaxSkyAdaptation);
        zenith *= MathF.Sqrt(boost);
        horizon *= MathF.Sqrt(boost);
        float fog = cycle.Has("fog_density") ? Math.Clamp(cycle.Value("fog_density", hours) / FogReference, 0.3f, 8f) : 1f;
        return baseline with
        {
            LightColor = light,
            Zenith = zenith,
            Horizon = horizon,
            SkyAmbient = up,
            GroundAmbient = down,
            FogDensity = baseline.FogDensity * fog,
            DirectionalAmbient = dirAmb,
            ArtificialUp = artUp,
            ArtificialDown = artDown,
            HdrScale = exposure,
        };
    }

    private static float Mult(Gta5Timecycle cycle, string name, double hours) => cycle.Has(name) ? cycle.Value(name, hours) : 1f;

    private static float Positive(float value) => MathF.Max(value, 0f);

    private static float Adapt(float value) => MathF.Pow(MathF.Max(value, 0f), Adaptation);

    private static Vector3 Positive(Vector3 v) => Vector3.Max(v, Vector3.Zero);

    private static float Luminance(Vector3 c) => c.X * 0.2126f + c.Y * 0.7152f + c.Z * 0.0722f;
}
