/* RAGEFORGE - D3D12 Renderer */

using System.Diagnostics;
using System.Numerics;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace RageForge.Render.D3D12;

public sealed partial class D3D12Renderer : IRenderer
{
    private const int ShadowSize = 4096;
    private const float ShadowBias = 0.0012f;
    private const int SkyViewWidth = 192, SkyViewHeight = 108;
    private const int AccumulateCap = 32;
    private const float CoverageShadowAlpha = 0.5f / 7f;
    private const ResourceStates ShaderRead = ResourceStates.PixelShaderResource | ResourceStates.NonPixelShaderResource;

    private readonly GraphicsDevice _device;
    private readonly Pipelines _pipelines;
    private readonly UploadRing _ring;
    private readonly GpuProfiler _profiler;
    private readonly Uploader _uploader;
    private readonly ID3D12CommandAllocator[] _allocators = new ID3D12CommandAllocator[GraphicsDevice.FrameCount];
    private readonly ID3D12CommandAllocator[] _computeAllocators = new ID3D12CommandAllocator[GraphicsDevice.FrameCount];
    private readonly ulong[] _frameFence = new ulong[GraphicsDevice.FrameCount];
    private readonly ID3D12GraphicsCommandList _list;
    private readonly ID3D12GraphicsCommandList _computeList;
    private readonly TargetTexture _shadowMap;
    private readonly TargetTexture _skyView;
    private readonly Dictionary<object, GpuTexture> _textures = [];
    private readonly List<GpuMesh> _meshes = [];
    private IReadOnlyList<GpuMesh> _drawn = [];
    private readonly GpuMesh[] _solo = new GpuMesh[1];
    private readonly HashSet<RenderMesh> _posed = new(ReferenceEqualityComparer.Instance);
    private readonly Lock _pending = new();
    private readonly GpuTexture?[] _hair = new GpuTexture?[4];
    private IDXGISwapChain3? _swapChain;
    private ID3D12Resource[] _backBuffers = [];
    private int[] _backRtv = [];
    private ScreenTargets? _targets;
    private RenderScene? _scene;
    private RenderScene? _incoming;
    private bool _sceneDirty;
    private HairTables? _hairSource;
    private SkyTables? _lutSource;
    private GpuTexture? _transmittance, _multi;
    private ID3D12Resource? _gridBuffer;
    private int _gridView = -1;
    private uint _gridCount;
    private object? _skyViewKey;
    private FrameRequest? _accumFrame;
    private int _accumCount;
    private int _sceneVersion;
    private int _accumVersion = -1;
    private uint _frameIndex;
    private bool _disposed;

    public D3D12Renderer()
    {
        _device = new GraphicsDevice();
        _pipelines = new Pipelines(_device);
        _ring = new UploadRing(_device, 64UL << 20);
        _uploader = new Uploader(_device, _ring, _pipelines.Mips);
        _profiler = new GpuProfiler(_device);
        for (int i = 0; i < GraphicsDevice.FrameCount; i++)
        {
            _allocators[i] = _device.Device.CreateCommandAllocator(CommandListType.Direct);
            _computeAllocators[i] = _device.Device.CreateCommandAllocator(CommandListType.Compute);
        }
        _list = _device.Device.CreateCommandList<ID3D12GraphicsCommandList>(CommandListType.Direct, _allocators[0]);
        _list.Close();
        _computeList = _device.Device.CreateCommandList<ID3D12GraphicsCommandList>(CommandListType.Compute, _computeAllocators[0]);
        _computeList.Close();
        _shadowMap = TargetTexture.Depth(_device, ShadowSize, ShadowSize, 1, 1f, "RageForge shadow map");
        _skyView = TargetTexture.Colour(_device, Format.R16G16B16A16_Float, SkyViewWidth, SkyViewHeight, 1, default, true, "RageForge sky view", true);
    }

    public string Name => $"Direct3D 12 - {_device.AdapterName}{(_device.DebugLayer ? " (debug layer)" : string.Empty)}";

    public RenderStats Stats { get; private set; }

    public void Attach(nint window, int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        var desc = new SwapChainDescription1((uint)width, (uint)height, Pipelines.OutputFormat, false, Usage.RenderTargetOutput, GraphicsDevice.FrameCount,
            Scaling.Stretch, SwapEffect.FlipDiscard, Vortice.DXGI.AlphaMode.Ignore, SwapChainFlags.None);
        using (var chain = _device.Factory.CreateSwapChainForHwnd(_device.GraphicsQueue, window, desc))
            _swapChain = chain.QueryInterface<IDXGISwapChain3>();
        _device.Factory.MakeWindowAssociation(window, WindowAssociationFlags.IgnoreAll);
        CreateBackBuffers();
        CreateTargets(width, height);
    }

