/* RAGEFORGE - Model Viewport Sky */

using System.Numerics;
using Avalonia;
using Avalonia.OpenGL;

namespace RageForge.Gui.Controls;

public enum ModelLighting
{
    Studio,
    Noon,
    GoldenHour,
    Night,
    Storm,
    FoggyDawn,
}

public sealed partial class ModelViewport
{
    public static readonly StyledProperty<ModelLighting> LightingPresetProperty =
        AvaloniaProperty.Register<ModelViewport, ModelLighting>(nameof(LightingPreset));

    public static readonly StyledProperty<bool> PhysicalSkyProperty =
        AvaloniaProperty.Register<ModelViewport, bool>(nameof(PhysicalSky), true);

    public ModelLighting LightingPreset
    {
        get => GetValue(LightingPresetProperty);
        set => SetValue(LightingPresetProperty, value);
    }

    public bool PhysicalSky
    {
        get => GetValue(PhysicalSkyProperty);
        set => SetValue(PhysicalSkyProperty, value);
    }

    public Func<string, double, Atmosphere?>? WeatherAtmosphere { get; set; }

    private readonly record struct LightingLook(string Weather, double Hours, float Turn, float Wetness);

    private static LightingLook LookOf(ModelLighting preset) => preset switch
    {
        ModelLighting.Noon => new("sunny", 12.5, 0f, 0f),
        ModelLighting.GoldenHour => new("sunny", 18.2, 25f, 0f),
        ModelLighting.Night => new("clear", 22.5, 0f, 0.15f),
        ModelLighting.Storm => new("thunder", 15.0, 0f, 0.65f),
        ModelLighting.FoggyDawn => new("fog", 6.5, -20f, 0.2f),
        _ => new(string.Empty, 12.0, 0f, 0f),
    };

    private bool PresetSky => LightingPreset != ModelLighting.Studio;

    private float PresetWetness => LookOf(LightingPreset).Wetness;

    private const float DaylightPeak = 1.7f;

