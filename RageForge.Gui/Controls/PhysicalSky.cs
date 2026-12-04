/* RAGEFORGE - Physical Sky */

using System;
using System.Numerics;
using RageForge.Core.Lighting;

namespace RageForge.Gui.Controls;

public readonly record struct SkyMedium(
    Vector3 Rayleigh,
    float RayleighHeight,
    Vector3 Mie,
    float MieHeight,
    Vector3 MieAbsorption,
    float MieAnisotropy,
    Vector3 Ozone,
    float OzoneWidth,
    Vector4 OzoneShape,
    float PlanetRadius,
    float TopRadius,
    float MultipleScattering)
{
    private const float RayleighPerUnit = 0.0331f / 0.9134f;
    private const float MiePerUnit = 0.003996f / 0.5767f;
    private const float MieAbsorptionPerUnit = 0.000444f / 0.5767f;
    private const float OzonePerUnit = 0.001881f / 0.9434f;

    public static readonly SkyMedium Earth = new(
        new Vector3(0.1601f, 0.3741f, 0.9134f) * RayleighPerUnit, 8f,
        new Vector3(0.5767f) * MiePerUnit, 1.2f,
        new Vector3(0.5767f) * MieAbsorptionPerUnit, 0.8f,
        new Vector3(0.3262f, 0.9434f, 0.0427f) * OzonePerUnit, 25f,
        new Vector4(1f / 15f, -2f / 3f, -1f / 15f, 8f / 3f),
        6360f, 6460f, 1f);

    public static SkyMedium From(Timecycle cycle, double hours)
    {
        float Get(string name, float fallback) => cycle.Has(name) ? cycle.Value(name, hours) : fallback;
        Vector3 Rgb(string prefix, Vector3 fallback) => cycle.Has(prefix + "_r") ? Vector3.Max(cycle.Colour(prefix, hours), Vector3.Zero) : fallback;
        var e = Earth;
        float radius = Math.Clamp(Get("sky_new_planet_radius", 6360f), 100f, 100000f);
        return new SkyMedium(
            Rgb("sky_new_ray_scattering_col", new Vector3(0.1601f, 0.3741f, 0.9134f)) * RayleighPerUnit * Get("sky_new_ray_scattering_intensity", 1f),
            Math.Clamp(Get("sky_new_ray_density_scale", 8f), 0.1f, 100f),
            Rgb("sky_new_mie_scattering_col", new Vector3(0.5767f)) * MiePerUnit * Get("sky_new_mie_scattering_intensity", 1f),
            Math.Clamp(Get("sky_new_mie_density_scale", 1.2f), 0.05f, 100f),
            Rgb("sky_new_mie_absorption_col", new Vector3(0.5767f)) * MieAbsorptionPerUnit * Get("sky_new_mie_absorption_intensity", 1f),
            Math.Clamp(Get("sky_new_mie_phase_eccentricity", 0.8f), 0f, 0.98f),
            Rgb("sky_new_ozo_extinction_col", new Vector3(0.3262f, 0.9434f, 0.0427f)) * OzonePerUnit * Get("sky_new_ozo_extinction_intensity", 1f),
            Math.Max(Get("sky_new_ozo_0_width", 25f), 0.1f),
            new Vector4(Get("sky_new_ozo_0_linear", e.OzoneShape.X), Get("sky_new_ozo_0_constant", e.OzoneShape.Y), Get("sky_new_ozo_1_linear", e.OzoneShape.Z), Get("sky_new_ozo_1_constant", e.OzoneShape.W)),
            radius,
            radius + Math.Clamp(Get("sky_new_karman_line", 100f), 1f, 1000f),
            Math.Clamp(Get("sky_new_intensity_multiscattering", 1f), 0f, 4f));
    }
}

public sealed class PhysicalSky
{
    private const int TransmittanceSteps = 24;
    private const int ViewSteps = 24;
    private const int MultiSize = 16;
    private const int MultiDirections = 8;
    public const float GroundAlbedo = 0.3f;

    private readonly SkyMedium _m;
    private readonly Vector3[] _multi = new Vector3[MultiSize * MultiSize];