    public void Resize(int width, int height)
    {
        if (_swapChain is null) return;
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (_targets is { } t && t.Width == width && t.Height == height) return;
        _device.WaitIdle();
        ReleaseBackBuffers();
        _swapChain.ResizeBuffers(GraphicsDevice.FrameCount, (uint)width, (uint)height, Pipelines.OutputFormat, SwapChainFlags.None).CheckError();
        CreateBackBuffers();
        CreateTargets(width, height);
    }

    private void CreateBackBuffers()
    {
        _backBuffers = new ID3D12Resource[GraphicsDevice.FrameCount];
        _backRtv = new int[GraphicsDevice.FrameCount];
        for (int i = 0; i < GraphicsDevice.FrameCount; i++)
        {
            _backBuffers[i] = _swapChain!.GetBuffer<ID3D12Resource>((uint)i);
            _backRtv[i] = _device.Targets.Allocate();
            _device.Device.CreateRenderTargetView(_backBuffers[i], null, _device.Targets.Cpu(_backRtv[i]));
        }
    }

    private void ReleaseBackBuffers()
    {
        for (int i = 0; i < _backBuffers.Length; i++)
        {
            _backBuffers[i].Dispose();
            _device.Targets.Free(_backRtv[i]);
        }
        _backBuffers = [];
        _backRtv = [];
    }

    private void CreateTargets(int width, int height)
    {
        _targets?.Dispose();
        var bg = new SkySettings().Background;
        _targets = new ScreenTargets(_device, width, height, new Color4(Untonemapped(bg.X), Untonemapped(bg.Y), Untonemapped(bg.Z), 1f));
        _accumCount = 0;
    }

    public void SetScene(RenderScene? scene)
    {
        lock (_pending)
        {
            _incoming = scene;
            _sceneDirty = true;
        }
    }

    public void UpdateVertices(RenderMesh mesh)
    {
        lock (_pending)
            _posed.Add(mesh);
    }

    public bool Render(FrameRequest frame)
    {
        if (_disposed || _swapChain is null || _targets is not { } targets) return false;
        var clock = Stopwatch.StartNew();
        int slot = (int)_swapChain.CurrentBackBufferIndex;
        _device.WaitGraphics(_frameFence[slot]);
        _profiler.Collect(slot);
        _ring.Reclaim(_device.CompletedGraphics);
        _device.CollectRetired();
        BeginList(slot);
        _profiler.Begin(slot);
        _profiler.Push(_list, "Frame");
        _profiler.Push(_list, "Uploads");

        ApplyScene(slot);
        ApplyPose(slot);
        ApplyHair(frame.Hair);
        ApplyOverlays(_list);
        if (frame.View.Slot >= 0 && _meshes.Count > 0)
        {
            _solo[0] = _meshes[frame.View.Slot % _meshes.Count];
            _drawn = _solo;
        }
        else
            _drawn = _meshes;
        bool lutsChanged = ApplySkyTables(frame.Sky.Physical);
        _profiler.Pop(_list);
        if (lutsChanged) Flush(slot);

        bool reset = _accumFrame is null || _accumVersion != _sceneVersion || frame.Moving || !frame.View.Accumulate
            || frame.Camera != _accumFrame.Camera || !Equals(frame.View, _accumFrame.View) || !Equals(frame.Sky, _accumFrame.Sky)
            || !ReferenceEquals(frame.Hair, _accumFrame.Hair) || !Equals(frame.Paint, _accumFrame.Paint) || frame.Lamps is not null;
        if (reset)
        {
            _accumCount = 0;
            _accumFrame = frame;
            _accumVersion = _sceneVersion;
        }
        _frameIndex++;
        _eye = frame.Camera.Eye;
        _paint = frame.Paint;

        var constants = BuildConstants(frame, targets, out var shadowed);
        if (frame.World is { } worldFrame) PrepareWorldConstants(ref constants, frame, worldFrame, targets);
        ulong frameCb = _ring.Constants(constants);
        bool skyLight = frame.Sky.Physical is not null && _transmittance is not null && _multi is not null;
        if (skyLight) UpdateSkyView(slot, frame.Sky.Physical!, frameCb);

        var list = _list;
        list.SetGraphicsRootConstantBufferView(0, frameCb);
        list.SetComputeRootConstantBufferView(0, frameCb);
        int draws = 0;
        long triangles = 0;

        bool occlusion = false;
        if (frame.World is { } world)
        {
            _profiler.Push(list, "World");
            RenderWorld(list, frame, world, targets, skyLight, ref draws, ref triangles);
            _profiler.Pop(list);
        }
        else
        {
            if (shadowed)
            {
                _profiler.Push(list, "Shadows");
                ShadowPass(list, frame);
                _profiler.Pop(list);
            }
            _profiler.Push(list, "Occlusion depth");
            occlusion = frame.View.ScreenOcclusion && OcclusionPass(list, frame, targets);
            _profiler.Pop(list);
            _profiler.Push(list, "Main");
            MainPass(list, frame, targets, skyLight, ref draws, ref triangles);
            _profiler.Pop(list);
        }
        if (!occlusion && targets.Occlusion.State != ResourceStates.DepthWrite) targets.Occlusion.Transition(list, ResourceStates.DepthWrite);
        _profiler.Push(list, "Resolve");
        var source = ResolveAndAccumulate(list, frame, targets);
        _profiler.Pop(list);
        bool adapting = source < 0 && ExposurePass(list, frame, targets, -1 - source, reset);
        _profiler.Push(list, "Present");
        Present(list, slot, source);
        _profiler.Pop(list);
        _profiler.Resolve(list);

        list.Close();
        _device.GraphicsQueue.ExecuteCommandList(list);
        var result = _swapChain.Present(1, PresentFlags.None);
        ulong fence = _device.SignalGraphics();
        _frameFence[slot] = fence;
        _ring.EndFrame(fence);
        if (result.Failure) throw new InvalidOperationException($"Present failed: {result}");

        long textureBytes = 0;
        foreach (var t in _textures.Values) textureBytes += t.Bytes;
        Stats = new RenderStats(clock.Elapsed.TotalMilliseconds, _profiler.FrameMilliseconds, draws, triangles, textureBytes, _accumCount, _device.AdapterName);
        return frame.View.Accumulate && !frame.View.AutoExposure && _accumCount < AccumulateCap || adapting;
    }