    private Atmosphere ModelAtmosphere()
    {
        if (!PresetSky) return default;
        var look = LookOf(LightingPreset);
        var a = WeatherAtmosphere?.Invoke(look.Weather, look.Hours) ?? Atmosphere.At(look.Hours);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, look.Turn * MathF.PI / 180f);
        return a with { Sun = Vector3.Transform(a.Sun, turn), Light = Vector3.Transform(a.Light, turn) };
    }

    private Vector3 ModelKeyLight(Atmosphere a) => PresetSky && a.Light != Vector3.Zero ? Vector3.Normalize(a.Light) : ModelLight;

    private Vector3 ModelKeyColour(Atmosphere a) => PresetSky ? a.LightColor / DaylightPeak * (1f + 2f * a.Night) : new Vector3(1f, 0.95f, 0.88f);

    private static Vector3 EyeModelOf(Matrix4x4 model, Vector3 eye) => Matrix4x4.Invert(model, out var inverse) ? Vector3.Transform(eye, inverse) : eye;

    private const string SkyLightDeclarations = """
        uniform int uSkyLight;
        uniform vec4 uSkySh[9];
        uniform vec4 uSkySunDir;
        uniform vec4 uSkySunColour;

        """;

    private const string SkyLightDefinitions = """

        vec3 skySh(vec3 d, float b1, float b2) {
            vec3 q = vec3(d.x, d.z, d.y);
            vec3 c = uSkySh[0].rgb * 0.282095;
            c += (uSkySh[1].rgb * q.y + uSkySh[2].rgb * q.z + uSkySh[3].rgb * q.x) * (0.488603 * b1);
            c += (uSkySh[4].rgb * (1.092548 * q.x * q.y) + uSkySh[5].rgb * (1.092548 * q.y * q.z) + uSkySh[6].rgb * (0.315392 * (3.0 * q.z * q.z - 1.0))
                + uSkySh[7].rgb * (1.092548 * q.x * q.z) + uSkySh[8].rgb * (0.546274 * (q.x * q.x - q.y * q.y))) * b2;
            return max(c, vec3(0.0));
        }

        vec3 skyIrradiance(vec3 n) {
            return skySh(normalize(n), 0.666667, 0.25);
        }

        vec3 skyRadiance(vec3 d, float blur) {
            float a = clamp(blur, 0.0, 1.0);
            vec3 c = skySh(d, mix(1.0, 0.666667, a), mix(1.0, 0.25, a));
            float s = max(dot(d, uSkySunDir.xyz), 0.0);
            return c + uSkySunColour.rgb * (sunGlow(s, 8.0, 0.15, a * a) + sunGlow(s, 160.0, 0.45, a * a));
        }

        """;

    private const string AtmosphereCommon = """
        uniform highp sampler2D uTransmittanceLut;
        uniform highp sampler2D uMultiLut;
        uniform vec4 uRayleigh;
        uniform vec4 uMie;
        uniform vec4 uMieExtra;
        uniform vec4 uOzone;
        uniform vec4 uOzoneShape;
        uniform vec4 uPlanet;

        void medium(float h, out vec3 sr, out vec3 sm, out vec3 ext) {
            h = max(h, 0.0);
            float dr = exp(-h / uRayleigh.w);
            float dm = exp(-h / uMie.w);
            float dz = clamp(h < uOzone.w ? uOzoneShape.x * h + uOzoneShape.y : uOzoneShape.z * h + uOzoneShape.w, 0.0, 1.0);
            sr = uRayleigh.rgb * dr;
            sm = uMie.rgb * dm;
            ext = sr + sm + uMieExtra.rgb * dm + uOzone.rgb * dz;
        }

        float exitTop(float r, float mu) {
            float d = r * r * (mu * mu - 1.0) + uPlanet.y * uPlanet.y;
            return d < 0.0 ? 0.0 : max(-r * mu + sqrt(d), 0.0);
        }

        float groundHit(float r, float mu) {
            float d = r * r * (mu * mu - 1.0) + uPlanet.x * uPlanet.x;
            if (mu >= 0.0 || d < 0.0) return -1.0;
            float t = -r * mu - sqrt(d);
            return t > 0.0 ? t : -1.0;
        }

        vec3 transmittance(float r, float mu) {
            if (groundHit(r, mu) > 0.0) return vec3(0.0);
            float u = 0.5 + 0.5 * sign(mu) * sqrt(abs(mu));
            float v = sqrt(clamp((r - uPlanet.x) / (uPlanet.y - uPlanet.x), 0.0, 1.0));
            return textureLod(uTransmittanceLut, vec2(u, v), 0.0).rgb;
        }

        vec3 multiScatter(float r, float muS) {
            return textureLod(uMultiLut, vec2(muS * 0.5 + 0.5, clamp((r - uPlanet.x) / (uPlanet.y - uPlanet.x), 0.0, 1.0)), 0.0).rgb;
        }

        float rayleighPhase(float c) {
            return 0.0596831 * (1.0 + c * c);
        }

        float miePhase(float c, float g) {
            float g2 = g * g;
            return 0.1193662 * (1.0 - g2) / (2.0 + g2) * (1.0 + c * c) / pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5);
        }

        vec2 skyViewUv(vec3 d) {
            float el = asin(clamp(d.y, -1.0, 1.0));
            return vec2(atan(d.z, d.x) / 6.2831853 + 0.5, 0.5 + 0.5 * sign(el) * sqrt(abs(el) / 1.5707963));
        }

        """;

    private const string SkyViewShader = """
        in vec2 vNdc;
        uniform vec4 uSunDir;
        uniform vec4 uMoonDir;
        out vec4 fragColor;

        void main() {
            vec2 uv = vNdc * 0.5 + 0.5;
            float phi = uv.x * 6.2831853 - 3.14159265;
            float e = uv.y * 2.0 - 1.0;
            float el = sign(e) * e * e * 1.5707963;
            vec3 d = vec3(cos(el) * cos(phi), sin(el), cos(el) * sin(phi));
            float r = uPlanet.z;
            float ground = groundHit(r, d.y);
            float len = ground > 0.0 ? ground : exitTop(r, d.y);
            float cs = dot(d, uSunDir.xyz);
            float cm = dot(d, uMoonDir.xyz);
            float g = uMieExtra.w;
            vec3 throughput = vec3(1.0);
            vec3 sum = vec3(0.0);
            float previous = 0.0;
            const int Steps = 30;
            for (int i = 0; i < Steps; i++) {
                float f = (float(i) + 1.0) / float(Steps);
                float t = len * f * f;
                float ds = t - previous;
                float s = previous + 0.5 * ds;
                previous = t;
                vec3 p = vec3(0.0, r, 0.0) + d * s;
                float rs = length(p);
                vec3 up = p / rs;
                vec3 sr;
                vec3 sm;
                vec3 ext;
                medium(rs - uPlanet.x, sr, sm, ext);
                vec3 stepT = exp(-ext * ds);
                vec3 integral = (vec3(1.0) - stepT) / max(ext, vec3(1e-7));
                float ms = dot(up, uSunDir.xyz);
                float mm = dot(up, uMoonDir.xyz);
                vec3 light = (sr * rayleighPhase(cs) + sm * miePhase(cs, g)) * transmittance(rs, ms) * uSunDir.w
                    + (sr * rayleighPhase(cm) + sm * miePhase(cm, g)) * transmittance(rs, mm) * uMoonDir.w
                    + (sr + sm) * (multiScatter(rs, ms) * uSunDir.w + multiScatter(rs, mm) * uMoonDir.w);
                sum += throughput * light * integral;
                throughput *= stepT;
            }
            if (ground > 0.0) {
                vec3 p = vec3(0.0, r, 0.0) + d * ground;
                vec3 up = normalize(p);
                float ms = dot(up, uSunDir.xyz);
                float mm = dot(up, uMoonDir.xyz);
                vec3 lit = transmittance(uPlanet.x, ms) * max(ms, 0.0) * uSunDir.w + transmittance(uPlanet.x, mm) * max(mm, 0.0) * uMoonDir.w;
                sum += throughput * lit * (uPlanet.w / 3.14159265);
            }
            fragColor = vec4(sum, 1.0);
        }
        """;

    private const string SkyDrawShader = """
        in vec2 vNdc;
        uniform highp sampler2D uSkyView;
        uniform mat4 uInvVp;
        uniform vec4 uEye;
        uniform vec4 uSunDir;
        uniform vec4 uMoonDir;
        uniform vec4 uSkyDraw;
        out vec4 fragColor;

        float skyHash(vec3 p) {
            p = fract(p * 0.3183099 + 0.1);
            p *= 17.0;
            return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
        }

        float skyNoise(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            return mix(mix(skyHash(vec3(i, 1.0)), skyHash(vec3(i + vec2(1.0, 0.0), 1.0)), f.x),
                mix(skyHash(vec3(i + vec2(0.0, 1.0), 1.0)), skyHash(vec3(i + vec2(1.0, 1.0), 1.0)), f.x), f.y);
        }

        float skyClouds(vec2 p) {
            float v = 0.0;
            float w = 0.5;
            for (int k = 0; k < 5; k++) {
                v += w * skyNoise(p);
                p = p * 2.03 + vec2(17.1, 9.2);
                w *= 0.5;
            }
            return v;
        }

        void main() {
            vec4 far = uInvVp * vec4(vNdc, 1.0, 1.0);
            vec3 d = normalize(far.xyz / far.w - uEye.xyz);
            vec3 sky = texture(uSkyView, skyViewUv(d)).rgb * uSkyDraw.x;
            vec3 view = transmittance(uPlanet.z, d.y);
            float s = dot(d, uSunDir.xyz);
            float disc = smoothstep(0.999955, 0.999975, s);
            sky += view * disc * uSkyDraw.x * 400.0 * uSunDir.w;
            float m = max(dot(d, uMoonDir.xyz), 0.0);
            sky += vec3(0.75, 0.8, 0.9) * pow(m, 1400.0) * 6.0 * uSkyDraw.y;
            float h = d.y;
            if (uSkyDraw.z > 0.001 && h > 0.01) {
                vec2 p = d.xz / h * 0.6 + vec2(uSkyDraw.w * 0.004, uSkyDraw.w * 0.0015);
                float n = skyClouds(p);
                float cover = clamp(uSkyDraw.z, 0.0, 1.0);
                float density = smoothstep(1.0 - cover * 0.85, 1.15 - cover * 0.7, n) * smoothstep(0.01, 0.18, h);
                vec3 horizon = texture(uSkyView, skyViewUv(normalize(vec3(d.x, 0.02, d.z)))).rgb * uSkyDraw.x;
                vec3 sunLight = transmittance(uPlanet.z, max(uSunDir.y, 0.0)) * uSkyDraw.x * 0.06 * uSunDir.w;
                vec3 cloud = vec3(dot(horizon, vec3(0.333))) * (0.9 + 0.3 * cover) + sunLight * (1.0 - 0.6 * cover);
                cloud = mix(cloud, cloud * 0.55, smoothstep(0.6, 1.0, cover) * smoothstep(0.5, 0.9, n));
                sky = mix(sky, cloud, density * (1.0 - 0.7 * uSkyDraw.y));
            }
            if (h > 0.0) {
                vec3 cell = floor(d * 900.0);
                float star = step(0.9985, skyHash(cell));
                sky += vec3(star) * smoothstep(0.6, 1.0, uSkyDraw.y) * smoothstep(0.05, 0.3, h) * (0.2 + 0.5 * skyHash(cell + 7.0));
            }
            fragColor = vec4(finish(sky), 1.0);
        }
        """;

    private const int TransmittanceWidth = 256, TransmittanceHeight = 64, SkyViewWidth = 192, SkyViewHeight = 108;
    private const float MoonWeight = 0.03f;
    private const int GL_FRAMEBUFFER_BINDING = 0x8CA6;
    private int _frameW = 1, _frameH = 1;

    private sealed class AtmosphereLocations(GlInterface gl, int program)
    {
        public readonly int Program = program;
        public readonly int Rayleigh = gl.GetUniformLocationString(program, "uRayleigh");
        public readonly int Mie = gl.GetUniformLocationString(program, "uMie");
        public readonly int MieExtra = gl.GetUniformLocationString(program, "uMieExtra");
        public readonly int Ozone = gl.GetUniformLocationString(program, "uOzone");
        public readonly int OzoneShape = gl.GetUniformLocationString(program, "uOzoneShape");
        public readonly int Planet = gl.GetUniformLocationString(program, "uPlanet");
        public readonly int Sun = gl.GetUniformLocationString(program, "uSunDir");
        public readonly int Moon = gl.GetUniformLocationString(program, "uMoonDir");
        public readonly int InvVp = gl.GetUniformLocationString(program, "uInvVp");
        public readonly int Eye = gl.GetUniformLocationString(program, "uEye");
        public readonly int Draw = gl.GetUniformLocationString(program, "uSkyDraw");
    }

    private AtmosphereLocations? _skyViewLoc, _skyDrawLoc;
    private int _transmittanceTex, _multiTex, _skyViewTex, _skyViewFbo;
    private int _uSkyLight, _uSkySunDir, _uSkySunColour;
    private readonly int[] _uSkySh = new int[9];
    private PhysicalSky? _sky;
    private bool _skyTablesDirty = true;
    private (Vector3 Sun, Vector3 Moon, float Altitude, SkyMedium Medium, float Target) _shKey;
    private Vector3[] _skySh = new Vector3[9];
    private float _skyNorm = 1f;
    private Vector3 _skyHorizon;

    private void LocateSkyLight(GlInterface gl)
    {
        _uSkyLight = gl.GetUniformLocationString(_program, "uSkyLight");
        _uSkySunDir = gl.GetUniformLocationString(_program, "uSkySunDir");
        _uSkySunColour = gl.GetUniformLocationString(_program, "uSkySunColour");
        for (int k = 0; k < 9; k++)
            _uSkySh[k] = gl.GetUniformLocationString(_program, $"uSkySh[{k}]");
    }

    private void InitLook(GlInterface gl, string header)
    {
        InitViews(gl, header);
        if (!_hdr) return;
        try
        {
            int view = Link(gl, header + SkyVertexShader, header + AtmosphereCommon + SkyViewShader);
            int draw = Link(gl, header + SkyVertexShader, header + Finish + AtmosphereCommon + SkyDrawShader);
            _skyViewLoc = new AtmosphereLocations(gl, view);
            _skyDrawLoc = new AtmosphereLocations(gl, draw);
            foreach (var p in new[] { view, draw })
            {
                gl.UseProgram(p);
                gl.Uniform1i(gl.GetUniformLocationString(p, "uTransmittanceLut"), 0);
                gl.Uniform1i(gl.GetUniformLocationString(p, "uMultiLut"), 1);
                gl.Uniform1i(gl.GetUniformLocationString(p, "uSkyView"), 2);
            }
            gl.UseProgram(0);
            _transmittanceTex = LutTexture(gl, false);
            _multiTex = LutTexture(gl, false);
            _skyViewTex = LutTexture(gl, true);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA16F, SkyViewWidth, SkyViewHeight, 0, GL_RGBA, GL_HALF_FLOAT, IntPtr.Zero);
            _skyViewFbo = gl.GenFramebuffer();
            gl.BindFramebuffer(GL_FRAMEBUFFER, _skyViewFbo);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, _skyViewTex, 0);
            bool complete = gl.CheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE;
            gl.BindFramebuffer(GL_FRAMEBUFFER, 0);
            gl.BindTexture(GL_TEXTURE_2D, 0);
            _skyTablesDirty = true;
            if (!complete) FreeSky(gl);
        }
        catch (InvalidOperationException)
        {
            FreeSky(gl);
        }
    }

    private static int LutTexture(GlInterface gl, bool wrapAround)
    {
        int t = gl.GenTexture();
        gl.BindTexture(GL_TEXTURE_2D, t);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, wrapAround ? GL_REPEAT : GL_CLAMP_TO_EDGE);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
        return t;
    }

    private void FreeSky(GlInterface gl)
    {
        foreach (var p in new[] { _skyViewLoc?.Program ?? 0, _skyDrawLoc?.Program ?? 0 })
            if (p != 0) gl.DeleteProgram(p);
        foreach (var t in new[] { _transmittanceTex, _multiTex, _skyViewTex })
            if (t != 0) gl.DeleteTexture(t);
        if (_skyViewFbo != 0) gl.DeleteFramebuffer(_skyViewFbo);
        _skyViewLoc = _skyDrawLoc = null;
        _transmittanceTex = _multiTex = _skyViewTex = _skyViewFbo = 0;
        _skyTablesDirty = true;
    }

    private void FreeLook(GlInterface gl)
    {
        FreeSky(gl);
        FreeOcclusion(gl);
        FreeViews(gl);
    }

    private bool SkyActive(bool world) => PhysicalSky && _skyDrawLoc is not null && (world || PresetSky);

    private static Vector3 MoonOf(Vector3 sun) => Vector3.Normalize(new Vector3(-sun.X, MathF.Max(-sun.Y, 0.25f), -sun.Z));

    private static float Luminance(Vector3 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;

    private float SkyAltitude(bool world, Vector3 eye) => world ? Math.Clamp((eye.Y - _groundY) * 0.001f, 0.002f, 20f) : 0.002f;

    private void UpdateSkyState(bool world, Atmosphere a, Vector3 eye)
    {
        var medium = a.Medium ?? SkyMedium.Earth;
        if (_sky is null || !Controls.PhysicalSky.Close(_sky.Medium, medium))
        {
            _sky = new PhysicalSky(medium);
            _skyTablesDirty = true;
        }
        var sun = a.Sun == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(a.Sun);
        var moon = MoonOf(sun);
        float day = Math.Clamp(sun.Y * 4f, 0f, 1f);
        float target = world
            ? MathF.Max(Luminance(a.SkyAmbient), 1e-3f)
            : (0.25f + 0.5f * MathF.Sqrt(MathF.Max(sun.Y, 0f))) * day + 0.04f * (1f - day);
        float altitude = MathF.Round(SkyAltitude(world, eye) * 50f) / 50f;
        var key = (Sun: Quantise(sun), Moon: Quantise(moon), altitude, medium, MathF.Round(target * 200f) / 200f);
        if (key.Equals(_shKey) && _skySh[0] != Vector3.Zero) return;
        _shKey = key;
        var sh = _sky.RadianceSh(sun, 1f, moon, MoonWeight, altitude, 12);
        float lum = Luminance(Controls.PhysicalSky.EvaluateIrradiance(sh, Vector3.UnitY));
        _skyNorm = Math.Clamp(target / MathF.Max(lum, 1e-7f), 0f, 1e5f);
        _skySh = sh;
        var horizon = Vector3.Zero;
        for (int k = 0; k < 4; k++)
        {
            float phi = k * MathF.PI * 0.5f;
            horizon += _sky.Radiance(Vector3.Normalize(new Vector3(MathF.Cos(phi), 0.03f, MathF.Sin(phi))), sun, altitude)
                + _sky.Radiance(Vector3.Normalize(new Vector3(MathF.Cos(phi), 0.03f, MathF.Sin(phi))), moon, altitude) * MoonWeight;
        }
        _skyHorizon = horizon * 0.25f * _skyNorm;
    }

    private static Vector3 Quantise(Vector3 v) => new(MathF.Round(v.X * 500f) / 500f, MathF.Round(v.Y * 500f) / 500f, MathF.Round(v.Z * 500f) / 500f);

    private void PrepareSkyLight(GlInterface gl, bool world, Atmosphere a, Vector3 eye)
    {
        bool on = SkyActive(world);
        PrepareFog(world, a);
        gl.Uniform1i(_uSkyLight, on ? 1 : 0);
        if (!on) return;
        UpdateSkyState(world, a, eye);
        float scale = _skyNorm * (world ? (float)Exposure : 1f);
        for (int k = 0; k < 9; k++)
            SetVec(_uSkySh[k], _skySh[k] * scale, 0f);
        var sun = Vector3.Normalize(a.Sun == Vector3.Zero ? Vector3.UnitY : a.Sun);
        SetVec(_uSkySunDir, sun, 0f);
        var glow = world ? a.LightColor * (float)Exposure / DaylightPeak : ModelKeyColour(a);
        SetVec(_uSkySunColour, glow * (1f - a.Night) * Math.Clamp(sun.Y * 4f, 0f, 1f), 0f);
        if (world) SetVec(_uFog, _skyHorizon, FogDensity(a));
    }

    private unsafe void SetAtmosphere(AtmosphereLocations loc, SkyMedium m, float cameraRadius)
    {
        SetVec(loc.Rayleigh, m.Rayleigh, m.RayleighHeight);
        SetVec(loc.Mie, m.Mie, m.MieHeight);
        SetVec(loc.MieExtra, m.MieAbsorption, m.MieAnisotropy);
        SetVec(loc.Ozone, m.Ozone, m.OzoneWidth);
        SetVec4(loc.OzoneShape, m.OzoneShape);
        _uniform4f?.Invoke(loc.Planet, m.PlanetRadius, m.TopRadius, cameraRadius, Controls.PhysicalSky.GroundAlbedo);
    }

    private unsafe void UploadSkyTables(GlInterface gl)
    {
        if (!_skyTablesDirty || _sky is null) return;
        _skyTablesDirty = false;
        gl.ActiveTexture(GL_TEXTURE0);
        var transmittance = _sky.TransmittanceTable(TransmittanceWidth, TransmittanceHeight);
        gl.BindTexture(GL_TEXTURE_2D, _transmittanceTex);
        fixed (float* p = transmittance)
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA16F, TransmittanceWidth, TransmittanceHeight, 0, GL_RGBA, GL_FLOAT, (IntPtr)p);
        var multi = _sky.MultiTable();
        gl.BindTexture(GL_TEXTURE_2D, _multiTex);
        fixed (float* p = multi)
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA16F, Controls.PhysicalSky.MultiTableSize, Controls.PhysicalSky.MultiTableSize, 0, GL_RGBA, GL_FLOAT, (IntPtr)p);
    }

    private unsafe bool DrawPhysicalSky(GlInterface gl, Matrix4x4 inverseVp, Vector3 eye, Atmosphere a)
    {
        bool world = _streaming || Scene is not null;
        if (!SkyActive(world) || _skyViewLoc is not { } viewLoc || _skyDrawLoc is not { } drawLoc) return false;
        UpdateSkyState(world, a, eye);
        UploadSkyTables(gl);
        var m = _sky!.Medium;
        float cameraRadius = m.PlanetRadius + SkyAltitude(world, eye);
        var sun = Vector3.Normalize(a.Sun == Vector3.Zero ? Vector3.UnitY : a.Sun);
        var moon = MoonOf(sun);
        gl.GetIntegerv(GL_FRAMEBUFFER_BINDING, out int framebuffer);

        gl.Disable(GL_DEPTH_TEST);
        gl.DepthMask(0);
        gl.ActiveTexture(GL_TEXTURE0);
        gl.BindTexture(GL_TEXTURE_2D, _transmittanceTex);
        gl.ActiveTexture(GL_TEXTURE0 + 1);
        gl.BindTexture(GL_TEXTURE_2D, _multiTex);
        gl.BindVertexArray(_skyVao);

        gl.BindFramebuffer(GL_FRAMEBUFFER, _skyViewFbo);
        gl.Viewport(0, 0, SkyViewWidth, SkyViewHeight);
        gl.UseProgram(viewLoc.Program);
        SetAtmosphere(viewLoc, m, cameraRadius);
        SetVec(viewLoc.Sun, sun, 1f);
        SetVec(viewLoc.Moon, moon, MoonWeight);
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);

        gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
        gl.Viewport(0, 0, _frameW, _frameH);
        gl.ActiveTexture(GL_TEXTURE0 + 2);
        gl.BindTexture(GL_TEXTURE_2D, _skyViewTex);
        gl.UseProgram(drawLoc.Program);
        SetAtmosphere(drawLoc, m, cameraRadius);
        SetVec(drawLoc.Sun, sun, 1f);
        SetVec(drawLoc.Moon, moon, MoonWeight);
        gl.UniformMatrix4fv(drawLoc.InvVp, 1, false, &inverseVp);
        _uniform4f?.Invoke(drawLoc.Eye, eye.X, eye.Y, eye.Z, 1f);
        _uniform4f?.Invoke(drawLoc.Draw, _skyNorm, a.Night, a.CloudCover, (float)(_clock.Elapsed.TotalSeconds % 100000.0));
        gl.DrawArrays(GL_TRIANGLES, 0, (IntPtr)3);
        gl.ActiveTexture(GL_TEXTURE0);
        gl.DepthMask(1);
        gl.Enable(GL_DEPTH_TEST);
        return true;
    }
}
