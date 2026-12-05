/* RAGEFORGE - Model Viewport Paint */

using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.OpenGL;
using RageForge.Gta6.Model;

namespace RageForge.Gui.Controls;

public sealed record PaintOverride(uint? Colour, PaintFinish? Finish, float Wear, bool Lights = false)
{
    public bool ConfigWear { get; init; } = true;
    public float Primer { get; init; }
}

public sealed partial class ModelViewport
{
    public static readonly StyledProperty<PaintOverride?> PaintOverrideProperty =
        AvaloniaProperty.Register<ModelViewport, PaintOverride?>(nameof(PaintOverride));

    public PaintOverride? PaintOverride
    {
        get => GetValue(PaintOverrideProperty);
        set => SetValue(PaintOverrideProperty, value);
    }

    private const string PaintUniforms = """
        uniform vec4 uPaintBase;
        uniform vec4 uPaintCoat;
        uniform vec4 uPaintFilm;
        uniform vec4 uPaintColour;
        uniform vec4 uPaintLamps[16];
        uniform int uPaintLampOn;
        """;

    private const string PaintFunctions = """
        float paintHash(vec3 p) {
            return fract(sin(dot(p, vec3(12.9898, 78.233, 37.719))) * 43758.5453);
        }

        float paintValue(vec3 p) {
            vec3 i = floor(p);
            vec3 f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            float a = mix(mix(paintHash(i), paintHash(i + vec3(1.0, 0.0, 0.0)), f.x), mix(paintHash(i + vec3(0.0, 1.0, 0.0)), paintHash(i + vec3(1.0, 1.0, 0.0)), f.x), f.y);
            float b = mix(mix(paintHash(i + vec3(0.0, 0.0, 1.0)), paintHash(i + vec3(1.0, 0.0, 1.0)), f.x), mix(paintHash(i + vec3(0.0, 1.0, 1.0)), paintHash(i + vec3(1.0, 1.0, 1.0)), f.x), f.y);
            return mix(a, b, f.z);
        }

        bool paintedPixel() {
            return uPaintBase.x > 0.5 && vTint.a < 0.75;
        }

        float paintWear(vec3 n) {
            if (uPaintBase.w <= 0.0) return 0.0;
            vec3 p = vWorld * 2.5;
            float m = 0.55 * paintValue(p) + 0.3 * paintValue(p * 3.7) + 0.15 * paintValue(p * 11.0);
            float low = clamp(-n.y, 0.0, 1.0) * 0.35;
            float edge = 1.0 - uPaintBase.w;
            return smoothstep(edge - 0.08, edge + 0.08, m * 0.85 + low);
        }

        vec3 paintCoat(vec3 color, vec3 albedo, vec3 n, vec3 v, vec3 l, float sun, float wear) {
            float ndv = max(dot(n, v), 0.0001);
            float ndl = max(dot(n, l), 0.0);
            vec3 h = normalize(l + v);
            if (uPaintFilm.x > 0.0) {
                float ior = max(uPaintFilm.y, 1.0);
                float ct = sqrt(max(1.0 - (1.0 - ndv * ndv) / (ior * ior), 0.0));
                vec3 opd = vec3(2.0 * ior * uPaintFilm.x * 400.0 * ct) / vec3(650.0, 550.0, 450.0);
                vec3 film = 0.5 + 0.5 * cos(6.28318 * opd);
                color = mix(color, color * film * 1.8, 0.25 + 0.55 * (1.0 - ndv));
            }
            if (uPaintCoat.z > 0.0) {
                float size = mix(0.0006, 0.004, clamp(uPaintCoat.w / 0.104, 0.0, 1.0));
                vec3 cell = floor(vWorld / size);
                vec3 r = vec3(paintHash(cell), paintHash(cell + 17.0), paintHash(cell + 41.0));
                vec3 fn = normalize(n + (r - 0.5) * (0.25 + 4.0 * uPaintFilm.w));
                float lit = step(1.0 - 0.6 * uPaintCoat.z, r.z);
                float glint = pow(max(dot(fn, h), 0.0), 500.0) * lit;
                color += (albedo + 0.25) * uLightColor.rgb * glint * 4.0 * sun * ndl * (1.0 - wear);
            }
            float coat = uPaintCoat.x * (1.0 - wear);
            if (coat > 0.0) {
                float cr = clamp(uPaintCoat.y, 0.03, 1.0);
                float a2 = cr * cr * cr * cr;
                float ndh = max(dot(n, h), 0.0);
                float dd = ndh * ndh * (a2 - 1.0) + 1.0;
                float d = a2 / (3.14159 * dd * dd);
                float fh = 0.04 + 0.96 * pow(1.0 - max(dot(h, v), 0.0), 5.0);
                float fv = 0.04 + 0.96 * pow(1.0 - ndv, 5.0);
                float spec = d * fh / max(4.0 * ndv, 0.001);
                vec3 env = environmentAround(reflect(-v, n), cr) * (uModelSky == 1 ? ModelAmbient : 1.0);
                color = color * (1.0 - fv * coat) + coat * (uLightColor.rgb * 3.0 * spec * ndl * sun + env * fv);
            }
            if (uPaintFilm.z > 0.0)
                color += uPaintFilm.z * pow(1.0 - ndv, 4.0) * 0.3 * skyAround(n) * albedo;
            return color;
        }
        """;