    public string MemoryText()
    {
        long textures = 0, buffers = 0;
        foreach (var t in _textures.Values) textures += t.Bytes;
        foreach (var m in _meshes) buffers += (long)m.Vertices.Description.Width + (long)m.Indices.Description.Width;
        var passes = string.Join(" ", _meshes.GroupBy(m => m.Pass).Select(g => $"{g.Key}={g.Count()}"));
        if (_meshes.Count <= 64)
            passes += "; " + string.Join(" | ", _meshes.Select((m, i) => $"{i}:{m.Pass}/{m.Source.Material.Alpha}/{m.Source.Material.Shading}/{m.Source.Vertices.Length}v/{(m.Source.Material.Albedo is null ? "noalb" : "alb")}"));
        return $"d3d12 draws {Stats.Draws}, meshes {_meshes.Count} ({passes}), textures {textures >> 20} MB, mesh buffers {buffers >> 20} MB, rewrite staging {GpuMesh.StagingBytes >> 20} MB, upload ring {_ring.Size >> 20} MB, retired {_device.RetiredCount}, {UploadText}";
    }

    private void BeginList(int slot)
    {
        _allocators[slot].Reset();
        _list.Reset(_allocators[slot], null);
        _list.SetDescriptorHeaps(_device.Resources.Heap);
        _list.SetGraphicsRootSignature(_device.RootSignature);
        _list.SetComputeRootSignature(_device.RootSignature);
    }

    private void Flush(int slot)
    {
        _list.Close();
        _device.GraphicsQueue.ExecuteCommandList(_list);
        _device.WaitGraphics(_device.SignalGraphics());
        BeginList(slot);
    }

    private const long UploadBatchBytes = 256L << 20;

    private void ApplyScene(int slot)
    {
        RenderScene? scene;
        lock (_pending)
        {
            if (!_sceneDirty) return;
            _sceneDirty = false;
            scene = _incoming;
            _posed.Clear();
        }
        _device.WaitIdle();
        foreach (var mesh in _meshes) mesh.Dispose();
        _meshes.Clear();
        var used = new HashSet<object>();
        _scene = scene;
        _sceneVersion++;
        if (scene is not null)
            foreach (var mesh in scene.Meshes)
            {
                if (Upload(mesh, used) is { } gpu) _meshes.Add(gpu);
                if (_uploader.DedicatedBytes < UploadBatchBytes) continue;
                Flush(slot);
                _device.CollectRetired();
                _uploader.DedicatedBytes = 0;
            }
        foreach (var key in _textures.Keys.Where(k => !used.Contains(k)).ToList())
        {
            _textures[key].Dispose();
            _textures.Remove(key);
        }
        BuildGrid(scene);
    }