    public PhysicalSky(SkyMedium medium)
    {
        _m = medium;
        BuildMulti();
    }

    public SkyMedium Medium => _m;

    private void Sample(float h, out Vector3 rayleigh, out Vector3 mie, out Vector3 extinction)
    {
        h = MathF.Max(h, 0f);
        float dr = MathF.Exp(-h / _m.RayleighHeight);
        float dm = MathF.Exp(-h / _m.MieHeight);
        float dz = h < _m.OzoneWidth ? _m.OzoneShape.X * h + _m.OzoneShape.Y : _m.OzoneShape.Z * h + _m.OzoneShape.W;
        dz = Math.Clamp(dz, 0f, 1f);
        rayleigh = _m.Rayleigh * dr;
        mie = _m.Mie * dm;
        extinction = rayleigh + mie + _m.MieAbsorption * dm + _m.Ozone * dz;
    }

    private static float Exit(float r, float mu, float radius)
    {
        float d = r * r * (mu * mu - 1f) + radius * radius;
        return d < 0f ? -1f : -r * mu + MathF.Sqrt(d);
    }

    private float GroundDistance(float r, float mu)
    {
        float d = r * r * (mu * mu - 1f) + _m.PlanetRadius * _m.PlanetRadius;
        if (mu >= 0f || d < 0f) return -1f;
        float t = -r * mu - MathF.Sqrt(d);
        return t > 0f ? t : -1f;
    }

    public Vector3 Transmittance(float r, float mu)
    {
        if (GroundDistance(r, mu) > 0f) return Vector3.Zero;
        float length = MathF.Max(Exit(r, mu, _m.TopRadius), 0f);
        float ds = length / TransmittanceSteps;
        var depth = Vector3.Zero;
        for (int i = 0; i < TransmittanceSteps; i++)
        {
            float s = (i + 0.5f) * ds;
            float rs = MathF.Sqrt(r * r + s * s + 2f * r * mu * s);
            Sample(rs - _m.PlanetRadius, out _, out _, out var ext);
            depth += ext * ds;
        }
        return Exp(-depth);
    }

    private static Vector3 Exp(Vector3 v) => new(MathF.Exp(v.X), MathF.Exp(v.Y), MathF.Exp(v.Z));

    private static float RayleighPhase(float c) => 3f / (16f * MathF.PI) * (1f + c * c);

    private static float MiePhase(float c, float g)
    {
        float g2 = g * g;
        float k = 3f / (8f * MathF.PI) * (1f - g2) / (2f + g2);
        return k * (1f + c * c) / MathF.Pow(MathF.Max(1f + g2 - 2f * g * c, 1e-4f), 1.5f);
    }