    private const string PaintSurface = """
                bool painted = paintedPixel();
                float paintCode = uBlend == 0 && uCoverage == 0 ? floor(vAlpha * 127.0 + 0.5) : 127.0;
                float paintWorn = 0.0;
                if (painted) {
                    if (uPaintColour.a > 0.5) albedo = uPaintColour.rgb;
                    metal = uPaintBase.y;
                    rough = clamp(uPaintBase.z, 0.04, 1.0);
                    paintWorn = paintWear(n);
                    albedo = mix(albedo, vec3(0.16, 0.13, 0.10), paintWorn);
                    rough = mix(rough, 0.9, paintWorn);
                    metal *= 1.0 - paintWorn;
                } else if (uPaintBase.x > 0.5 && vTint.a > 0.749) {
                    float code = floor(vTint.a * 255.0 + 0.5) - 192.0;
                    metal = floor(code / 16.0) / 3.0;
                    rough = clamp(mod(code, 16.0) / 15.0, 0.04, 1.0);
                }
        """;

    private const string PaintLayers = """
                if (painted) color = paintCoat(color, albedo, n, v, key, sun, paintWorn);
                if (uPaintLampOn == 1 && paintCode >= 80.0 && paintCode < 96.0) {
                    vec3 lampRgb = uPaintLamps[int(paintCode) - 80].rgb;
                    float lampLevel = max(lampRgb.r, max(lampRgb.g, lampRgb.b));
                    if (uEmissive > 0.0) color += albedo * uEmissive * (min(lampLevel, 1.5) - 1.0);
                    else color += lampRgb;
                }
        """;

    private int _uPaintBase = -1, _uPaintCoat = -1, _uPaintFilm = -1, _uPaintColour = -1, _uPaintLampOn = -1;
    private int[] _uPaintLamps = [];
    private GlInterface? _paintGl;
    private readonly Stopwatch _lampClock = Stopwatch.StartNew();
    private object? _boundPaint;
    private PaintOverride? _boundOverride;

    private static string WithPaint(string fragment)
    {
        const string uniformAnchor = "uniform float uEmissive;";
        const string functionAnchor = "vec3 strandLight(";
        const string surfaceAnchor = "float metal = uMetalRough == 1 ? sp.b : 0.0;";
        const string layerAnchor = "color += albedo * uEmissive;";
        if (!fragment.Contains(uniformAnchor, StringComparison.Ordinal) || !fragment.Contains(functionAnchor, StringComparison.Ordinal)
            || !fragment.Contains(surfaceAnchor, StringComparison.Ordinal) || !fragment.Contains(layerAnchor, StringComparison.Ordinal))
            return fragment;
        const string lookAnchor = "if (uLookOn == 1 && uLookModel >= 0 && uSkin == 0 && uStrand == 0)";
        int closeAt = fragment.IndexOf(layerAnchor, StringComparison.Ordinal);
        int lookAt = fragment.IndexOf(lookAnchor, StringComparison.Ordinal);
        if (lookAt >= 0 && lookAt < closeAt) closeAt = lookAt;
        int blockEnd = fragment.LastIndexOf('}', closeAt);
        if (blockEnd < 0) return fragment;
        fragment = fragment.Insert(blockEnd, PaintLayers + "\n            ");
        fragment = fragment.Replace(lookAnchor, "if (uLookOn == 1 && uLookModel >= 0 && uSkin == 0 && uStrand == 0 && uPaintBase.x < 0.5)", StringComparison.Ordinal);
        fragment = fragment.Replace(surfaceAnchor, surfaceAnchor + "\n" + PaintSurface, StringComparison.Ordinal);
        fragment = fragment.Replace(functionAnchor, PaintFunctions + "\n\n        " + functionAnchor, StringComparison.Ordinal);
        return fragment.Replace(uniformAnchor, uniformAnchor + "\n" + PaintUniforms, StringComparison.Ordinal);
    }