    private void ApplyPose(int slot)
    {
        RenderMesh[] posed;
        lock (_pending)
        {
            if (_posed.Count == 0) return;
            posed = [.. _posed];
            _posed.Clear();
        }
        var set = new HashSet<RenderMesh>(posed, ReferenceEqualityComparer.Instance);
        foreach (var mesh in _meshes)
        {
            if (!set.Contains(mesh.Source)) continue;
            var vertices = mesh.Source.Vertices;
            if ((ulong)vertices.Length * RenderVertex.Size > mesh.Vertices.Description.Width) continue;
            mesh.Rewrite(_list, slot, vertices, ResourceStates.NonPixelShaderResource);
        }
        _sceneVersion++;
    }

    private GpuTexture? Texture(RenderTexture? texture, HashSet<object> used)
    {
        if (texture is null) return null;
        object key = texture.Key ?? texture;
        used.Add(key);
        if (_textures.TryGetValue(key, out var existing)) return existing;
        var created = _uploader.CreateTexture(_list, texture);
        if (created is not null) _textures[key] = created;
        return created;
    }

    private GpuMesh? Upload(RenderMesh mesh, HashSet<object> used)
    {
        if (mesh.Vertices.Length == 0 || mesh.Indices.Length < 3) return null;
        var m = mesh.Material;
        var vertices = _uploader.CreateBuffer<RenderVertex>(_list, mesh.Vertices, ResourceStates.NonPixelShaderResource);
        var indices = _uploader.CreateBuffer<uint>(_list, mesh.Indices, ResourceStates.IndexBuffer);
        int view = _uploader.StructuredView(vertices, mesh.Vertices.Length, RenderVertex.Size);
        var albedo = Texture(m.Albedo, used);
        var normal = Texture(m.Normal, used);
        var specular = Texture(m.Specular, used);
        var region = Texture(m.DetailRegion, used);
        var detailNormal = Texture(m.DetailNormal, used);
        var detailControl = Texture(m.DetailControl, used);
        var weave = Texture(m.Weave, used);
        var terrainMask = Texture(m.TerrainMask, used);
        var wearTable = m.Wear is { } wear ? Texture(wear.Table, used) : null;
        var wearMask = m.Wear is { } wm ? Texture(wm.Mask, used) : null;
        var wearPrimer = m.Wear is { } wp ? Texture(wp.Primer, used) : null;
        var wearDetail = m.Wear is { } wd ? Texture(wd.Detail, used) : null;
        var wearDust = m.Wear is { } wu ? Texture(wu.Dust, used) : null;
        var wearMaterial = m.Wear is { } wa ? Texture(wa.Material, used) : null;
        var layers = new GpuTexture?[4];
        int layerCount = 0;
        for (int k = 0; k < Math.Min(4, m.TerrainLayers.Length); k++)
        {
            layers[k] = Texture(m.TerrainLayers[k], used);
            if (layers[k] is not null) layerCount = k + 1;
        }
        var flags = DrawFlags.None;
        if (terrainMask is not null && layerCount > 0) flags |= DrawFlags.Terrain;
        if (m.Paint is not null) flags |= DrawFlags.Paint;
        if (m.Paint?.Lamps is not null) flags |= DrawFlags.Lamps;
        if (albedo is not null) flags |= DrawFlags.Albedo;
        if (normal is not null) flags |= DrawFlags.Normal;
        if (specular is not null) flags |= DrawFlags.Specular;
        if (region is not null && detailNormal is not null && detailControl is not null && m.Shading == ShadingModel.Skin) flags |= DrawFlags.SkinDetail;
        if (weave is not null) flags |= DrawFlags.Weave;
        if (wearTable is not null && (wearMask is not null || wearDetail is not null))
        {
            flags |= DrawFlags.Wear;
            if (wearMask is not null) flags |= DrawFlags.WearMask;
            if (wearDetail is not null) flags |= DrawFlags.WearDetail;
            if (wearDust is not null && wearMask is not null) flags |= DrawFlags.WearDust;
            if (wearMaterial is not null) flags |= DrawFlags.WearMaterial;
        }
        if (m.Decal) flags |= DrawFlags.Decal;
        var alpha = albedo is null && m.Alpha is AlphaMode.Coverage or AlphaMode.Blend ? AlphaMode.Opaque : m.Alpha;
        var pass = m.Shading == ShadingModel.Strand ? MeshPass.Strand : alpha switch
        {
            AlphaMode.Cutout => MeshPass.Cutout,
            AlphaMode.Coverage => MeshPass.Coverage,
            AlphaMode.Blend => m.Decal ? MeshPass.Decal : MeshPass.Blend,
            _ => MeshPass.Opaque,
        };
        var look = m.Look;
        var draw = new DrawConstants
        {
            VertexBuffer = (uint)view,
            AlbedoTex = (uint)(albedo?.Srv ?? 0),
            NormalTex = (uint)(normal?.Srv ?? 0),
            SpecularTex = (uint)(specular?.Srv ?? 0),
            DetailRegionTex = (uint)(region?.Srv ?? 0),
            DetailNormalTex = (uint)(detailNormal?.Srv ?? 0),
            DetailControlTex = (uint)(detailControl?.Srv ?? 0),
            WeaveTex = (uint)(weave?.Srv ?? 0),
            Shading = (uint)m.Shading,
            AlphaMode = (uint)alpha,
            Flags = flags,
            Gap = m.TextureGap,
            Bumpiness = m.Bumpiness,
            SpecularIntensity = specular is null ? 0f : m.SpecularIntensity,
            SheenRoughness = m.SheenRoughness,
            Emissive = m.Emissive,
            DetailSettings = m.DetailSettings,
            WeaveSettings = weave is null ? Vector4.Zero : m.WeaveSettings,
            SheenColour = m.Sheen,
            LookModel = look.Model,
            LookSurface = look.Surface,
            AlphaReference = 0.5f,
            LookSheen = look.Sheen,
            LookCoat = look.Coat,
            LookLobes = look.Lobes,
            LookScatter = look.Scatter,
            LookGlow = look.Glow,
            WireColour = new Vector4(0.05f, 0.55f, 0.9f, 1f),
            StrandPiece = m.Strand is { } piece ? new Vector4(1f, piece.StandardBsdf ? 1f : 0f, piece.FresnelScale, piece.Ramped ? 1f : 0f) : new Vector4(1f, 0f, 1f, 0f),
            TerrainMaskTex = (uint)(terrainMask?.Srv ?? 0),
            TerrainLayerCount = (flags & DrawFlags.Terrain) != 0 ? (uint)layerCount : 0u,
            WearTableTex = (uint)(wearTable?.Srv ?? 0),
            WearMaskTex = (uint)(wearMask?.Srv ?? 0),
            WearPrimerTex = (uint)(wearPrimer?.Srv ?? wearMask?.Srv ?? 0),
            WearDetailTex = (uint)(wearDetail?.Srv ?? 0),
            WearDustTex = (uint)(wearDust?.Srv ?? 0),
            WearMaterialTex = (uint)(wearMaterial?.Srv ?? 0),
            TerrainTex = new UInt4((uint)(layers[0]?.Srv ?? 0), (uint)(layers[1]?.Srv ?? layers[0]?.Srv ?? 0), (uint)(layers[2]?.Srv ?? layers[0]?.Srv ?? 0), (uint)(layers[3]?.Srv ?? layers[2]?.Srv ?? layers[0]?.Srv ?? 0)),
        };
        var (min, max) = mesh.Bounds();
        var center = min.X <= max.X ? Vector3.Transform((min + max) * 0.5f, _scene?.ModelToWorld ?? Matrix4x4.Identity) : Vector3.Zero;
        if (m.Strand is { } strand) center = Vector3.Transform(strand.Centre, _scene?.ModelToWorld ?? Matrix4x4.Identity);
        return new GpuMesh(_device, mesh, vertices, indices, view)
        {
            IndexCount = (uint)mesh.Indices.Length,
            Pass = pass,
            Draw = draw,
            Center = center,
            Version = mesh.Version,
        };
    }

