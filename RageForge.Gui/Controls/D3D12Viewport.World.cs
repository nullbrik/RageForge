/* RAGEFORGE - D3D12 Viewport World */

using System.Collections.Concurrent;
using System.Numerics;
using Avalonia;
using Avalonia.Threading;
using RageForge.Gta5.Maps;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;
using RageForge.Render;
using RageForge.Render.D3D12;

namespace RageForge.Gui.Controls;

public sealed partial class D3D12Viewport
{
    public static readonly StyledProperty<Scene?> SceneProperty =
        AvaloniaProperty.Register<D3D12Viewport, Scene?>(nameof(Scene));

    public static readonly StyledProperty<Vector4> SceneFocusProperty =
        AvaloniaProperty.Register<D3D12Viewport, Vector4>(nameof(SceneFocus));

    public static readonly StyledProperty<double> TimeOfDayProperty =
        AvaloniaProperty.Register<D3D12Viewport, double>(nameof(TimeOfDay), 13.0);

    public static readonly StyledProperty<bool> ShowWaterProperty =
        AvaloniaProperty.Register<D3D12Viewport, bool>(nameof(ShowWater), true);

    public static readonly StyledProperty<bool> VertexOcclusionProperty =
        AvaloniaProperty.Register<D3D12Viewport, bool>(nameof(VertexOcclusion));

    public static readonly StyledProperty<double> ExposureProperty =
        AvaloniaProperty.Register<D3D12Viewport, double>(nameof(Exposure), 1.0);

    public static readonly StyledProperty<bool> AutoExposureProperty =
        AvaloniaProperty.Register<D3D12Viewport, bool>(nameof(AutoExposure));

    public static readonly StyledProperty<bool> LinearAlbedoProperty =
        AvaloniaProperty.Register<D3D12Viewport, bool>(nameof(LinearAlbedo));

    private const float SmallDistance = 120f;
    private const float ShadowMaxDistance = 3000f;
    private static readonly Vector3 WorldBackground = new(0.11f, 0.11f, 0.125f);

    private readonly ConcurrentQueue<(object Key, Scene? Scene, int Level)> _worldOps = new();
    private readonly Dictionary<object, int> _worldLevels = [];
    private object? _sceneKey;
    private bool _streaming, _aerial;
    private float _viewRadius = 3000f;
    private float _groundY;
    private Vector3 _reportedEye = new(float.NaN);
    private Func<double, Atmosphere>? _atmosphereSource;
    private Func<ulong, uint, MipChain?>? _textureSource;
    private IReadOnlyList<Gta5LodLight>? _lodLights;
    private float[]? _spriteLights;
    private (float[]? Triangles, IReadOnlyList<Vector4> Holes)? _water;
    private PhysicalSky? _worldSky;
    private (Vector3 Sun, Vector3 Moon, float Altitude, SkyMedium Medium, float Target) _worldShKey;
    private Vector3[] _worldSh = new Vector3[9];
    private float _worldSkyNorm = 1f;
    private Vector3 _worldSkyHorizon;
    private SkyTables? _worldTables;
    private bool _worldAttached;
    private double _worldFrameMs;

