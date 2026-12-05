/* RAGEFORGE - D3D12 Viewport */

using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;
using RageForge.Render;
using RageForge.Render.D3D12;

namespace RageForge.Gui.Controls;

public sealed partial class D3D12Viewport : NativeControlHost, IViewportLook
{
    public static readonly StyledProperty<IReadOnlyList<DecodedMesh>?> MeshesProperty =
        AvaloniaProperty.Register<D3D12Viewport, IReadOnlyList<DecodedMesh>?>(nameof(Meshes));

    public static readonly StyledProperty<HairLighting?> HairLightingProperty =
        AvaloniaProperty.Register<D3D12Viewport, HairLighting?>(nameof(HairLighting));

    public static readonly StyledProperty<ViewportView> ViewModeProperty =
        AvaloniaProperty.Register<D3D12Viewport, ViewportView>(nameof(ViewMode));

    public static readonly StyledProperty<ModelLighting> LightingPresetProperty =
        AvaloniaProperty.Register<D3D12Viewport, ModelLighting>(nameof(LightingPreset));

    public static readonly StyledProperty<bool> PhysicalSkyProperty =
        AvaloniaProperty.Register<D3D12Viewport, bool>(nameof(PhysicalSky), true);

    public static readonly StyledProperty<bool> ScreenOcclusionProperty =
        AvaloniaProperty.Register<D3D12Viewport, bool>(nameof(ScreenOcclusion), true);

    public static readonly StyledProperty<bool> GameMaterialsProperty =
        AvaloniaProperty.Register<D3D12Viewport, bool>(nameof(GameMaterials), true);

    public static readonly StyledProperty<bool> ShadowsProperty =
        AvaloniaProperty.Register<D3D12Viewport, bool>(nameof(Shadows), true);

    public static readonly StyledProperty<PaintOverride?> PaintOverrideProperty =
        AvaloniaProperty.Register<D3D12Viewport, PaintOverride?>(nameof(PaintOverride));

    public static readonly StyledProperty<int> SlotProperty =
        AvaloniaProperty.Register<D3D12Viewport, int>(nameof(Slot));

    public static readonly StyledProperty<double> AlphaReferenceProperty =
        AvaloniaProperty.Register<D3D12Viewport, double>(nameof(AlphaReference), 0.5);

    private const float CameraNear = 0.01f;
    private const float FieldOfView = 0.8f;
    private const float DaylightPeak = 1.7f;
    private const float MoonWeight = 0.03f;
    private static readonly Vector3 ModelLight = Vector3.Normalize(new Vector3(0.45f, 0.75f, 0.35f));

    private readonly HashSet<int> _keys = [];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private D3D12Renderer? _renderer;
    private nint _window;
    private int _pixelWidth = 1, _pixelHeight = 1;
    private bool _scheduled;
    private bool _failed;
    private RenderScene? _scene;
    private HairTables? _hair;
    private HairLighting? _hairSource;
    private SkySettings? _sky;
    private Controls.PhysicalSky? _physical;
    private SkyTables? _tables;
    private Vector3 _center;
    private float _radius = 1f;
    private float _yaw = 0.7f, _pitch = 0.45f, _distance = 3f;
    private Vector3 _pan;
    private Point? _last;
    private bool _panning;
    private double _lastFrame, _statsAt;
    private Action<TimeSpan>? _onAnimationFrame;

    public D3D12Viewport()
    {
        ClipToBounds = true;
        LayoutUpdated += (_, _) => UpdateRegion();
    }

    public IReadOnlyList<DecodedMesh>? Meshes
    {
        get => GetValue(MeshesProperty);
        set => SetValue(MeshesProperty, value);
    }

    public HairLighting? HairLighting
    {
        get => GetValue(HairLightingProperty);
        set => SetValue(HairLightingProperty, value);
    }

    public ViewportView ViewMode
    {
        get => GetValue(ViewModeProperty);
        set => SetValue(ViewModeProperty, value);
    }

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

    public bool ScreenOcclusion
    {
        get => GetValue(ScreenOcclusionProperty);
        set => SetValue(ScreenOcclusionProperty, value);
    }