    private void ApplyHair(HairTables? hair)
    {
        if (ReferenceEquals(hair, _hairSource)) return;
        _hairSource = hair;
        for (int i = 0; i < _hair.Length; i++)
        {
            _device.Retire(_hair[i]);
            _hair[i] = null;
        }
        if (hair is null) return;
        HairTable[] tables = [hair.Fibre, hair.Azimuth, hair.Reflectance, hair.Colour];
        for (int i = 0; i < tables.Length; i++)
        {
            var t = tables[i];
            _hair[i] = _uploader.CreateFloatTexture(_list, t.Values, t.Channels, t.Width, t.Height, i == 2 ? 1 : Math.Max(1, t.Depth), false, i != 2);
        }
    }

    private bool ApplySkyTables(PhysicalSkyData? sky)
    {
        var tables = sky?.Tables;
        if (tables is null || ReferenceEquals(tables, _lutSource)) return false;
        _lutSource = tables;
        _device.Retire(_transmittance);
        _device.Retire(_multi);
        _transmittance = _uploader.CreateFloatTexture(_list, tables.Transmittance, 4, tables.TransmittanceWidth, tables.TransmittanceHeight, 1, true, false);
        _multi = _uploader.CreateFloatTexture(_list, tables.Multi, 4, tables.MultiSize, tables.MultiSize, 1, true, false);
        _skyViewKey = null;
        return true;
    }

