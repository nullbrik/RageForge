/* RAGEFORGE - Model Viewport Materials */

using System.Numerics;
using Avalonia;
using Avalonia.OpenGL;
using RageForge.Gta6.Model;

namespace RageForge.Gui.Controls;

public sealed partial class ModelViewport
{
    public static readonly StyledProperty<bool> GameMaterialsProperty =
        AvaloniaProperty.Register<ModelViewport, bool>(nameof(GameMaterials), true);

    public bool GameMaterials
    {
        get => GetValue(GameMaterialsProperty);
        set => SetValue(GameMaterialsProperty, value);
    }

    private const string LookDeclarations = """
        uniform int uLookOn;
        uniform int uLookModel;
        uniform int uLookSurface;
        uniform vec4 uLookSheen;
        uniform vec4 uLookCoat;
        uniform vec4 uLookLobes;
        uniform vec4 uLookScatter;
        uniform vec4 uLookGlow;
        uniform float uLookWet;
        vec3 surfaceColour(vec3 albedo, vec3 n, vec3 v, vec3 l, float sun, vec3 ambient);
        float surfaceAlpha(float alpha, vec3 n, vec3 v);
        float screenOcclusion(vec3 n);
        vec3 skyIrradiance(vec3 n);
        vec3 skyRadiance(vec3 d, float blur);
        float strandOpenness();
        vec3 viewModeColour(vec3 colour, vec4 base, vec3 n);

        """;