    private static IEnumerable<Vector3> SphereDirections(int n)
    {
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                float z = 1f - 2f * (i + 0.5f) / n;
                float phi = MathF.Tau * (j + 0.5f) / n;
                float s = MathF.Sqrt(MathF.Max(1f - z * z, 0f));
                yield return new Vector3(s * MathF.Cos(phi), z, s * MathF.Sin(phi));
            }
    }

    private void BuildMulti()
    {
        var dirs = SphereDirections(MultiDirections).ToArray();
        float isotropic = 1f / (4f * MathF.PI);
        System.Threading.Tasks.Parallel.For(0, MultiSize * MultiSize, cell =>
            {
                int x = cell % MultiSize, y = cell / MultiSize;
                float muS = (x + 0.5f) / MultiSize * 2f - 1f;
                float r = _m.PlanetRadius + (y + 0.5f) / MultiSize * (_m.TopRadius - _m.PlanetRadius);
                var light = new Vector3(MathF.Sqrt(MathF.Max(1f - muS * muS, 0f)), muS, 0f);
                var second = Vector3.Zero;
                var transfer = Vector3.Zero;
                foreach (var d in dirs)
                {
                    float mu = d.Y;
                    float ground = GroundDistance(r, mu);
                    float length = ground > 0f ? ground : MathF.Max(Exit(r, mu, _m.TopRadius), 0f);
                    const int steps = 12;
                    float ds = length / steps;
                    var throughput = Vector3.One;
                    for (int i = 0; i < steps; i++)
                    {
                        float s = (i + 0.5f) * ds;
                        var p = new Vector3(0f, r, 0f) + d * s;
                        float rs = p.Length();
                        var up = p / rs;
                        Sample(rs - _m.PlanetRadius, out var sr, out var sm, out var ext);
                        var scat = sr + sm;
                        var step = Exp(-ext * ds);
                        var integral = new Vector3(
                            ext.X > 0f ? (1f - step.X) / ext.X : ds,
                            ext.Y > 0f ? (1f - step.Y) / ext.Y : ds,
                            ext.Z > 0f ? (1f - step.Z) / ext.Z : ds);
                        var sun = Transmittance(rs, Vector3.Dot(up, light));
                        second += throughput * scat * sun * isotropic * integral;
                        transfer += throughput * scat * integral;
                        throughput *= step;
                    }
                    if (ground > 0f)
                    {
                        var p = new Vector3(0f, r, 0f) + d * ground;
                        var up = Vector3.Normalize(p);
                        float mul = Vector3.Dot(up, light);
                        second += throughput * Transmittance(_m.PlanetRadius, mul) * MathF.Max(mul, 0f) * GroundAlbedo / MathF.PI;
                    }
                }
                second /= dirs.Length;
                transfer /= dirs.Length;
                var f = Vector3.Min(transfer, new Vector3(0.99f));
                _multi[y * MultiSize + x] = second / (Vector3.One - f) * _m.MultipleScattering;
            });
    }

    private Vector3 Multi(float r, float muS)
    {
        float fx = Math.Clamp((muS * 0.5f + 0.5f) * MultiSize - 0.5f, 0f, MultiSize - 1f);
        float fy = Math.Clamp((r - _m.PlanetRadius) / (_m.TopRadius - _m.PlanetRadius) * MultiSize - 0.5f, 0f, MultiSize - 1f);
        int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, MultiSize - 1), y1 = Math.Min(y0 + 1, MultiSize - 1);
        float tx = fx - x0, ty = fy - y0;
        var a = Vector3.Lerp(_multi[y0 * MultiSize + x0], _multi[y0 * MultiSize + x1], tx);
        var b = Vector3.Lerp(_multi[y1 * MultiSize + x0], _multi[y1 * MultiSize + x1], tx);
        return Vector3.Lerp(a, b, ty);
    }

    public Vector3 Radiance(Vector3 d, Vector3 light, float altitudeKm)
    {
        float r = _m.PlanetRadius + Math.Clamp(altitudeKm, 0.001f, _m.TopRadius - _m.PlanetRadius - 0.01f);
        float mu = d.Y;
        float ground = GroundDistance(r, mu);
        float length = ground > 0f ? ground : MathF.Max(Exit(r, mu, _m.TopRadius), 0f);
        float ds = length / ViewSteps;
        float c = Vector3.Dot(d, light);
        float pr = RayleighPhase(c), pm = MiePhase(c, _m.MieAnisotropy);
        var throughput = Vector3.One;
        var sum = Vector3.Zero;
        for (int i = 0; i < ViewSteps; i++)
        {
            float s = (i + 0.5f) * ds;
            var p = new Vector3(0f, r, 0f) + d * s;
            float rs = p.Length();
            var up = p / rs;
            float muL = Vector3.Dot(up, light);
            Sample(rs - _m.PlanetRadius, out var sr, out var sm, out var ext);
            var step = Exp(-ext * ds);
            var integral = new Vector3(
                ext.X > 0f ? (1f - step.X) / ext.X : ds,
                ext.Y > 0f ? (1f - step.Y) / ext.Y : ds,
                ext.Z > 0f ? (1f - step.Z) / ext.Z : ds);
            var single = (sr * pr + sm * pm) * Transmittance(rs, muL);
            var multiple = (sr + sm) * Multi(rs, muL);
            sum += throughput * (single + multiple) * integral;
            throughput *= step;
        }
        if (ground > 0f)
        {
            var p = new Vector3(0f, r, 0f) + d * ground;
            float mul = Vector3.Dot(Vector3.Normalize(p), light);
            sum += throughput * Transmittance(_m.PlanetRadius, mul) * MathF.Max(mul, 0f) * GroundAlbedo / MathF.PI;
        }
        return sum;
    }

    public const int MultiTableSize = MultiSize;

    public float[] TransmittanceTable(int width, int height)
    {
        var data = new float[width * height * 4];
        System.Threading.Tasks.Parallel.For(0, height, y =>
        {
            float v = (y + 0.5f) / height;
            float r = _m.PlanetRadius + v * v * (_m.TopRadius - _m.PlanetRadius);
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width * 2f - 1f;
                float mu = MathF.Sign(u) * u * u;
                var t = Transmittance(r, mu);
                int o = (y * width + x) * 4;
                data[o] = t.X;
                data[o + 1] = t.Y;
                data[o + 2] = t.Z;
                data[o + 3] = 1f;
            }
        });
        return data;
    }

    public float[] MultiTable()
    {
        var data = new float[MultiSize * MultiSize * 4];
        for (int i = 0; i < _multi.Length; i++)
        {
            data[4 * i] = _multi[i].X;
            data[4 * i + 1] = _multi[i].Y;
            data[4 * i + 2] = _multi[i].Z;
            data[4 * i + 3] = 1f;
        }
        return data;
    }

    public static bool Close(SkyMedium a, SkyMedium b)
    {
        static bool Near(float x, float y) => MathF.Abs(x - y) <= 0.02f * MathF.Max(MathF.Abs(x), MathF.Abs(y)) + 1e-7f;
        static bool NearV(Vector3 x, Vector3 y) => Near(x.X, y.X) && Near(x.Y, y.Y) && Near(x.Z, y.Z);
        return NearV(a.Rayleigh, b.Rayleigh) && Near(a.RayleighHeight, b.RayleighHeight) && NearV(a.Mie, b.Mie) && Near(a.MieHeight, b.MieHeight)
            && NearV(a.MieAbsorption, b.MieAbsorption) && Near(a.MieAnisotropy, b.MieAnisotropy) && NearV(a.Ozone, b.Ozone) && Near(a.OzoneWidth, b.OzoneWidth)
            && Near(a.PlanetRadius, b.PlanetRadius) && Near(a.TopRadius, b.TopRadius) && Near(a.MultipleScattering, b.MultipleScattering);
    }

    public static float[] ShBasis(Vector3 d) =>
    [
        0.282095f,
        0.488603f * d.Y, 0.488603f * d.Z, 0.488603f * d.X,
        1.092548f * d.X * d.Y, 1.092548f * d.Y * d.Z, 0.315392f * (3f * d.Z * d.Z - 1f), 1.092548f * d.X * d.Z, 0.546274f * (d.X * d.X - d.Y * d.Y),
    ];

    public Vector3[] RadianceSh(Vector3 sun, float sunWeight, Vector3 moon, float moonWeight, float altitudeKm, int resolution = 16)
    {
        var sh = new Vector3[9];
        int count = 0;
        foreach (var d in SphereDirections(resolution))
        {
            var l = Radiance(d, sun, altitudeKm) * sunWeight;
            if (moonWeight > 0f) l += Radiance(d, moon, altitudeKm) * moonWeight;
            var basis = ShBasis(new Vector3(d.X, d.Z, d.Y));
            for (int k = 0; k < 9; k++) sh[k] += l * basis[k];
            count++;
        }
        float w = 4f * MathF.PI / count;
        for (int k = 0; k < 9; k++) sh[k] *= w;
        return sh;
    }

    public static Vector3 EvaluateIrradiance(Vector3[] sh, Vector3 n)
    {
        var b = ShBasis(new Vector3(n.X, n.Z, n.Y));
        float[] band = [MathF.PI, 2f * MathF.PI / 3f, 2f * MathF.PI / 3f, 2f * MathF.PI / 3f, MathF.PI / 4f, MathF.PI / 4f, MathF.PI / 4f, MathF.PI / 4f, MathF.PI / 4f];
        var e = Vector3.Zero;
        for (int k = 0; k < 9; k++) e += sh[k] * b[k] * band[k];
        return Vector3.Max(e, Vector3.Zero) / MathF.PI;
    }
}