    public Scene? Scene
    {
        get => GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public Vector4 SceneFocus
    {
        get => GetValue(SceneFocusProperty);
        set => SetValue(SceneFocusProperty, value);
    }

    public double TimeOfDay
    {
        get => GetValue(TimeOfDayProperty);
        set => SetValue(TimeOfDayProperty, value);
    }

    public bool ShowWater
    {
        get => GetValue(ShowWaterProperty);
        set => SetValue(ShowWaterProperty, value);
    }

    public bool VertexOcclusion
    {
        get => GetValue(VertexOcclusionProperty);
        set => SetValue(VertexOcclusionProperty, value);
    }

    public double Exposure
    {
        get => GetValue(ExposureProperty);
        set => SetValue(ExposureProperty, value);
    }

    public bool AutoExposure
    {
        get => GetValue(AutoExposureProperty);
        set => SetValue(AutoExposureProperty, value);
    }

    public bool LinearAlbedo
    {
        get => GetValue(LinearAlbedoProperty);
        set => SetValue(LinearAlbedoProperty, value);
    }

    public Gta5LodTree? LodTree { get; set; }

    public Vector3 LookTarget { get; private set; }

    public int ChunkCount => _renderer?.WorldChunkCount ?? 0;

    public int UploadBacklog => (_renderer?.WorldBacklog ?? 0) + _worldOps.Count;

    public event Action? UploadsDrained;

    public event Action<object>? ChunkIncomplete;

    public event Action? SceneLost;

    public event Action<Vector3, float>? CameraMoved;

    public Func<double, Atmosphere>? AtmosphereSource
    {
        get => _atmosphereSource;
        set
        {
            _atmosphereSource = value;
            RequestFrame();
        }
    }

    public Func<ulong, uint, MipChain?>? TextureSource
    {
        get => _textureSource;
        set
        {
            _textureSource = value;
            if (_renderer is { } r) r.WorldTextureSource = WorldTextureSourceFor(value);
        }
    }

    public bool IsResident(uint archetype, int tint) => _renderer?.IsWorldResident((archetype, tint)) ?? false;

    public bool IsNative(TtpfFormat format) => WorldTextures.Format(format) is not null;

    private bool WorldActive => _streaming || Scene is not null;

    public void AddChunk(object key, Scene scene, int level = 0)
    {
        _worldOps.Enqueue((key, scene, level));
        RequestFrame();
    }

    public void RemoveChunk(object key)
    {
        _worldOps.Enqueue((key, null, 0));
        RequestFrame();
    }

    public void BeginStreaming(Vector3 zUpTarget, float viewRadius, float cameraRadius = 0)
    {
        _streaming = true;
        _aerial = true;
        _viewRadius = viewRadius;
        _groundY = zUpTarget.Z;
        _center = new Vector3(zUpTarget.X, zUpTarget.Z, -zUpTarget.Y);
        _radius = cameraRadius > 0 ? cameraRadius : Math.Clamp(viewRadius * 0.25f, 40f, 140f);
        _reportedEye = new Vector3(float.NaN);
        ResetView();
    }

    public void SetLodLights(IReadOnlyList<Gta5LodLight>? lights)
    {
        _lodLights = lights;
        _renderer?.SetWorldLightVolumes(Volumes(lights));
        RequestFrame();
    }

    public void SetLights(float[]? zUpLights)
    {
        _spriteLights = zUpLights;
        _renderer?.SetWorldSprites(Sprites(zUpLights));
        RequestFrame();
    }

    public void SetWater(float[]? zUpTriangles, IReadOnlyList<Vector4> holes)
    {
        _water = (zUpTriangles, holes);
        _renderer?.SetWorldWater(WaterMesh(zUpTriangles), holes);
        RequestFrame();
    }

    private void AttachWorld(D3D12Renderer renderer)
    {
        renderer.WorldTextureSource = WorldTextureSourceFor(_textureSource);
        renderer.WorldChunkIncomplete += key => ChunkIncomplete?.Invoke(key);
        renderer.WorldUploadsDrained += () => UploadsDrained?.Invoke();
        renderer.WorldDetailReady += () => Dispatcher.UIThread.Post(RequestFrame);
        renderer.SetWorldLightVolumes(Volumes(_lodLights));
        renderer.SetWorldSprites(Sprites(_spriteLights));
        if (_water is { } water) renderer.SetWorldWater(WaterMesh(water.Triangles), water.Holes);
        if (_worldAttached && _worldLevels.Count > 0) Dispatcher.UIThread.Post(() => SceneLost?.Invoke());
        _worldLevels.Clear();
        _worldAttached = true;
        if (Scene is { } scene && _sceneKey is not null) _worldOps.Enqueue((scene, scene, 0));
    }

    private static Func<ulong, uint, RenderTexture?>? WorldTextureSourceFor(Func<ulong, uint, MipChain?>? source) =>
        source is null ? null : (hash, size) => source(hash, size) is { } chain ? WorldTextures.FromChain(chain, (hash, chain.Width)) : null;

    private void OnWorldPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == SceneProperty)
        {
            if (_sceneKey is { } old) _worldOps.Enqueue((old, null, 0));
            _sceneKey = null;
            if (change.GetNewValue<Scene?>() is { } scene)
            {
                _sceneKey = scene;
                _worldOps.Enqueue((scene, scene, 0));
                _streaming = false;
            }
            FitWorldCamera();
            RequestFrame();
        }
        else if (change.Property == TimeOfDayProperty || change.Property == ShowWaterProperty || change.Property == ExposureProperty
            || change.Property == AutoExposureProperty || change.Property == LinearAlbedoProperty || change.Property == VertexOcclusionProperty)
            RequestFrame();
    }

    private void FitWorldCamera()
    {
        if (Scene is not { } scene) return;
        if (SceneFocus.W > 0)
        {
            _center = new Vector3(SceneFocus.X, SceneFocus.Z, -SceneFocus.Y);
            _radius = SceneFocus.W;
            _aerial = true;
            ResetView();
            return;
        }
        _aerial = false;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var inst in scene.Instances)
        {
            var zUp = Vector3.Transform(scene.Models[inst.Model].Center, inst.Transform);
            if (!float.IsFinite(zUp.X) || !float.IsFinite(zUp.Y) || !float.IsFinite(zUp.Z)) continue;
            var v = new Vector3(zUp.X, zUp.Z, -zUp.Y);
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }
        if (min.X > max.X) return;
        _center = (min + max) * 0.5f;
        _radius = MathF.Max(0.01f, (max - min).Length() * 0.5f);
        ResetView();
    }

    private bool ResetWorldView()
    {
        if (!WorldActive) return false;
        _yaw = 0.7f;
        _pan = Vector3.Zero;
        if (StartView is { } start && _streaming)
        {
            _pan = new Vector3(start.Target.X, start.Target.Z, -start.Target.Y) - _center;
            _yaw = start.Yaw;
            _pitch = start.Pitch;
            _distance = start.Distance;
        }
        else if (_aerial)
        {
            _pitch = 0.75f;
            _distance = _radius * 2.2f;
        }
        else
        {
            _pitch = 0.15f;
            _distance = MathF.Min(3f, _radius * 0.5f);
        }
        RequestFrame();
        return true;
    }

    private float WorldMoveSpeed() => _streaming ? 2.5f * Math.Clamp(_distance, 2f, 40f) : MathF.Max(_radius * 0.35f, 2f);

    private float WorldMaxDistance() => _streaming ? MathF.Max(4000f, _viewRadius * 0.8f) : _radius * 40f;

    private void FlushWorldOps(D3D12Renderer renderer)
    {
        while (_worldOps.TryDequeue(out var op))
        {
            if (op.Scene is { } scene)
            {
                _worldLevels[op.Key] = op.Level;
                renderer.AddWorldChunk(op.Key, WorldTextures.Chunk(scene));
            }
            else
            {
                _worldLevels.Remove(op.Key);
                renderer.RemoveWorldChunk(op.Key);
            }
        }
    }

    private void RenderWorldFrame(D3D12Renderer renderer, double now, float dt)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        FlushWorldOps(renderer);
        bool moving = ApplyMovement(dt);
        var target = _center + _pan;
        var camera = Camera.Orbit(target, _yaw, _pitch, _distance, FieldOfView, CameraNear);
        var eye = camera.Eye;
        var a = AtmosphereSource?.Invoke(TimeOfDay) ?? Atmosphere.At(TimeOfDay);
        float exposure = (float)Exposure;
        bool cameraSpace = AutoExposure && !LinearAlbedo;
        float fog = a.FogDensity * MathF.Min(1f, 3000f / MathF.Max(_viewRadius, 1f));
        bool physical = PhysicalSky;
        PhysicalSkyData? sky = null;
        if (physical) sky = WorldPhysical(a, eye, exposure);
        var settings = new SkySettings
        {
            KeyDirection = a.Light == Vector3.Zero ? Vector3.UnitY : a.Light,
            KeyColour = a.LightColor * exposure,
            FillDirection = Vector3.UnitY,
            FillStrength = 0f,
            SkyAmbient = a.SkyAmbient * exposure,
            GroundAmbient = a.GroundAmbient * exposure,
            Background = WorldBackground,
            Studio = false,
            Physical = sky,
            FogColour = sky is not null ? _worldSkyHorizon : a.Horizon,
            FogDensity = fog,
            FogHeight = a.FogHeight,
            FogFalloff = a.FogFalloff,
        };
        WorldVisibility? visibility = null;
        if (LodTree is { } tree)
        {
            tree.Update(new Vector3(eye.X, -eye.Z, eye.Y));
            visibility = new WorldVisibility
            {
                Visible = tree.Visible,
                Rows = tree.Rows,
                Width = Gta5LodTree.Width,
                Dirty = tree.TakeDirty(),
                Version = tree.Version,
                AnyVisible = tree.AnyVisible,
                Identity = tree,
            };
        }
        var world = new WorldFrame
        {
            ModelToWorld = RenderMeshAdapter.ZUpToYUp,
            Sun = a.Sun,
            SunColour = a.SunColor,
            Zenith = a.Zenith,
            Horizon = a.Horizon,
            WaterDeep = a.WaterDeep,
            Night = a.Night,
            CloudCover = a.CloudCover,
            DirectionalAmbient = a.DirectionalAmbient * exposure,
            ArtificialUp = a.ArtificialUp * exposure,
            ArtificialDown = a.ArtificialDown * exposure,
            LightScale = cameraSpace ? 1f : a.HdrScale * exposure,
            EmissiveAlways = 0.25f + 1.25f * a.Night,
            EmissiveNight = 1.5f * a.Night,
            VertexOcclusion = VertexOcclusion,
            CameraSpaceAlbedo = cameraSpace,
            Shadows = Shadows,
            Water = ShowWater && (_streaming || _aerial),
            WaterFog = fog,
            Far = _streaming ? _distance + MathF.Max(7000f, _viewRadius * 1.2f) : _distance + _radius * 4f,
            SmallDistance = SmallDistance,
            ShadowDistance = ShadowMaxDistance,
            Visibility = visibility,
        };
        var frame = new FrameRequest
        {
            Camera = camera,
            View = new ViewSettings
            {
                View = ViewMode switch
                {
                    ViewportView.Albedo => DebugView.Albedo,
                    ViewportView.Normals => DebugView.Normals,
                    ViewportView.UvChecker => DebugView.UvChecker,
                    ViewportView.TextureGaps => DebugView.TextureGaps,
                    _ => DebugView.Shaded,
                },
                Shadows = Shadows,
                ScreenOcclusion = false,
                GameMaterials = GameMaterials,
                Accumulate = false,
                Grid = false,
                AlphaReference = (float)AlphaReference,
                LinearAlbedo = LinearAlbedo,
                AutoExposure = AutoExposure,
                Exposure = exposure,
            },
            Sky = settings,
            Moving = moving,
            Time = now,
            DeltaTime = dt,
            World = world,
        };
        bool more;
        try
        {
            more = renderer.Render(frame);
        }
        catch (Exception e) when (e is InvalidOperationException or SharpGen.Runtime.SharpGenException)
        {
            Fail(e);
            Dispatcher.UIThread.Post(() => SceneLost?.Invoke());
            return;
        }
        ReportWorldCamera(eye, target);
        _worldFrameMs = _worldFrameMs * 0.9 + clock.Elapsed.TotalMilliseconds * 0.1;
        if (now - _statsAt > 0.5)
        {
            _statsAt = now;
            var s = renderer.Stats;
            StatsUpdated?.Invoke($"D3D12  {_worldFrameMs:F1} ms CPU    {s.Draws:N0} draws    {s.Triangles / 1_000_000.0:F2} M triangles    {renderer.WorldChunkCount} chunks    {renderer.WorldTextureBytes >> 20} MB textures ({renderer.WorldDetailBytes >> 20} MB sharp)    {GC.GetTotalMemory(false) >> 20} MB managed");
        }
        if (more || moving || renderer.WorldBusy || !_worldOps.IsEmpty || renderer.WorldBacklog > 0) RequestFrame();
    }

    private void ReportWorldCamera(Vector3 eye, Vector3 target)
    {
        LookTarget = new Vector3(target.X, -target.Z, target.Y);
        if (!_streaming) return;
        float height = MathF.Max(0f, eye.Y - _groundY);
        var state = new Vector3(eye.X, height, eye.Z);
        if (float.IsFinite(_reportedEye.X) && Vector3.Distance(_reportedEye, state) < MathF.Max(10f, height * 0.05f)) return;
        _reportedEye = state;
        CameraMoved?.Invoke(new Vector3(eye.X, -eye.Z, eye.Y), height);
    }

    private static float Luminance(Vector3 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;

    private static Vector3 Quantise(Vector3 v) => new(MathF.Round(v.X * 500f) / 500f, MathF.Round(v.Y * 500f) / 500f, MathF.Round(v.Z * 500f) / 500f);

    private PhysicalSkyData WorldPhysical(Atmosphere a, Vector3 eye, float exposure)
    {
        var medium = a.Medium ?? SkyMedium.Earth;
        if (_worldSky is null || _worldTables is null || !Controls.PhysicalSky.Close(_worldSky.Medium, medium))
        {
            _worldSky = new PhysicalSky(medium);
            _worldTables = new SkyTables(_worldSky.TransmittanceTable(256, 64), 256, 64, _worldSky.MultiTable(), Controls.PhysicalSky.MultiTableSize);
            _worldShKey = default;
        }
        var sun = a.Sun == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(a.Sun);
        var moon = Vector3.Normalize(new Vector3(-sun.X, MathF.Max(-sun.Y, 0.25f), -sun.Z));
        float target = MathF.Max(Luminance(a.SkyAmbient), 1e-3f);
        float rawAltitude = Math.Clamp((eye.Y - _groundY) * 0.001f, 0.002f, 20f);
        float altitude = MathF.Round(rawAltitude * 50f) / 50f;
        var key = (Quantise(sun), Quantise(moon), altitude, medium, MathF.Round(target * 200f) / 200f);
        if (!key.Equals(_worldShKey) || _worldSh[0] == Vector3.Zero)
        {
            _worldShKey = key;
            var sh = _worldSky.RadianceSh(sun, 1f, moon, MoonWeight, altitude, 12);
            float lum = Luminance(Controls.PhysicalSky.EvaluateIrradiance(sh, Vector3.UnitY));
            _worldSkyNorm = Math.Clamp(target / MathF.Max(lum, 1e-7f), 0f, 1e5f);
            _worldSh = sh;
            var horizon = Vector3.Zero;
            for (int k = 0; k < 4; k++)
            {
                float phi = k * MathF.PI * 0.5f;
                var d = Vector3.Normalize(new Vector3(MathF.Cos(phi), 0.03f, MathF.Sin(phi)));
                horizon += _worldSky.Radiance(d, sun, altitude) + _worldSky.Radiance(d, moon, altitude) * MoonWeight;
            }
            _worldSkyHorizon = horizon * 0.25f * _worldSkyNorm;
        }
        var m = _worldSky.Medium;
        float scale = _worldSkyNorm * exposure;
        return new PhysicalSkyData
        {
            Tables = _worldTables,
            Medium = new SkyMediumData(new Vector4(m.Rayleigh, m.RayleighHeight), new Vector4(m.Mie, m.MieHeight), new Vector4(m.MieAbsorption, m.MieAnisotropy),
                new Vector4(m.Ozone, m.OzoneWidth), m.OzoneShape, new Vector4(m.PlanetRadius, m.TopRadius, m.PlanetRadius + rawAltitude, Controls.PhysicalSky.GroundAlbedo)),
            Sh = [.. _worldSh.Select(v => v * scale)],
            SunDirection = sun,
            MoonDirection = moon,
            MoonWeight = MoonWeight,
            SunGlow = a.LightColor * exposure / DaylightPeak * (1f - a.Night) * Math.Clamp(sun.Y * 4f, 0f, 1f),
            Norm = _worldSkyNorm,
            Night = a.Night,
            CloudCover = a.CloudCover,
        };
    }

    private static Vector3 ToYUp(Vector3 zUp) => new(zUp.X, zUp.Z, -zUp.Y);

    private static List<WorldLightVolume>? Volumes(IReadOnlyList<Gta5LodLight>? lights)
    {
        if (lights is null) return null;
        var list = new List<WorldLightVolume>(lights.Count);
        foreach (var l in lights)
        {
            float falloff = l.Info.Falloff;
            int type = l.Info.Type;
            if (falloff <= 0f || type is not (1 or 2 or 4)) continue;
            float inner = l.Info.ConeInnerAngle * 0.012319971f, outer = l.Info.ConeOuterAngleOrCapExt * 0.012319971f;
            if (type == 4) outer = l.Info.ConeOuterAngleOrCapExt * 0.25f;
            uint v = l.Rgbi;
            float intensity = (v >> 24) / 255f * 96f;
            var colour = new Vector3((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF) / 255f * intensity;
            if (colour == Vector3.Zero) continue;
            bool cone = type == 2 && outer < 1.4f;
            float radius = (falloff + (type == 4 ? outer : 0f)) * 1.05f;
            list.Add(new WorldLightVolume(ToYUp(l.Position), falloff, ToYUp(l.Info.Direction), type, colour, l.Info.FalloffExponent, inner, outer, radius, cone));
        }
        return list;
    }

    private static float[]? Sprites(float[]? source)
    {
        if (source is not { Length: >= 4 }) return null;
        var data = new float[source.Length - source.Length % 4];
        for (int i = 0; i + 3 < data.Length; i += 4)
        {
            data[i] = source[i];
            data[i + 1] = source[i + 2];
            data[i + 2] = -source[i + 1];
            data[i + 3] = source[i + 3];
        }
        return data;
    }

    private static float[]? WaterMesh(float[]? source)
    {
        if (source is not { Length: >= 9 }) return null;
        var data = new float[source.Length - source.Length % 3];
        for (int i = 0; i + 2 < data.Length; i += 3)
        {
            data[i] = source[i];
            data[i + 1] = source[i + 2];
            data[i + 2] = -source[i + 1];
        }
        return data;
    }
}