    public bool GameMaterials
    {
        get => GetValue(GameMaterialsProperty);
        set => SetValue(GameMaterialsProperty, value);
    }

    public bool Shadows
    {
        get => GetValue(ShadowsProperty);
        set => SetValue(ShadowsProperty, value);
    }

    public PaintOverride? PaintOverride
    {
        get => GetValue(PaintOverrideProperty);
        set => SetValue(PaintOverrideProperty, value);
    }

    public bool SupportsScenes => true;

    public int Slot
    {
        get => GetValue(SlotProperty);
        set => SetValue(SlotProperty, value);
    }

    public int SlotCount { get; private set; }

    public event Action<int, int>? SlotShownChanged;

    private (int Index, int Count) _slotShown = (-1, -1);

    public void RequestNextFrameRendering() => RequestFrame();

    private int SoloSlot()
    {
        if (ViewMode != ViewportView.SingleSlot || _scene is not { } scene) return -1;
        int count = scene.Meshes.Count(m => m.Vertices.Length > 0 && m.Indices.Length >= 3);
        SlotCount = count;
        if (count == 0) return -1;
        int index = ((Slot % count) + count) % count;
        if ((index, count) != _slotShown)
        {
            _slotShown = (index, count);
            SlotShownChanged?.Invoke(index, count);
        }
        return index;
    }

    public double AlphaReference
    {
        get => GetValue(AlphaReferenceProperty);
        set => SetValue(AlphaReferenceProperty, value);
    }

    public Func<string, double, Atmosphere?>? WeatherAtmosphere
    {
        get => _weather;
        set
        {
            _weather = value;
            _sky = null;
            RequestFrame();
        }
    }

    private Func<string, double, Atmosphere?>? _weather;

    public (Vector3 Target, float Yaw, float Pitch, float Distance)? StartView { get; set; }

    public bool IsReady => _renderer is not null && !_failed;

    public string? RendererName => _renderer?.Name;

    public event Action<string>? StatsUpdated;

    public event Action<string>? InitFailed;