    private const string LookDefinitions = """

        vec3 lookTangent(vec3 n) {
            vec3 dp1 = dFdx(vWorld);
            vec3 dp2 = dFdy(vWorld);
            vec2 du1 = dFdx(vUv);
            vec2 du2 = dFdy(vUv);
            vec3 t = dp1 * du2.y - dp2 * du1.y;
            t -= n * dot(n, t);
            float len = length(t);
            if (len < 1e-8) {
                t = abs(n.y) < 0.99 ? cross(n, vec3(0.0, 1.0, 0.0)) : cross(n, vec3(1.0, 0.0, 0.0));
                len = max(length(t), 1e-8);
            }
            return t / len;
        }

        vec3 filmReflectance(float cosI, float microns, float filmIor, vec3 f0) {
            float nf = max(filmIor, 1.01);
            float cosT = sqrt(max(1.0 - (1.0 - cosI * cosI) / (nf * nf), 0.0));
            vec3 s = sqrt(clamp(f0, vec3(0.0), vec3(0.98)));
            vec3 nb = (1.0 + s) / max(1.0 - s, vec3(0.02));
            float r12 = (1.0 - nf) / (1.0 + nf);
            vec3 r23 = (nf - nb) / (nf + nb);
            float path = 2000.0 * nf * microns * cosT;
            vec3 sum = vec3(0.0);
            for (int k = -1; k <= 1; k++) {
                vec3 lambda = vec3(640.0, 535.0, 455.0) + float(k) * vec3(24.0, 20.0, 16.0);
                vec3 c = cos(6.2831853 * path / lambda);
                vec3 num = r12 * r12 + r23 * r23 + 2.0 * r12 * r23 * c;
                vec3 den = 1.0 + r12 * r12 * r23 * r23 + 2.0 * r12 * r23 * c;
                sum += num / max(den, vec3(1e-4));
            }
            return clamp(sum / 3.0, vec3(0.0), vec3(1.0));
        }

        vec3 spectrumColour(float w) {
            if (w < 380.0 || w > 780.0) return vec3(0.0);
            float r = exp(-pow((w - 605.0) / 52.0, 2.0)) + 0.25 * exp(-pow((w - 415.0) / 22.0, 2.0));
            float g = exp(-pow((w - 545.0) / 44.0, 2.0));
            float b = exp(-pow((w - 452.0) / 32.0, 2.0));
            return vec3(r, g, b);
        }

        float sheenDistribution(float rough, float ndh) {
            float inv = 1.0 / max(rough * rough, 0.0025);
            float s2 = max(1.0 - ndh * ndh, 1e-4);
            return (2.0 + inv) * pow(s2, 0.5 * inv) / 6.2831853;
        }

        float lookGgx(float rough, float ndh) {
            float a2 = rough * rough * rough * rough;
            float dd = ndh * ndh * (a2 - 1.0) + 1.0;
            return a2 / (3.14159 * dd * dd);
        }

        float lookSmith(float rough, float ndl, float ndv) {
            float k = (rough + 1.0) * (rough + 1.0) / 8.0;
            return (ndl / (ndl * (1.0 - k) + k)) * (ndv / (ndv * (1.0 - k) + k));
        }

        vec3 surfaceColour(vec3 albedo, vec3 n, vec3 v, vec3 l, float sun, vec3 ambient) {
            bool world = uModelSky == 0;
            vec4 sp = uMetalRough == 1 && uHasSpec == 1 ? texture(uSpecTex, vUv) : vec4(0.0, 0.75, 1.0, 1.0);
            float rough = clamp(sp.g, 0.04, 1.0);
            float metal = uMetalRough == 1 ? sp.b : 0.0;
            if (uLookSurface >= 1 && uLookSurface <= 3) rough = min(rough, uLookSurface == 3 ? 0.03 : 0.06);
            if (uLookSurface == 4) rough = min(rough, 0.45);
            float wet = uLookWet * (0.35 + 0.65 * clamp(n.y, 0.0, 1.0));
            albedo *= 1.0 - 0.35 * wet * (1.0 - metal);
            rough = mix(rough, 0.08, wet * 0.8);
            vec3 light = uLightColor.rgb * (world ? 3.14159 : 3.0);
            vec3 h = normalize(l + v);
            float ndl = max(dot(n, l), 0.0);
            float ndv = max(dot(n, v), 1e-4);
            float ndh = max(dot(n, h), 0.0);
            float vdh = max(dot(v, h), 0.0);
            rough = clamp(rough * (1.0 + uLookGlow.w * pow(1.0 - ndv, 10.0)), 0.04, 1.0);
            float aniso = clamp(uLookScatter.z, 0.0, 0.95);
            float dist;
            vec3 envNormal = n;
            vec3 tangent = vec3(0.0);
            if (aniso > 0.0 || uLookLobes.y > 0.0) tangent = lookTangent(n);
            if (aniso > 0.0) {
                vec3 b = cross(n, tangent);
                float a = rough * rough;
                float at = max(a * (1.0 + aniso), 0.002);
                float ab = max(a * (1.0 - aniso), 0.002);
                float th = dot(tangent, h) / at;
                float bh = dot(b, h) / ab;
                float dd = th * th + bh * bh + ndh * ndh;
                dist = 1.0 / (3.14159 * at * ab * dd * dd);
                vec3 bent = cross(cross(b, v), b);
                envNormal = length(bent) > 1e-5 ? normalize(mix(n, normalize(bent), aniso * 0.6)) : n;
            } else {
                dist = lookGgx(rough, ndh);
            }
            float geo = lookSmith(rough, ndl, ndv);
            float dielectric = uLookLobes.z > 0.0 ? uLookLobes.z : 0.04;
            vec3 f0 = mix(vec3(dielectric), albedo, metal);
            if (uLookCoat.z > 0.0) f0 = filmReflectance(ndv, uLookCoat.z, uLookCoat.w, f0);
            vec3 fr = f0 + (1.0 - f0) * pow(1.0 - vdh, 5.0);
            vec3 spec = dist * geo * fr / max(4.0 * ndl * ndv, 0.001);
            if (uLookLobes.y > 0.0) {
                float u = abs(dot(tangent, l + v));
                vec3 bands = spectrumColour(1250.0 * u) + 0.5 * spectrumColour(625.0 * u);
                spec += bands * (uLookLobes.y * 0.35 * geo / max(4.0 * ndl * ndv, 0.05));
            }
            vec3 kd = (1.0 - fr) * (1.0 - metal);
            float trans = uLookScatter.x;
            vec3 direct = (kd * albedo * (1.0 - 0.6 * trans) / 3.14159 + spec) * light * ndl * sun;
            if (trans > 0.0) {
                float g = clamp(uLookScatter.y, -0.95, 0.95);
                float c = dot(v, -l);
                float phase = (1.0 - g * g) / pow(max(1.0 + g * g - 2.0 * g * c, 1e-3), 1.5) / 12.566371;
                float back = max(dot(-n, l), 0.0);
                direct += kd * albedo * light * (trans * phase * (0.3 + 0.7 * back)) * mix(1.0, sun, 0.5);
            }
            vec2 et = envTable(ndv, rough);
            float eg = max(et.y, 0.001);
            vec3 reflectance = (et.x * (1.0 - f0) + et.y * f0) * (1.0 + (1.0 / eg - 1.0) * f0);
            float natural = world && uVertexAo > 0.5 && uLayers == 0 ? vTint.a : 1.0;
            float open = screenOcclusion(n);
            float specOcc = natural * (1.0 + max(0.0, 1.0 - 2.0 * rough) * (open - 1.0));
            vec3 diffuseLight = world ? ambient : skyAround(n) * open;
            vec3 env = environmentAround(reflect(-v, envNormal), rough) * (world ? 1.0 : 0.9);
            vec3 colour = direct + kd * albedo * diffuseLight + env * reflectance * specOcc;
            if (uLookLobes.x > 0.0) {
                float cone = pow(max(dot(v, l), 0.0), 12.0);
                colour += albedo * (uLookLobes.x * 0.3 * cone * ndl) * light * sun;
            }
            if (uLookSheen.w > 0.0) {
                float sd = sheenDistribution(uLookSheen.w, ndh);
                float sv = 1.0 / (4.0 * (ndl + ndv - ndl * ndv) + 1e-4);
                vec3 sheenDirect = uLookSheen.rgb * (sd * sv * ndl) * light * sun;
                vec3 sheenAmbient = uLookSheen.rgb * (0.2 + 0.8 * pow(1.0 - ndv, 3.0)) * diffuseLight * 0.5;
                float smax = max(uLookSheen.r, max(uLookSheen.g, uLookSheen.b));
                colour = colour * (1.0 - 0.25 * clamp(smax, 0.0, 1.0)) + sheenDirect + sheenAmbient;
            }
            if (uLookCoat.x > 0.0) {
                float cr = clamp(uLookCoat.y, 0.03, 1.0);
                float cf = 0.04 + 0.96 * pow(1.0 - vdh, 5.0);
                vec3 coatDirect = vec3(lookGgx(cr, ndh) * lookSmith(cr, ndl, ndv) * cf / max(4.0 * ndl * ndv, 0.001)) * light * ndl * sun;
                float cfv = 0.04 + (max(1.0 - cr, 0.04) - 0.04) * pow(1.0 - ndv, 5.0);
                vec3 coatEnv = environmentAround(reflect(-v, n), cr) * cfv * specOcc;
                colour = colour * (1.0 - uLookCoat.x * cfv) + uLookCoat.x * (coatDirect + coatEnv);
            }
            return colour + albedo * uEmissive * (uLookGlow.rgb - vec3(1.0));
        }

        float surfaceAlpha(float alpha, vec3 n, vec3 v) {
            if (uLookSurface < 1 || uLookSurface > 3) return alpha;
            float f = 0.04 + 0.96 * pow(1.0 - max(dot(n, v), 0.0), 5.0);
            float a = alpha + (1.0 - alpha) * f;
            return uLookScatter.w > 0.0 ? mix(a, max(a, 0.6), uLookScatter.w) : a;
        }

        """;