    private void InitPaint(GlInterface gl, int program)
    {
        _uPaintBase = gl.GetUniformLocationString(program, "uPaintBase");
        _uPaintCoat = gl.GetUniformLocationString(program, "uPaintCoat");
        _uPaintFilm = gl.GetUniformLocationString(program, "uPaintFilm");
        _uPaintColour = gl.GetUniformLocationString(program, "uPaintColour");
        _uPaintLampOn = gl.GetUniformLocationString(program, "uPaintLampOn");
        _uPaintLamps = [.. Enumerable.Range(0, PaintFinish.MaxLamps).Select(i => gl.GetUniformLocationString(program, $"uPaintLamps[{i}]"))];
        _paintGl = gl;
        _boundPaint = null;
        _boundOverride = null;
        _paintSet = false;
    }

    private bool _paintSet;

    private void BindPaint(PaintFinish? own)
    {
        if (_uPaintBase < 0) return;
        var over = own is null ? null : PaintOverride;
        bool lampsOn = own?.Lamps is not null && over is { Lights: true };
        if (lampsOn) AnimateLamps(own!.Lamps!);
        if (_paintSet && ReferenceEquals(own, _boundPaint) && ReferenceEquals(over, _boundOverride)) return;
        _paintSet = true;
        _boundPaint = own;
        _boundOverride = over;
        _paintGl?.Uniform1i(_uPaintLampOn, lampsOn ? 1 : 0);
        if (own is not { Painted: true })
        {
            _uniform4f?.Invoke(_uPaintBase, 0, 0, 0, 0);
            return;
        }

        var f = over?.Finish ?? own;
        _uniform4f?.Invoke(_uPaintBase, 1, own.Metal, f.Roughness >= 0 ? f.Roughness : own.Roughness, over?.Wear ?? f.Wear);
        _uniform4f?.Invoke(_uPaintCoat, f.ClearCoat, f.ClearCoatRoughness, f.FlakeCoverage, f.FlakeSize);
        _uniform4f?.Invoke(_uPaintFilm, f.FilmThickness, f.FilmIor, f.Sheen, f.FlakeOrientation);
        if (over?.Colour is { } c)
        {
            static float Linear(uint b) => MathF.Pow(b / 255f, 2.2f);
            _uniform4f?.Invoke(_uPaintColour, Linear(c & 0xff), Linear((c >> 8) & 0xff), Linear((c >> 16) & 0xff), 1);
        }
        else _uniform4f?.Invoke(_uPaintColour, 0, 0, 0, 0);
    }

    private void AnimateLamps(Func<double, Vector3[]> lamps)
    {
        var values = lamps(_lampClock.Elapsed.TotalSeconds);
        for (int k = 0; k < _uPaintLamps.Length; k++)
        {
            var c = k < values.Length ? values[k] : Vector3.Zero;
            _uniform4f?.Invoke(_uPaintLamps[k], c.X, c.Y, c.Z, 0);
        }
        RequestNextFrameRendering();
    }

    public static void EncodePaintChannels(DecodedMesh m)
    {
        if (m.PaintChannels is not { } channels || channels.Count != m.Positions.Count || m.IsTranslucent) return;
        var alpha = new byte[channels.Count];
        for (int i = 0; i < alpha.Length; i++)
        {
            var c = channels[i];
            int code = 127;
            if (c.U <= -1 && c.U >= -PaintFinish.MaxLamps) code = 79 + (int)-c.U;
            alpha[i] = (byte)((code * 255 + 126) / 127);
        }
        m.VertexAlpha = alpha;
    }

    private void OnPaintOverrideChanged()
    {
        _paintSet = false;
        RequestNextFrameRendering();
    }
}