    private double Scaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!OperatingSystem.IsWindows()) return base.CreateNativeControlCore(parent);
        _window = CreateChild(parent.Handle);
        if (_window == 0) return base.CreateNativeControlCore(parent);
        Windows[_window] = this;
        _failed = false;
        ResetOverlays();
        if (IsEffectivelyVisible) EnsureRenderer();
        RequestFrame();
        return new PlatformHandle(_window, "HWND");
    }

    private D3D12Renderer? EnsureRenderer()
    {
        if (_renderer is not null || _failed || _window == 0) return _renderer;
        try
        {
            _renderer = new D3D12Renderer();
            _renderer.Attach(_window, _pixelWidth, _pixelHeight);
            AttachWorld(_renderer);
            UploadScene();
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or SharpGen.Runtime.SharpGenException or FileNotFoundException or DllNotFoundException)
        {
            Fail(e);
        }
        return _renderer;
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        if (control.Handle != _window || _window == 0)
        {
            base.DestroyNativeControlCore(control);
            return;
        }
        _renderer?.Dispose();
        _renderer = null;
        Windows.Remove(_window);
        DestroyWindow(_window);
        _window = 0;
        _carved = [];
        ResetOverlays();
    }

    private void Fail(Exception e)
    {
        CrashLog.Write("D3D12 viewport", e);
        _failed = true;
        _renderer?.Dispose();
        _renderer = null;
        Dispatcher.UIThread.Post(() => InitFailed?.Invoke(e.Message));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        OnWorldPropertyChanged(change);
        if (change.Property == MeshesProperty)
        {
            UploadScene();
            FitCamera();
        }
        else if (change.Property == LightingPresetProperty || change.Property == PhysicalSkyProperty)
            _sky = null;
        else if (change.Property == HairLightingProperty)
        {
            _hairSource = HairLighting;
            _hair = RenderMeshAdapter.Hair(_hairSource);
        }
        else if (change.Property == BoundsProperty)
            UpdateRegion();
        if (change.Property == MeshesProperty || change.Property == LightingPresetProperty || change.Property == PhysicalSkyProperty
            || change.Property == HairLightingProperty || change.Property == ViewModeProperty || change.Property == ScreenOcclusionProperty
            || change.Property == GameMaterialsProperty || change.Property == ShadowsProperty || change.Property == AlphaReferenceProperty
            || change.Property == SlotProperty || change.Property == PaintOverrideProperty)
            RequestFrame();
    }

    private void UploadScene()
    {
        if (Meshes is not { } meshes)
        {
            _scene = null;
            _renderer?.SetScene(null);
            return;
        }
        var (center, radius) = MeshBounds(meshes);
        _scene = RenderMeshAdapter.Build(meshes, center, radius);
        _renderer?.SetScene(_scene);
    }

    public void RefreshPose()
    {
        if (_scene is not { } scene || _renderer is not { } renderer) return;
        foreach (var mesh in scene.Meshes)
        {
            if (mesh.Source is not DecodedMesh source || source.Positions.Count != mesh.Vertices.Length) continue;
            mesh.Vertices = RenderMeshAdapter.Vertices(source, mesh.Vertices);
            renderer.UpdateVertices(mesh);
        }
        RequestFrame();
    }

    private static (Vector3 Center, float Radius) MeshBounds(IReadOnlyList<DecodedMesh> meshes)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var m in meshes)
            foreach (var p in m.Positions)
            {
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) continue;
                var v = new Vector3(p.X, p.Z, -p.Y);
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
        if (min.X > max.X) return (Vector3.Zero, 1f);
        return ((min + max) * 0.5f, MathF.Max(0.01f, (max - min).Length() * 0.5f));
    }

    private void FitCamera()
    {
        if (Meshes is not { } meshes) return;
        (_center, _radius) = MeshBounds(meshes);
        ResetView();
    }

    public void ResetView()
    {
        if (ResetWorldView()) return;
        _yaw = 0.7f;
        _pan = Vector3.Zero;
        if (StartView is { } start && Meshes is not null)
        {
            _pan = new Vector3(start.Target.X, start.Target.Z, -start.Target.Y) - _center;
            _yaw = start.Yaw;
            _pitch = start.Pitch;
            _distance = start.Distance;
        }
        else
        {
            _pitch = 0.45f;
            _distance = _radius * 2.6f;
        }
        RequestFrame();
    }

    public void RequestFrame()
    {
        if (_scheduled || _failed) return;
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        _scheduled = true;
        top.RequestAnimationFrame(_onAnimationFrame ??= _ => RenderFrame());
    }

    private void RenderFrame()
    {
        _scheduled = false;
        if (_failed || !IsEffectivelyVisible || EnsureRenderer() is not { } renderer) return;
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Clamp(now - _lastFrame, 0, 0.1);
        _lastFrame = now;
        if (WorldActive)
        {
            RenderWorldFrame(renderer, now, dt);
            return;
        }
        bool moving = ApplyMovement(dt);
        Vector3[]? lamps = null;
        if (PaintOverride is { Lights: true } && Meshes is { } lit)
            foreach (var m in lit)
                if (m.Paint?.Lamps is { } source)
                {
                    lamps = source(_clock.Elapsed.TotalSeconds);
                    break;
                }
        var frame = new FrameRequest
        {
            Camera = Camera.Orbit(_center + _pan, _yaw, _pitch, _distance, FieldOfView, CameraNear),
            View = new ViewSettings
            {
                View = ViewMode switch
                {
                    ViewportView.Albedo => DebugView.Albedo,
                    ViewportView.Normals => DebugView.Normals,
                    ViewportView.UvChecker => DebugView.UvChecker,
                    ViewportView.TextureGaps => DebugView.TextureGaps,
                    ViewportView.Wireframe => DebugView.Wireframe,
                    _ => DebugView.Shaded,
                },
                Shadows = Shadows,
                ScreenOcclusion = ScreenOcclusion,
                GameMaterials = GameMaterials,
                AlphaReference = (float)AlphaReference,
                Wetness = Wetness(LightingPreset),
                Slot = SoloSlot(),
            },
            Sky = Sky(),
            Hair = _hair,
            Moving = moving,
            Time = now,
            DeltaTime = dt,
            Paint = RenderMeshAdapter.Paint(PaintOverride),
            Lamps = lamps,
        };
        bool more;
        try
        {
            more = renderer.Render(frame);
        }
        catch (Exception e) when (e is InvalidOperationException or SharpGen.Runtime.SharpGenException)
        {
            Fail(e);
            return;
        }
        if (now - _statsAt > 0.5)
        {
            _statsAt = now;
            var s = renderer.Stats;
            MemoryLog.Report("d3d12 " + Name, renderer.MemoryText);
            StatsUpdated?.Invoke($"D3D12  {s.CpuMs:F1} ms CPU    {s.GpuMs:F2} ms GPU    {s.Draws:N0} draws    {s.Triangles / 1_000_000.0:F2} M triangles    {s.TextureBytes >> 20} MB textures    {s.AccumulatedFrames} frames");
        }
        if (more || moving || lamps is not null) RequestFrame();
    }

    private static float Wetness(ModelLighting preset) => preset switch
    {
        ModelLighting.Night => 0.15f,
        ModelLighting.Storm => 0.65f,
        ModelLighting.FoggyDawn => 0.2f,
        _ => 0f,
    };

    private Atmosphere PresetAtmosphere()
    {
        var (weather, hours, turn) = LightingPreset switch
        {
            ModelLighting.Noon => ("sunny", 12.5, 0f),
            ModelLighting.GoldenHour => ("sunny", 18.2, 25f),
            ModelLighting.Night => ("clear", 22.5, 0f),
            ModelLighting.Storm => ("thunder", 15.0, 0f),
            ModelLighting.FoggyDawn => ("fog", 6.5, -20f),
            _ => (string.Empty, 12.0, 0f),
        };
        var a = _weather?.Invoke(weather, hours) ?? Atmosphere.At(hours);
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn * MathF.PI / 180f);
        return a with { Sun = Vector3.Transform(a.Sun, rotation), Light = Vector3.Transform(a.Light, rotation) };
    }

    private SkySettings Sky()
    {
        if (_sky is { } cached) return cached;
        bool preset = LightingPreset != ModelLighting.Studio;
        var a = preset ? PresetAtmosphere() : default;
        var key = preset && a.Light != Vector3.Zero ? Vector3.Normalize(a.Light) : ModelLight;
        var colour = preset ? a.LightColor / DaylightPeak * (1f + 2f * a.Night) : new Vector3(1f, 0.95f, 0.88f);
        _sky = new SkySettings
        {
            KeyDirection = key,
            KeyColour = colour,
            FillDirection = Vector3.Normalize(new Vector3(-key.X, 0.35f, -key.Z)),
            FillStrength = 0.35f,
            Physical = preset && PhysicalSky ? PhysicalData(a, colour) : null,
            Gradient = preset && !PhysicalSky ? new GradientSkyData(a.Sun, a.SunColor, a.Zenith, a.Horizon, a.Night, a.CloudCover) : null,
        };
        return _sky;
    }

    private PhysicalSkyData PhysicalData(Atmosphere a, Vector3 colour)
    {
        var medium = a.Medium ?? SkyMedium.Earth;
        if (_physical is null || _tables is null || !Controls.PhysicalSky.Close(_physical.Medium, medium))
        {
            _physical = new Controls.PhysicalSky(medium);
            _tables = new SkyTables(_physical.TransmittanceTable(256, 64), 256, 64, _physical.MultiTable(), Controls.PhysicalSky.MultiTableSize);
        }
        var sun = a.Sun == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(a.Sun);
        var moon = Vector3.Normalize(new Vector3(-sun.X, MathF.Max(-sun.Y, 0.25f), -sun.Z));
        float day = Math.Clamp(sun.Y * 4f, 0f, 1f);
        float target = (0.25f + 0.5f * MathF.Sqrt(MathF.Max(sun.Y, 0f))) * day + 0.04f * (1f - day);
        var sh = _physical.RadianceSh(sun, 1f, moon, MoonWeight, 0f, 12);
        var irradiance = Controls.PhysicalSky.EvaluateIrradiance(sh, Vector3.UnitY);
        float lum = 0.2126f * irradiance.X + 0.7152f * irradiance.Y + 0.0722f * irradiance.Z;
        float norm = Math.Clamp(target / MathF.Max(lum, 1e-7f), 0f, 1e5f);
        var m = _physical.Medium;
        return new PhysicalSkyData
        {
            Tables = _tables,
            Medium = new SkyMediumData(new Vector4(m.Rayleigh, m.RayleighHeight), new Vector4(m.Mie, m.MieHeight), new Vector4(m.MieAbsorption, m.MieAnisotropy),
                new Vector4(m.Ozone, m.OzoneWidth), m.OzoneShape, new Vector4(m.PlanetRadius, m.TopRadius, m.PlanetRadius + 0.002f, Controls.PhysicalSky.GroundAlbedo)),
            Sh = Scaled(sh, norm),
            SunDirection = sun,
            MoonDirection = moon,
            MoonWeight = MoonWeight,
            SunGlow = colour * (1f - a.Night) * day,
            Norm = norm,
            Night = a.Night,
            CloudCover = a.CloudCover,
        };
    }

    private bool ApplyMovement(float dt)
    {
        if (_keys.Count == 0) return false;
        var forward = -new Vector3(MathF.Cos(_pitch) * MathF.Sin(_yaw), MathF.Sin(_pitch), MathF.Cos(_pitch) * MathF.Cos(_yaw));
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var move = Vector3.Zero;
        if (_keys.Contains(0x57) || _keys.Contains(0x5A) || _keys.Contains(0x26)) move += forward;
        if (_keys.Contains(0x53) || _keys.Contains(0x28)) move -= forward;
        if (_keys.Contains(0x44) || _keys.Contains(0x27)) move += right;
        if (_keys.Contains(0x41) || _keys.Contains(0x51) || _keys.Contains(0x25)) move -= right;
        if (_keys.Contains(0x45) || _keys.Contains(0x20)) move += Vector3.UnitY;
        if (_keys.Contains(0x43)) move -= Vector3.UnitY;
        if (move == Vector3.Zero) return false;
        float speed = WorldMoveSpeed() * (_keys.Contains(0x10) ? 4f : 1f) * (_keys.Contains(0x11) ? 0.25f : 1f);
        _pan += Vector3.Normalize(move) * speed * dt;
        return true;
    }

    private void KeyPressed(int key)
    {
        if (key is not (0x57 or 0x5A or 0x53 or 0x41 or 0x51 or 0x44 or 0x45 or 0x43 or 0x20 or 0x25 or 0x26 or 0x27 or 0x28 or 0x10 or 0x11)) return;
        if (_keys.Add(key))
        {
            _lastFrame = _clock.Elapsed.TotalSeconds;
            RequestFrame();
        }
    }

    private void PointerDown(Point p, bool pan, bool reset)
    {
        _panning = pan;
        _last = p;
        if (reset) ResetView();
    }

    private void PointerMove(Point p)
    {
        if (_last is not { } last) return;
        float dx = (float)(p.X - last.X), dy = (float)(p.Y - last.Y);
        _last = p;
        if (_panning)
        {
            var right = new Vector3(MathF.Cos(_yaw), 0, -MathF.Sin(_yaw));
            float k = _distance * 0.0015f;
            var ahead = -new Vector3(MathF.Sin(_yaw), 0, MathF.Cos(_yaw));
            _pan += (-right * dx + (_streaming ? ahead : Vector3.UnitY) * dy) * k;
        }
        else
        {
            _yaw -= dx * 0.008f;
            _pitch = Math.Clamp(_pitch + dy * 0.008f, -1.55f, 1.55f);
        }
        RequestFrame();
    }

    private void Wheel(int delta)
    {
        _distance = Math.Clamp(_distance * (delta > 0 ? 1f / 1.1f : 1.1f), MathF.Min(_radius * 0.05f, 1f), WorldMaxDistance());
        RequestFrame();
    }
}