    private int _uLookOn, _uLookModel, _uLookSurface, _uLookSheen, _uLookCoat, _uLookLobes, _uLookScatter, _uLookGlow, _uLookWet;
    private MaterialLook? _boundLook;

    private static string LookShader(string header) => header + Finish + LookDeclarations + SkyLightDeclarations + OcclusionDeclarations + ViewDeclarations + FogDeclarations + TerrainDeclarations + WithPaint(FragmentShader) + LookDefinitions + SkyLightDefinitions + OcclusionDefinitions + ViewDefinitions + FogDefinitions + TerrainDefinitions;

    private void LocateLook(GlInterface gl)
    {
        _uLookOn = gl.GetUniformLocationString(_program, "uLookOn");
        _uLookModel = gl.GetUniformLocationString(_program, "uLookModel");
        _uLookSurface = gl.GetUniformLocationString(_program, "uLookSurface");
        _uLookSheen = gl.GetUniformLocationString(_program, "uLookSheen");
        _uLookCoat = gl.GetUniformLocationString(_program, "uLookCoat");
        _uLookLobes = gl.GetUniformLocationString(_program, "uLookLobes");
        _uLookScatter = gl.GetUniformLocationString(_program, "uLookScatter");
        _uLookGlow = gl.GetUniformLocationString(_program, "uLookGlow");
        _uLookWet = gl.GetUniformLocationString(_program, "uLookWet");
        LocateSkyLight(gl);
        LocateOcclusion(gl);
        LocateViews(gl);
        LocateFog(gl);
        LocateTerrain(gl);
        _boundLook = null;
    }

    private void PrepareLook(GlInterface gl, bool world)
    {
        gl.Uniform1i(_uLookOn, GameMaterials ? 1 : 0);
        gl.Uniform1f(_uLookWet, world ? 0f : PresetWetness);
        _boundLook = null;
        PrepareViews(gl, world);
    }

    private void SetVec4(int location, Vector4 v) => _uniform4f?.Invoke(location, v.X, v.Y, v.Z, v.W);

    private void BindLook(GlInterface gl, GpuMesh m)
    {
        BindView(gl, m);
        var look = m.Look;
        if (_boundLook is { } bound && bound == look) return;
        _boundLook = look;
        gl.Uniform1i(_uLookModel, look.Model);
        gl.Uniform1i(_uLookSurface, (int)look.Surface);
        if (!look.Known) return;
        SetVec4(_uLookSheen, look.Sheen);
        SetVec4(_uLookCoat, look.Coat);
        SetVec4(_uLookLobes, look.Lobes);
        SetVec4(_uLookScatter, look.Scatter);
        SetVec4(_uLookGlow, look.Glow);
    }

    private static byte TextureGap(DecodedMesh m) =>
        m.Texture is { } t ? (byte)(t.Mip > 0 ? 1 : 0) : m.TextureHashes.Count > 0 || m.TextureHash is not null ? (byte)2 : (byte)0;
}