    private void UpdateSkyView(int slot, PhysicalSkyData sky, ulong frameCb)
    {
        var key = (sky.SunDirection, sky.MoonDirection, sky.MoonWeight, sky.Medium, _lutSource);
        if (Equals(key, _skyViewKey)) return;
        _skyViewKey = key;
        var list = _computeList;
        _computeAllocators[slot].Reset();
        list.Reset(_computeAllocators[slot], _pipelines.SkyView);
        list.SetDescriptorHeaps(_device.Resources.Heap);
        list.SetComputeRootSignature(_device.RootSignature);
        list.SetComputeRootConstantBufferView(0, frameCb);
        Marker.Begin(list, "Sky view");
        Span<uint> pass = [(uint)_skyView.Uav, SkyViewWidth, SkyViewHeight, 0];
        list.SetComputeRoot32BitConstants(1, pass);
        list.Dispatch((SkyViewWidth + 7) / 8, (SkyViewHeight + 7) / 8, 1);
        Marker.End(list);
        list.Close();
        _device.ComputeQueue.Wait(_device.GraphicsFence, _device.LastSubmittedGraphics);
        _device.ComputeQueue.ExecuteCommandList(list);
        ulong done = _device.SignalCompute();
        _device.GraphicsQueue.Wait(_device.ComputeFence, done);
    }

    private void BuildGrid(RenderScene? scene)
    {
        _device.Retire(_gridBuffer);
        if (_gridView >= 0) _device.Retire(new DescriptorLease(_device.Resources, _gridView));
        _gridBuffer = null;
        _gridView = -1;
        _gridCount = 0;
        if (scene is null) return;
        const int n = 20;
        float radius = MathF.Max(scene.Radius, 0.01f);
        float cell = MathF.Pow(10, MathF.Floor(MathF.Log10(radius * 2f))) / 4f;
        var origin = new Vector3(scene.Center.X, scene.Center.Y - radius, scene.Center.Z);
        var points = new List<Vector3>();
        for (int i = -n; i <= n; i++)
        {
            points.Add(origin + new Vector3(i, 0, -n) * cell);
            points.Add(origin + new Vector3(i, 0, n) * cell);
            points.Add(origin + new Vector3(-n, 0, i) * cell);
            points.Add(origin + new Vector3(n, 0, i) * cell);
        }
        var data = points.ToArray();
        _gridBuffer = _uploader.CreateBuffer<Vector3>(_list, data, ResourceStates.NonPixelShaderResource);
        _gridView = _uploader.StructuredView(_gridBuffer, data.Length, 12);
        _gridCount = (uint)data.Length;
    }

    public IReadOnlyList<PassTime> PassTimes => _profiler.Passes;

    public int MeshCount => _meshes.Count;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _device.WaitIdle();
        _profiler.Dispose();
        DisposePost();
        DisposeOverlays();
        DisposeWorld();
        foreach (var mesh in _meshes) mesh.Dispose();
        _meshes.Clear();
        foreach (var t in _textures.Values) t.Dispose();
        _textures.Clear();
        foreach (var t in _hair) t?.Dispose();
        _transmittance?.Dispose();
        _multi?.Dispose();
        _gridBuffer?.Dispose();
        _targets?.Dispose();
        _shadowMap.Dispose();
        _skyView.Dispose();
        ReleaseBackBuffers();
        _swapChain?.Dispose();
        _list.Dispose();
        _computeList.Dispose();
        foreach (var a in _allocators) a.Dispose();
        foreach (var a in _computeAllocators) a.Dispose();
        _ring.Dispose();
        _pipelines.Dispose();
        _device.Dispose();
    }
}
