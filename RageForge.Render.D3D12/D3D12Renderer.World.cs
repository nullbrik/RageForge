/* RAGEFORGE - D3D12 World Renderer */

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Threading.Channels;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace RageForge.Render.D3D12;

public sealed partial class D3D12Renderer
{
    private const int CascadeCount = 6;
    private const int CascadeSize = 1024;
    private const int NearCascades = 2;
    private const float WorldShadowBias = 0.000125f;
    private static readonly float[] CascadeIntervals = [7f, 20f, 65f, 160f, 600f, 3000f];
    private const float DetailRange = 400f;
    private const float DetailScale = 128f * 512f;
    private const uint DetailMax = 1024;
    private const long DetailBudget = 384L << 20;
    private const int DetailInFlight = 4;
    private const double DetailInterval = 0.25;
    private const double DetailLinger = 2.0;
    private const double DetailSettle = 0.05;
    private const long SpareSharedBytes = 512L << 20;
    private const double UploadBudgetMs = 6, MaxUploadBudgetMs = 30;

    private readonly Stopwatch _worldClock = Stopwatch.StartNew();
    private readonly ConcurrentQueue<(object Key, WorldChunk? Chunk)> _worldPending = new();
    private readonly List<(object Key, WorldChunk Chunk)> _worldWork = [];
    private readonly Dictionary<object, WorldGpuChunk> _worldChunks = [];
    private readonly Dictionary<object, WorldSharedModel> _worldShared = [];
    private readonly ConcurrentDictionary<object, byte> _worldResident = new();
    private readonly Dictionary<object, WorldTextureSlot> _worldTextures = [];
    private readonly HashSet<WorldTextureSlot> _worldStreamed = [];
    private readonly Channel<(WorldTextureSlot Slot, uint Size)> _detailQueue = Channel.CreateUnbounded<(WorldTextureSlot, uint)>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentQueue<(WorldTextureSlot Slot, uint Size, RenderTexture? Texture)> _detailDone = new();
    private readonly Matrix4x4[] _cascadeVp = new Matrix4x4[CascadeCount];
    private readonly bool[] _cascadeDirty = new bool[CascadeCount];
    private WorldPipelines? _worldPipelines;
    private ConstantPool? _worldConstants;
    private (object Key, WorldChunk Chunk, WorldGpuChunk Gpu, IEnumerator<bool> Steps)? _worldUpload;
    private TargetTexture? _cascades;
    private TargetTexture? _gAlbedo, _gNormal, _gSpecular;
    private int _gWidth, _gHeight;
    private ID3D12Resource? _lodTexture;
    private int _lodSrv = -1;
    private object? _lodIdentity;
    private int _lodRows;
    private bool _lodReadable;
    private ID3D12Resource?[] _volumeShape = new ID3D12Resource?[2], _volumeIndices = new ID3D12Resource?[2], _volumeLights = new ID3D12Resource?[2];
    private readonly int[] _volumeShapeView = [-1, -1], _volumeLightView = [-1, -1];
    private readonly uint[] _volumeIndexCount = new uint[2], _volumeCount = new uint[2];
    private IReadOnlyList<WorldLightVolume>? _volumeSource;
    private bool _volumesDirty;
    private float[]? _spriteSource;
    private bool _spritesDirty;
    private ID3D12Resource? _sprites;
    private int _spriteView = -1;
    private uint _spriteCount;
    private float[]? _waterSource;
    private Vector4[] _waterHoles = [];
    private bool _waterDirty;
    private ID3D12Resource? _waterMesh;
    private int _waterView = -1;
    private uint _waterCount;
    private Task? _detailWorker;
    private int _detailInFlight;
    private double _detailAt = double.NegativeInfinity;
    private Vector3 _detailEye = new(float.NaN);
    private bool _detailDirty;
    private long _worldTextureBytes, _worldDetailBytes, _worldSharedBytes;
    private int _worldChunkVersion;
    private int _worldBacklog;
    private (int Version, Matrix4x4 View, Vector3 Light, float Aspect)? _shadowState;
    private bool _shadowFilled;
    private int _shadowTurn;
    private (int Version, Vector3 Min, Vector3 Max)? _worldBounds;
    private double _lastCpuMs = 8;

    public event Action<object>? WorldChunkIncomplete;

    public event Action? WorldUploadsDrained;

    public event Action? WorldDetailReady;

    public Func<ulong, uint, RenderTexture?>? WorldTextureSource { get; set; }

    public int WorldBacklog => Volatile.Read(ref _worldBacklog) + _worldPending.Count;

    public int WorldChunkCount => _worldChunks.Count;

    public long WorldTextureBytes => _worldTextureBytes;

    public long WorldDetailBytes => _worldDetailBytes;

    public bool WorldBusy => _worldUpload is not null || _worldWork.Count > 0 || !_detailDone.IsEmpty || _detailDirty;

    public bool IsWorldResident(object key) => _worldResident.ContainsKey(key);

    public void AddWorldChunk(object key, WorldChunk chunk) => _worldPending.Enqueue((key, chunk));

    public void RemoveWorldChunk(object key) => _worldPending.Enqueue((key, null));

    public void SetWorldLightVolumes(IReadOnlyList<WorldLightVolume>? lights)
    {
        _volumeSource = lights;
        _volumesDirty = true;
    }

    public void SetWorldSprites(float[]? yUpLights)
    {
        _spriteSource = yUpLights;
        _spritesDirty = true;
    }

    public void SetWorldWater(float[]? yUpTriangles, IReadOnlyList<Vector4> holes)
    {
        _waterSource = yUpTriangles;
        _waterHoles = [.. holes];
        _waterDirty = true;
    }

    private void ProcessWorld(ID3D12GraphicsCommandList list)
    {
        bool dequeued = false;
        while (_worldPending.TryDequeue(out var op))
        {
            dequeued = true;
            _worldWork.RemoveAll(w => w.Key.Equals(op.Key));
            if (_worldUpload is { } current && current.Key.Equals(op.Key))
            {
                FreeWorldChunk(current.Gpu);
                _worldUpload = null;
            }
            _worldChunkVersion++;
            if (_worldChunks.Remove(op.Key, out var old)) FreeWorldChunk(old);
            if (op.Chunk is { } chunk) _worldWork.Add((op.Key, chunk));
        }
        var clock = Stopwatch.StartNew();
        double budget = _worldWork.Count > 0 || _worldUpload is not null ? Math.Clamp(_lastCpuMs * 0.5, UploadBudgetMs, MaxUploadBudgetMs) : UploadBudgetMs;
        bool finished = false;
        while (clock.Elapsed.TotalMilliseconds < budget)
        {
            if (_worldUpload is null)
            {
                if (_worldWork.Count == 0) break;
                var (key, chunk) = _worldWork[0];
                _worldWork.RemoveAt(0);
                var gpu = new WorldGpuChunk();
                _worldUpload = (key, chunk, gpu, UploadWorldChunk(list, key, chunk, gpu).GetEnumerator());
            }
            var upload = _worldUpload.Value;
            if (upload.Steps.MoveNext()) continue;
            _worldChunks[upload.Key] = upload.Gpu;
            _worldChunkVersion++;
            upload.Chunk.Uploaded?.Invoke();
            _worldUpload = null;
            finished = true;
            _detailDirty = true;
        }
        ApplyDetail(list, clock, budget);
        TrimShared(false);
        bool busy = _worldUpload is not null || _worldWork.Count > 0;
        Volatile.Write(ref _worldBacklog, _worldWork.Count + (_worldUpload is null ? 0 : 1));
        if ((finished || dequeued) && !busy) WorldUploadsDrained?.Invoke();
    }

    private IEnumerable<bool> UploadWorldChunk(ID3D12GraphicsCommandList list, object key, WorldChunk chunk, WorldGpuChunk gpu)
    {
        foreach (var b in chunk.Batches)
        {
            if (b.Mesh.Indices.Length == 0) continue;
            var mesh = UploadWorldMesh(list, b.Mesh, gpu);
            gpu.Owned.Add(mesh);
            gpu.Batches.Add(new WorldGpuBatch(mesh, b.Center, b.Radius, b.Small, b.Triangles, b.LodIds));
            yield return true;
        }
        bool incomplete = false;
        var models = new Dictionary<object, List<WorldGpuMesh>>();
        foreach (var group in chunk.Groups)
        {
            if (!models.TryGetValue(group.ModelKey, out var meshes))
            {
                if (_worldShared.TryGetValue(group.ModelKey, out var known))
                {
                    known.Refs++;
                    meshes = known.Meshes;
                    gpu.Shared.Add(group.ModelKey);
                }
                else if (group.Meshes is { Count: > 0 } source)
                {
                    var holder = new WorldGpuChunk();
                    meshes = [];
                    long bytes = 0;
                    foreach (var m in source)
                        if (m.Indices.Length > 0)
                        {
                            var uploaded = UploadWorldMesh(list, m, holder);
                            bytes += uploaded.Bytes;
                            meshes.Add(uploaded);
                        }
                    holder.Owned.AddRange(meshes);
                    _worldShared[group.ModelKey] = new WorldSharedModel(holder, meshes, bytes) { Refs = 1 };
                    _worldResident[group.ModelKey] = 0;
                    _worldSharedBytes += bytes;
                    gpu.Shared.Add(group.ModelKey);
                }
                else
                {
                    meshes = [];
                    incomplete = true;
                }
                models[group.ModelKey] = meshes;
            }
            if (meshes.Count > 0 && group.Transforms.Length > 0)
            {
                var instances = _uploader.CreateBuffer<Matrix4x4>(list, group.Transforms, ResourceStates.NonPixelShaderResource);
                int view = _uploader.StructuredView(instances, group.Transforms.Length * 4, 16);
                gpu.Groups.Add(new WorldGpuGroup(meshes, instances, view, group.Transforms.Length, group.Center, group.Radius, group.Small)
                {
                    MaxDistance = group.MaxDistance,
                    LodIds = group.LodIds,
                });
            }
            yield return true;
        }
        if (incomplete) WorldChunkIncomplete?.Invoke(key);
    }

    private WorldGpuMesh UploadWorldMesh(ID3D12GraphicsCommandList list, WorldMesh m, WorldGpuChunk owner)
    {
        int vertexCount = m.Vertices.Length / WorldMesh.Stride;
        var vertices = _uploader.CreateBuffer<float>(list, m.Vertices, ResourceStates.NonPixelShaderResource);
        int view = _uploader.StructuredView(vertices, vertexCount, RenderVertex.Size);
        bool shortIndices = vertexCount <= ushort.MaxValue + 1;
        ID3D12Resource indices;
        long bytes = (long)m.Vertices.Length * sizeof(float);
        if (shortIndices)
        {
            var narrow = new ushort[m.Indices.Length];
            for (int k = 0; k < narrow.Length; k++) narrow[k] = (ushort)m.Indices[k];
            indices = _uploader.CreateBuffer<ushort>(list, narrow, ResourceStates.IndexBuffer);
            bytes += narrow.Length * 2L;
        }
        else
        {
            indices = _uploader.CreateBuffer<uint>(list, m.Indices, ResourceStates.IndexBuffer);
            bytes += m.Indices.Length * 4L;
        }
        var mat = m.Material;
        WorldTextureSlot? albedo = null;
        bool isArray = false;
        if (mat.AlbedoArray is { Count: > 0 } layers && mat.ArrayKey is { } arrayKey)
        {
            albedo = AcquireArray(list, owner, arrayKey, layers);
            isArray = albedo is not null;
        }
        if (albedo is null && mat.Albedo is { } a) albedo = AcquireWorldTexture(list, owner, a);
        var normal = mat.Normal is { } n ? AcquireWorldTexture(list, owner, n) : null;
        var specular = mat.Specular is { } s ? AcquireWorldTexture(list, owner, s) : null;
        var mask = mat.Mask is { } mk && mat.Layers.Count > 0 ? AcquireWorldTexture(list, owner, mk) : null;
        WorldTextureSlot[] layerSlots = mask is null ? [] : [.. mat.Layers.Take(4).Select(l => AcquireWorldTexture(list, owner, l)).OfType<WorldTextureSlot>()];
        return new WorldGpuMesh
        {
            Vertices = vertices,
            Indices = indices,
            VertexView = view,
            IndexCount = (uint)m.Indices.Length,
            ShortIndices = shortIndices,
            Material = mat,
            Albedo = albedo,
            Normal = normal,
            Specular = specular,
            Mask = mask,
            Layers = layerSlots,
            IsArray = isArray,
            Bytes = bytes,
        };
    }

    private WorldTextureSlot? AcquireWorldTexture(ID3D12GraphicsCommandList list, WorldGpuChunk owner, WorldTexture t)
    {
        object key = t.Key;
        if (_worldTextures.TryGetValue(key, out var slot))
        {
            slot.Refs++;
            owner.Textures.Add(key);
            return slot;
        }
        var created = _uploader.CreateTexture(list, t.Texture);
        if (created is null) return null;
        slot = new WorldTextureSlot(key) { Refs = 1, Texture = created, Base = Math.Max(t.Texture.Width, t.Texture.Height) };
        slot.Size = slot.Base;
        _worldTextures[key] = slot;
        owner.Textures.Add(key);
        _worldTextureBytes += created.Bytes;
        if (t.StreamHash != 0 && WorldTextureSource is not null)
        {
            slot.Hash = t.StreamHash;
            _worldStreamed.Add(slot);
        }
        return slot;
    }

    private unsafe WorldTextureSlot? AcquireArray(ID3D12GraphicsCommandList list, WorldGpuChunk owner, object key, IReadOnlyList<RenderTexture> layers)
    {
        if (_worldTextures.TryGetValue(key, out var existing))
        {
            existing.Refs++;
            owner.Textures.Add(key);
            return existing;
        }
        var first = layers[0];
        if (!TextureFormats.IsUsable(first) || !first.IsBlockCompressed) return null;
        var format = first.Format.ToDxgi();
        int levels = first.Levels.Length;
        var desc = ResourceDescription.Texture2D(format, first.Width, first.Height, (ushort)layers.Count, (ushort)levels);
        var resource = _device.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, desc, ResourceStates.CopyDest);
        resource.Name = "RageForge world texture array";
        int subresources = levels * layers.Count;
        var layouts = new PlacedSubresourceFootPrint[subresources];
        var rows = new uint[subresources];
        var rowSizes = new ulong[subresources];
        _device.Device.GetCopyableFootprints(desc, 0, (uint)subresources, 0, layouts, rows, rowSizes, out ulong total);
        var stage = StageWorld(total);
        int unit = RenderTexture.BlockBytes(first.Format);
        long bytes = 0;
        for (int layer = 0; layer < layers.Count; layer++)
        {
            var t = layers[layer];
            if (t.Format != first.Format || t.Width != first.Width || t.Height != first.Height || t.Levels.Length != levels || !TextureFormats.IsUsable(t)) continue;
            for (int level = 0; level < levels; level++)
            {
                int sub = layer * levels + level;
                var layout = layouts[sub];
                uint w = Math.Max(1u, first.Width >> level);
                int pitch = (int)((w + 3) / 4) * unit;
                int copy = (int)Math.Min((ulong)pitch, rowSizes[sub]);
                var data = t.Levels[level];
                for (int r = 0; r < rows[sub]; r++)
                {
                    int from = r * pitch;
                    if (from + copy > data.Length) break;
                    data.AsSpan(from, copy).CopyTo(new Span<byte>(stage.Cpu + layout.Offset + (ulong)r * layout.Footprint.RowPitch, copy));
                }
                bytes += data.Length;
                var placed = new PlacedSubresourceFootPrint { Offset = stage.Offset + layout.Offset, Footprint = layout.Footprint };
                list.CopyTextureRegion(new TextureCopyLocation(resource, (uint)sub), 0, 0, 0, new TextureCopyLocation(stage.Resource, placed), null);
            }
        }
        list.ResourceBarrierTransition(resource, ResourceStates.CopyDest, ShaderRead);
        int srv = _device.Resources.Allocate();
        _device.Device.CreateShaderResourceView(resource, new ShaderResourceViewDescription
        {
            Format = format,
            ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Texture2DArray,
            Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
            Texture2DArray = new Texture2DArrayShaderResourceView { MipLevels = (uint)levels, ArraySize = (uint)layers.Count },
        }, _device.Resources.Cpu(srv));
        var slot = new WorldTextureSlot(key) { Refs = 1, Texture = new GpuTexture(_device, resource, srv, bytes), Base = Math.Max(first.Width, first.Height) };
        slot.Size = slot.Base;
        _worldTextures[key] = slot;
        owner.Textures.Add(key);
        _worldTextureBytes += bytes;
        return slot;
    }

    private unsafe UploadAllocation StageWorld(ulong size)
    {
        if (_ring.TryAllocate(size, 512, out var allocation)) return allocation;
        var buffer = _device.CreateBuffer(size, HeapType.Upload, ResourceStates.GenericRead);
        void* mapped;
        buffer.Map(0, null, &mapped).CheckError();
        _device.Retire(buffer);
        return new UploadAllocation(buffer, 0, (byte*)mapped, buffer.GPUVirtualAddress);
    }

    private void ReleaseWorldTexture(object key)
    {
        if (!_worldTextures.TryGetValue(key, out var slot)) return;
        if (--slot.Refs > 0) return;
        _device.Retire(slot.Texture);
        slot.Dead = true;
        _worldTextureBytes -= slot.Bytes;
        if (slot.Size > slot.Base) _worldDetailBytes -= slot.Bytes;
        slot.Texture = null;
        _worldTextures.Remove(key);
        _worldStreamed.Remove(slot);
    }

    private void FreeWorldMesh(WorldGpuMesh m)
    {
        if (m.Constants.Page >= 0) _device.Retire(new PoolLease(_worldConstants!, m.Constants));
        _device.Retire(new DescriptorLease(_device.Resources, m.VertexView));
        _device.Retire(m);
    }

    private void FreeWorldChunk(WorldGpuChunk c)
    {
        foreach (var g in c.Groups)
        {
            _device.Retire(new DescriptorLease(_device.Resources, g.InstanceView));
            _device.Retire(g.Instances);
        }
        foreach (var m in c.Owned) FreeWorldMesh(m);
        foreach (var t in c.Textures) ReleaseWorldTexture(t);
        foreach (var key in c.Shared)
            if (_worldShared.TryGetValue(key, out var model) && --model.Refs <= 0)
            {
                model.Refs = 0;
                model.ReleasedAt = _worldClock.Elapsed.TotalSeconds;
            }
        c.Shared.Clear();
    }

    private void TrimShared(bool all)
    {
        long spare = _worldShared.Values.Where(m => m.Refs == 0).Sum(m => m.Bytes);
        if (!all && spare <= SpareSharedBytes) return;
        foreach (var (key, model) in _worldShared.Where(kv => kv.Value.Refs == 0).OrderBy(kv => kv.Value.ReleasedAt).ToList())
        {
            if (!all && spare <= SpareSharedBytes) break;
            FreeWorldChunk(model.Holder);
            _worldShared.Remove(key);
            _worldResident.TryRemove(key, out _);
            spare -= model.Bytes;
            _worldSharedBytes -= model.Bytes;
        }
    }

    private sealed class PoolLease(ConstantPool pool, (int Page, int Block) slot) : IDisposable
    {
        public void Dispose() => pool.Free(slot);
    }

    private static uint DetailFor(Vector3 eye, Vector3 center, float radius)
    {
        if (!float.IsFinite(radius)) return 0;
        float d = MathF.Max(Vector3.Distance(eye, center) - radius, 1f);
        if (d > DetailRange) return 0;
        float texels = MathF.Min(DetailScale / d, DetailMax);
        return texels < 1f ? 0 : 1u << (int)MathF.Log2(texels);
    }

    private static void Want(WorldGpuMesh m, uint size)
    {
        if (size == 0) return;
        Want(m.Albedo, size);
        Want(m.Normal, size);
        Want(m.Mask, size);
        foreach (var l in m.Layers) Want(l, size);
    }

    private static void Want(WorldTextureSlot? t, uint size)
    {
        if (t is not null && t.Hash != 0 && size > t.Wanted) t.Wanted = size;
    }

    private void UpdateDetail(Vector3 eye, bool moving)
    {
        if (WorldTextureSource is null || _worldStreamed.Count == 0)
        {
            _detailDirty = false;
            return;
        }
        double now = _worldClock.Elapsed.TotalSeconds;
        bool due = now - _detailAt >= DetailInterval;
        bool settled = !moving && (_detailDirty || eye != _detailEye) && now - _detailAt >= DetailSettle;
        if (!due && !settled) return;
        _detailAt = now;
        _detailEye = eye;
        _detailDirty = false;
        foreach (var t in _worldStreamed) t.Wanted = 0;
        foreach (var chunk in _worldChunks.Values)
        {
            foreach (var b in chunk.Batches) Want(b.Mesh, DetailFor(eye, b.Center, b.Radius));
            foreach (var g in chunk.Groups)
            {
                uint size = DetailFor(eye, g.Center, g.Radius);
                if (size == 0) continue;
                foreach (var m in g.Meshes) Want(m, size);
            }
        }
        var upgrades = new List<WorldTextureSlot>();
        var downgrades = new List<WorldTextureSlot>();
        foreach (var t in _worldStreamed)
        {
            uint target = Math.Min(Math.Max(t.Wanted, t.Base), t.Ceiling);
            if (target >= t.Size) t.LastWanted = now;
            if (t.Pending != 0) continue;
            if (target > t.Size) upgrades.Add(t);
            else if (t.Size > t.Base && target < t.Size) downgrades.Add(t);
        }
        long projected = _worldDetailBytes;
        var evictable = projected + (DetailBudget >> 4) > DetailBudget
            ? _worldStreamed.Where(t => t.Pending == 0 && t.Size > t.Base).OrderBy(t => t.Wanted).ThenBy(t => t.LastWanted).ToList()
            : [];
        int evicted = 0;
        while (projected > DetailBudget && evicted < evictable.Count && _detailInFlight < DetailInFlight * 2)
        {
            var t = evictable[evicted++];
            projected -= t.Bytes;
            RequestDetail(t, t.Base);
        }
        foreach (var t in upgrades.OrderByDescending(t => t.Wanted).ThenBy(t => t.Size))
        {
            if (_detailInFlight >= DetailInFlight) break;
            uint target = Math.Min(Math.Max(t.Wanted, t.Base), t.Ceiling);
            long estimate = t.Bytes * ((long)target * target) / Math.Max(1L, (long)t.Size * t.Size);
            while (projected + estimate > DetailBudget && evicted < evictable.Count && evictable[evicted].Wanted < t.Wanted)
            {
                var victim = evictable[evicted++];
                if (victim.Pending != 0) continue;
                projected -= victim.Bytes;
                RequestDetail(victim, victim.Base);
            }
            if (projected + estimate > DetailBudget) break;
            projected += estimate;
            RequestDetail(t, target);
        }
        foreach (var t in downgrades)
        {
            if (_detailInFlight >= DetailInFlight) break;
            if (now - t.LastWanted < DetailLinger) continue;
            RequestDetail(t, Math.Max(t.Wanted, t.Base));
        }
    }

    private void RequestDetail(WorldTextureSlot t, uint size)
    {
        if (t.Pending != 0 || size == t.Size) return;
        t.Pending = size;
        _detailInFlight++;
        _detailWorker ??= Task.Run(DetailWorker);
        _detailQueue.Writer.TryWrite((t, size));
    }

    private async Task DetailWorker()
    {
        await foreach (var (slot, size) in _detailQueue.Reader.ReadAllAsync())
        {
            RenderTexture? texture = null;
            if (!slot.Dead && WorldTextureSource is { } source)
            {
                try { texture = source(slot.Hash, size); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException) { texture = null; }
            }
            _detailDone.Enqueue((slot, size, texture));
            WorldDetailReady?.Invoke();
        }
    }

    private void ApplyDetail(ID3D12GraphicsCommandList list, Stopwatch clock, double budget)
    {
        bool first = true;
        while ((first || clock.Elapsed.TotalMilliseconds < budget) && _detailDone.TryDequeue(out var r))
        {
            _detailInFlight--;
            var t = r.Slot;
            t.Pending = 0;
            _detailDirty = true;
            if (t.Dead) continue;
            if (r.Texture is not { } texture)
            {
                if (r.Size > t.Size) t.Ceiling = t.Size;
                continue;
            }
            uint got = Math.Max(texture.Width, texture.Height);
            if (r.Size > t.Size && got <= t.Size)
            {
                t.Ceiling = t.Size;
                continue;
            }
            if (got < r.Size) t.Ceiling = got;
            if (got == t.Size) continue;
            var created = _uploader.CreateTexture(list, texture);
            if (created is null) continue;
            first = false;
            long old = t.Bytes;
            _device.Retire(t.Texture);
            _worldTextureBytes += created.Bytes - old;
            if (t.Size > t.Base) _worldDetailBytes -= old;
            t.Texture = created;
            t.Size = got;
            t.Version++;
            if (t.Size > t.Base) _worldDetailBytes += created.Bytes;
        }
    }

    private void UpdateVisibility(ID3D12GraphicsCommandList list, WorldVisibility? visibility)
    {
        if (visibility is null) return;
        bool fresh = _lodTexture is null || !ReferenceEquals(_lodIdentity, visibility.Identity) || _lodRows != visibility.Rows;
        if (fresh)
        {
            _device.Retire(_lodTexture);
            if (_lodSrv >= 0) _device.Retire(new DescriptorLease(_device.Resources, _lodSrv));
            var desc = ResourceDescription.Texture2D(Format.R8_UNorm, (uint)visibility.Width, (uint)Math.Max(1, visibility.Rows), 1, 1);
            _lodTexture = _device.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, desc, ResourceStates.CopyDest);
            _lodTexture.Name = "RageForge LOD visibility";
            _lodSrv = _device.Resources.Allocate();
            _device.Device.CreateShaderResourceView(_lodTexture, new ShaderResourceViewDescription
            {
                Format = Format.R8_UNorm,
                ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Texture2D,
                Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
                Texture2D = new Texture2DShaderResourceView { MipLevels = 1 },
            }, _device.Resources.Cpu(_lodSrv));
            _lodIdentity = visibility.Identity;
            _lodRows = visibility.Rows;
            _lodReadable = false;
        }
        var dirty = fresh ? (0, Math.Max(1, visibility.Rows)) : visibility.Dirty;
        if (dirty is not { } d || d.Item2 <= 0 || visibility.Rows <= 0) return;
        if (_lodReadable) list.ResourceBarrierTransition(_lodTexture!, ShaderRead, ResourceStates.CopyDest);
        CopyRows(list, _lodTexture!, visibility.Visible, visibility.Width, d.Item1, Math.Min(d.Item2, visibility.Rows - d.Item1));
        list.ResourceBarrierTransition(_lodTexture!, ResourceStates.CopyDest, ShaderRead);
        _lodReadable = true;
        _worldChunkVersion++;
    }

    private unsafe void CopyRows(ID3D12GraphicsCommandList list, ID3D12Resource texture, byte[] data, int width, int firstRow, int rows)
    {
        if (rows <= 0) return;
        uint pitch = (uint)((width + 255) & ~255);
        var stage = StageWorld(pitch * (ulong)rows);
        for (int r = 0; r < rows; r++)
        {
            int from = (firstRow + r) * width;
            if (from + width > data.Length) break;
            data.AsSpan(from, width).CopyTo(new Span<byte>(stage.Cpu + (ulong)r * pitch, width));
        }
        var footprint = new PlacedSubresourceFootPrint
        {
            Offset = stage.Offset,
            Footprint = new SubresourceFootPrint(Format.R8_UNorm, (uint)width, (uint)rows, 1, pitch),
        };
        list.CopyTextureRegion(new TextureCopyLocation(texture, 0), 0, (uint)firstRow, 0, new TextureCopyLocation(stage.Resource, footprint), null);
    }

    private bool LodHidden(int[] ids, WorldVisibility? visibility, ref int checkedVersion, ref bool hidden)
    {
        if (ids.Length == 0 || visibility is null) return false;
        if (checkedVersion != visibility.Version)
        {
            hidden = !visibility.AnyVisible(ids);
            checkedVersion = visibility.Version;
        }
        return hidden;
    }

    private bool Hidden(WorldGpuBatch b, WorldVisibility? v) => LodHidden(b.LodIds, v, ref b.CheckedVersion, ref b.Hidden);

    private bool Hidden(WorldGpuGroup g, WorldVisibility? v) => LodHidden(g.LodIds, v, ref g.CheckedVersion, ref g.Hidden);

    private static Vector4[] FrustumPlanes(Matrix4x4 m)
    {
        var c1 = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var c2 = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var c3 = new Vector4(m.M13, m.M23, m.M33, m.M43);
        var c4 = new Vector4(m.M14, m.M24, m.M34, m.M44);
        Vector4[] planes = [c4 + c1, c4 - c1, c4 + c2, c4 - c2, c3, c4 - c3];
        for (int i = 0; i < planes.Length; i++)
        {
            float len = new Vector3(planes[i].X, planes[i].Y, planes[i].Z).Length();
            if (len > 0) planes[i] /= len;
        }
        return planes;
    }

    private static bool InView(Vector4[] planes, Vector3 eye, Vector3 c, float radius, bool small, float smallDistance, int count = 6)
    {
        if (float.IsInfinity(radius)) return true;
        if (small && Vector3.Distance(c, eye) - radius > smallDistance) return false;
        for (int i = 0; i < count; i++)
        {
            var pl = planes[i];
            if (pl.X * c.X + pl.Y * c.Y + pl.Z * c.Z + pl.W < -radius) return false;
        }
        return true;
    }

    private ulong MeshConstants(WorldGpuMesh m)
    {
        int version = m.TextureVersion();
        if (m.Constants.Page >= 0 && m.ConstantsVersion == version) return m.ConstantsGpu;
        _worldConstants ??= new ConstantPool(_device);
        if (m.Constants.Page >= 0) _device.Retire(new PoolLease(_worldConstants, m.Constants));
        m.Constants = _worldConstants.Allocate();
        m.ConstantsVersion = version;
        m.ConstantsGpu = _worldConstants.Gpu(m.Constants);
        var mat = m.Material;
        var look = mat.Look;
        bool texture = m.Albedo is not null;
        var flags = WorldDrawFlags.None;
        if (texture) flags |= WorldDrawFlags.Texture;
        if (m.IsArray) flags |= WorldDrawFlags.Array;
        if (m.Normal is not null) flags |= WorldDrawFlags.Normal;
        if (m.Specular is not null) flags |= WorldDrawFlags.Specular;
        if (mat.Cutout) flags |= WorldDrawFlags.Cutout;
        if (m.Coverage) flags |= WorldDrawFlags.Coverage;
        if (m.Blend) flags |= WorldDrawFlags.Blend;
        if (mat.Billboard) flags |= WorldDrawFlags.Billboard;
        if ((mat.Cutout || mat.Coverage) && texture) flags |= WorldDrawFlags.Masked;
        var draw = new DrawConstants
        {
            VertexBuffer = (uint)m.VertexView,
            AlbedoTex = m.IsArray ? 0u : (uint)(m.Albedo?.Srv ?? 0),
            NormalTex = (uint)(m.Normal?.Srv ?? 0),
            SpecularTex = (uint)(m.Specular?.Srv ?? 0),
            Flags = m.Normal is not null ? DrawFlags.Normal : DrawFlags.None,
            Bumpiness = mat.Bumpiness,
            SpecularIntensity = m.Specular is null ? 0f : mat.SpecularIntensity,
            LookModel = look.Model,
            LookSurface = look.Surface,
            LookSheen = look.Sheen,
            LookCoat = look.Coat,
            LookLobes = look.Lobes,
            LookScatter = look.Scatter,
            LookGlow = look.Glow,
            AlphaReference = 0.5f,
        };
        var world = new WorldDrawConstants
        {
            Flags = flags,
            MaskTex = (uint)(m.Mask?.Srv ?? 0),
            LayerCount = m.Mask is null ? 0u : (uint)m.Layers.Length,
            ArrayTex = m.IsArray ? (uint)m.Albedo!.Srv : 0u,
            LayerTex = new UInt4(Layer(m, 0), Layer(m, 1), Layer(m, 2), Layer(m, 3)),
            EmissiveKind = texture ? mat.Emissive : 0u,
        };
        _worldConstants.Write(m.Constants, 0, draw);
        _worldConstants.Write(m.Constants, 256, world);
        return m.ConstantsGpu;
    }

    private static uint Layer(WorldGpuMesh m, int i) => i < m.Layers.Length ? (uint)m.Layers[i].Srv : 0u;

    private void DrawWorld(ID3D12GraphicsCommandList list, WorldGpuMesh m, uint cascade, WorldGpuGroup? group, ref int draws, ref long triangles)
    {
        ulong cb = MeshConstants(m);
        uint[] pass = [cascade, 0, (uint)(group?.InstanceView ?? 0), group is null ? 0u : 1u];
        list.SetGraphicsRoot32BitConstants(1, pass.AsSpan());
        list.SetGraphicsRootConstantBufferView(2, cb);
        list.SetGraphicsRootConstantBufferView(4, cb + 256);
        uint indexBytes = m.IndexCount * (m.ShortIndices ? 2u : 4u);
        list.IASetIndexBuffer(new IndexBufferView(m.Indices.GPUVirtualAddress, indexBytes, m.ShortIndices ? Format.R16_UInt : Format.R32_UInt));
        uint instances = (uint)(group?.Count ?? 1);
        list.DrawIndexedInstanced(m.IndexCount, instances, 0, 0, 0);
        draws++;
        triangles += m.IndexCount / 3 * (long)instances;
    }

    private void PrepareWorldConstants(ref FrameConstants c, FrameRequest frame, WorldFrame world, ScreenTargets t)
    {
        var model = world.ModelToWorld;
        if (!Matrix4x4.Invert(model, out var toModel)) toModel = Matrix4x4.Identity;
        c.ModelMatrix = model;
        c.EyeModel = V4(Vector3.Transform(frame.Camera.Eye, toModel), frame.Camera.PixelAngle(t.Height));
        var light = frame.Sky.KeyDirection == Vector3.Zero ? Vector3.UnitY : Vector3.Normalize(frame.Sky.KeyDirection);
        c.LightModel = V4(Vector3.Normalize(Vector3.TransformNormal(light, toModel)));
        c.ShadowParams = new Vector4(1f / CascadeSize, WorldShadowBias, 0f, 0f);
        c.Bindings2.Z &= ~(uint)(FrameFlags.Shadows | FrameFlags.Occlusion | FrameFlags.Studio);
    }

    private static Vector3[] SliceCorners(Matrix4x4 viewInverse, float aspect, float near, float far, float fieldOfView)
    {
        float t = MathF.Tan(fieldOfView * 0.5f);
        var corners = new Vector3[8];
        int k = 0;
        foreach (float d in new[] { near, far })
            foreach (var (sx, sy) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
                corners[k++] = Vector3.Transform(new Vector3(sx * t * aspect * d, sy * t * d, -d), viewInverse);
        return corners;
    }

    private static readonly Vector3[] AabbCorners =
    [
        new(1f, 1f, -1f), new(-1f, 1f, -1f), new(1f, -1f, -1f), new(-1f, -1f, -1f),
        new(1f, 1f, 1f), new(-1f, 1f, 1f), new(1f, -1f, 1f), new(-1f, -1f, 1f),
    ];

    private static readonly int[] AabbTriangles = [0, 1, 2, 1, 2, 3, 4, 5, 6, 5, 6, 7, 0, 2, 4, 2, 4, 6, 1, 3, 5, 3, 5, 7, 0, 1, 4, 1, 4, 5, 2, 3, 6, 3, 6, 7];

    private Vector3[]? SceneCorners(Matrix4x4 lightView)
    {
        if (_worldBounds is not { } cached || cached.Version != _worldChunkVersion)
        {
            var lo = new Vector3(float.MaxValue);
            var hi = new Vector3(float.MinValue);
            foreach (var chunk in _worldChunks.Values)
            {
                foreach (var b in chunk.Batches)
                    if (float.IsFinite(b.Radius))
                    {
                        lo = Vector3.Min(lo, b.Center - new Vector3(b.Radius));
                        hi = Vector3.Max(hi, b.Center + new Vector3(b.Radius));
                    }
                foreach (var g in chunk.Groups)
                {
                    lo = Vector3.Min(lo, g.Center - new Vector3(g.Radius));
                    hi = Vector3.Max(hi, g.Center + new Vector3(g.Radius));
                }
            }
            _worldBounds = cached = (_worldChunkVersion, lo, hi);
        }
        var (_, min, max) = cached;
        if (min.X > max.X) return null;
        min -= new Vector3(100f);
        max += new Vector3(100f);
        var centre = (min + max) * 0.5f;
        var extent = (max - min) * 0.5f;
        return [.. AabbCorners.Select(c => Vector3.Transform(c * extent + centre, lightView))];
    }

    private static (float Near, float Far)? NearAndFar(Vector3[]? points, float minX, float maxX, float minY, float maxY)
    {
        if (points is null) return null;
        float near = float.MaxValue, far = float.MinValue;
        var triangles = new (Vector3 A, Vector3 B, Vector3 C, bool Culled)[16];
        var pass = new int[3];
        for (int t = 0; t < 12; t++)
        {
            triangles[0] = (points[AabbTriangles[t * 3]], points[AabbTriangles[t * 3 + 1]], points[AabbTriangles[t * 3 + 2]], false);
            int count = 1;
            for (int plane = 0; plane < 4; plane++)
            {
                float edge = plane switch { 0 => minX, 1 => maxX, 2 => minY, _ => maxY };
                int axis = plane < 2 ? 0 : 1;
                for (int i = 0; i < count; i++)
                {
                    if (triangles[i].Culled) continue;
                    var tri = triangles[i];
                    Vector3[] pts = [tri.A, tri.B, tri.C];
                    int inside = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        float v = axis == 0 ? pts[k].X : pts[k].Y;
                        pass[k] = plane % 2 == 0 ? (v > edge ? 1 : 0) : (v < edge ? 1 : 0);
                        inside += pass[k];
                    }
                    if (pass[1] != 0 && pass[0] == 0) { (pts[0], pts[1]) = (pts[1], pts[0]); pass[0] = 1; pass[1] = 0; }
                    if (pass[2] != 0 && pass[1] == 0) { (pts[1], pts[2]) = (pts[2], pts[1]); pass[1] = 1; pass[2] = 0; }
                    if (pass[1] != 0 && pass[0] == 0) { (pts[0], pts[1]) = (pts[1], pts[0]); pass[0] = 1; pass[1] = 0; }
                    float Axis(Vector3 v) => axis == 0 ? v.X : v.Y;
                    if (inside == 0)
                        triangles[i] = (pts[0], pts[1], pts[2], true);
                    else if (inside == 1)
                    {
                        var d01 = pts[1] - pts[0];
                        var d02 = pts[2] - pts[0];
                        float hit = edge - Axis(pts[0]);
                        var p01 = pts[0] + d01 * (hit / Axis(d01));
                        var p02 = pts[0] + d02 * (hit / Axis(d02));
                        triangles[i] = (pts[0], p02, p01, false);
                    }
                    else if (inside == 2)
                    {
                        if (count >= triangles.Length) continue;
                        triangles[count] = triangles[i + 1];
                        var d20 = pts[0] - pts[2];
                        var d21 = pts[1] - pts[2];
                        float hit = edge - Axis(pts[2]);
                        var p20 = pts[2] + d20 * (hit / Axis(d20));
                        var p21 = pts[2] + d21 * (hit / Axis(d21));
                        triangles[i + 1] = (pts[0], pts[1], p20, false);
                        triangles[i] = (pts[1], p20, p21, false);
                        count++;
                        i++;
                    }
                    else
                        triangles[i] = (pts[0], pts[1], pts[2], false);
                }
            }
            for (int i = 0; i < count; i++)
            {
                if (triangles[i].Culled) continue;
                foreach (float z in new[] { triangles[i].A.Z, triangles[i].B.Z, triangles[i].C.Z })
                {
                    near = MathF.Min(near, z);
                    far = MathF.Max(far, z);
                }
            }
        }
        return near <= far ? (near, far) : null;
    }

    private bool RenderCascades(ID3D12GraphicsCommandList list, FrameRequest frame, WorldFrame world, ScreenTargets t, float aspect, ref int draws, ref long triangles)
    {
        var light = frame.Sky.KeyDirection;
        var camera = frame.Camera;
        if (!world.Shadows || world.Night >= 0.5f || light.Y < 0.05f || !Matrix4x4.Invert(camera.View, out var viewInverse)) return false;
        _cascades ??= TargetTexture.Depth(_device, CascadeSize * CascadeCount, CascadeSize, 1, 1f, "RageForge world cascades");
        var dir = Vector3.Normalize(light);
        var state = (_worldChunkVersion, camera.View, dir, aspect);
        bool dirty = Array.IndexOf(_cascadeDirty, true) >= 0;
        if (_shadowState == state && !dirty) return true;
        if (_shadowState != state)
        {
            _shadowState = state;
            Array.Fill(_cascadeDirty, true);
        }
        var lightView = Matrix4x4.CreateLookAt(dir, Vector3.Zero, MathF.Abs(dir.Y) > 0.99f ? Vector3.UnitX : Vector3.UnitY);
        var scene = SceneCorners(lightView);
        var texels = new float[CascadeCount];
        var fitted = new Matrix4x4[CascadeCount];
        for (int c = 0; c < CascadeCount; c++)
        {
            var corners = SliceCorners(viewInverse, aspect, camera.Near, CascadeIntervals[c], camera.FieldOfView);
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var corner in corners)
            {
                var l = Vector3.Transform(corner, lightView);
                min = Vector3.Min(min, l);
                max = Vector3.Max(max, l);
            }
            float bound = (corners[0] - corners[6]).Length();
            var border = (new Vector2(bound) - new Vector2(max.X - min.X, max.Y - min.Y)) * 0.5f;
            float texel = bound / CascadeSize;
            float x0 = MathF.Floor((min.X - border.X) / texel) * texel, x1 = MathF.Floor((max.X + border.X) / texel) * texel;
            float y0 = MathF.Floor((min.Y - border.Y) / texel) * texel, y1 = MathF.Floor((max.Y + border.Y) / texel) * texel;
            var (nearZ, farZ) = NearAndFar(scene, x0, x1, y0, y1) ?? (min.Z, max.Z);
            fitted[c] = lightView * Matrix4x4.CreateOrthographicOffCenter(x0, x1, y0, y1, -farZ, -nearZ);
            texels[c] = texel;
        }
        bool everything = !_shadowFilled;
        int farCascade = -1;
        for (int k = 0; k < CascadeCount - NearCascades && farCascade < 0; k++)
        {
            int c = NearCascades + (_shadowTurn + k) % (CascadeCount - NearCascades);
            if (_cascadeDirty[c]) farCascade = c;
        }
        _shadowTurn++;
        bool Refresh(int c) => everything || (c < NearCascades && _cascadeDirty[c]) || c == farCascade;
        for (int c = 0; c < CascadeCount; c++)
            if (Refresh(c))
            {
                _cascadeVp[c] = fitted[c];
                _cascadeDirty[c] = false;
            }
        _shadowFilled = true;
        list.SetGraphicsRootConstantBufferView(3, _ring.Constants(BuildWorldConstants(frame, world, t, false)));

        var pipelines = _worldPipelines!;
        _cascades.Transition(list, ResourceStates.DepthWrite);
        var dsv = _device.Depths.Cpu(_cascades.Dsv);
        list.OMSetRenderTargets(0, Array.Empty<CpuDescriptorHandle>().AsSpan(), false, dsv);
        if (everything) list.ClearDepthStencilView(dsv, ClearFlags.Depth, 1f, 0);
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        var visibility = world.Visibility;
        var eye = camera.Eye;
        for (int c = 0; c < CascadeCount; c++)
        {
            if (!Refresh(c)) continue;
            var rect = new RectI(CascadeSize * c, 0, CascadeSize, CascadeSize);
            if (!everything) list.ClearDepthStencilView(dsv, ClearFlags.Depth, 1f, 0, [rect]);
            list.RSSetViewport(new Viewport(CascadeSize * c, 0, CascadeSize, CascadeSize));
            list.RSSetScissorRect(rect);
            var planes = FrustumPlanes(_cascadeVp[c]);
            float minRadius = texels[c] * 5f;
            bool Caster(Vector3 center, float radius) =>
                radius > minRadius && Vector3.Distance(eye, center) - radius <= world.ShadowDistance && InView(planes, eye, center, radius, false, 0f);
            ID3D12PipelineState? bound = null;
            void Bind(WorldGpuMesh m)
            {
                var pso = m.Albedo is not null && (m.Cutout || m.Coverage) ? pipelines.ShadowMasked : pipelines.Shadow;
                if (ReferenceEquals(pso, bound)) return;
                list.SetPipelineState(pso);
                bound = pso;
            }
            foreach (var chunk in _worldChunks.Values)
                foreach (var b in chunk.Batches)
                {
                    if (b.Mesh.Blend || b.Mesh.Material.Billboard || !Caster(b.Center, b.Radius) || Hidden(b, visibility)) continue;
                    Bind(b.Mesh);
                    DrawWorld(list, b.Mesh, (uint)c, null, ref draws, ref triangles);
                }
            foreach (var chunk in _worldChunks.Values)
                foreach (var g in chunk.Groups)
                {
                    if (g.TooFar(eye) || !Caster(g.Center, g.Radius) || Hidden(g, visibility)) continue;
                    foreach (var m in g.Meshes)
                    {
                        if (m.Blend || m.Material.Billboard) continue;
                        Bind(m);
                        DrawWorld(list, m, (uint)c, g, ref draws, ref triangles);
                    }
                }
        }
        _cascades.Transition(list, ShaderRead);
        return true;
    }

    private void EnsureWorldTargets(ScreenTargets t)
    {
        if (_gAlbedo is not null && _gWidth == t.Width && _gHeight == t.Height) return;
        _device.Retire(_gAlbedo);
        _device.Retire(_gNormal);
        _device.Retire(_gSpecular);
        _gAlbedo = TargetTexture.Colour(_device, WorldPipelines.AlbedoFormat, t.Width, t.Height, Pipelines.Samples, default, false, "RageForge world albedo");
        _gNormal = TargetTexture.Colour(_device, WorldPipelines.NormalFormat, t.Width, t.Height, Pipelines.Samples, default, false, "RageForge world normal");
        _gSpecular = TargetTexture.Colour(_device, WorldPipelines.SpecularFormat, t.Width, t.Height, Pipelines.Samples, default, false, "RageForge world specular");
        _gWidth = t.Width;
        _gHeight = t.Height;
    }

    private void UpdateWorldBuffers(ID3D12GraphicsCommandList list)
    {
        if (_volumesDirty)
        {
            _volumesDirty = false;
            EnsureVolumeShapes(list);
            for (int slot = 0; slot < 2; slot++)
            {
                _device.Retire(_volumeLights[slot]);
                if (_volumeLightView[slot] >= 0) _device.Retire(new DescriptorLease(_device.Resources, _volumeLightView[slot]));
                _volumeLights[slot] = null;
                _volumeLightView[slot] = -1;
                _volumeCount[slot] = 0;
                var data = new List<Vector4>();
                foreach (var l in _volumeSource ?? [])
                {
                    if (l.Cone != (slot == 1)) continue;
                    data.Add(new Vector4(l.Position, l.Falloff));
                    data.Add(new Vector4(l.Direction, l.Type));
                    data.Add(new Vector4(l.Colour, 0f));
                    data.Add(new Vector4(l.FalloffExponent, l.Inner, l.Outer, l.Radius));
                }
                if (data.Count == 0) continue;
                var array = data.ToArray();
                _volumeLights[slot] = _uploader.CreateBuffer<Vector4>(list, array, ResourceStates.NonPixelShaderResource);
                _volumeLightView[slot] = _uploader.StructuredView(_volumeLights[slot]!, array.Length, 16);
                _volumeCount[slot] = (uint)(array.Length / 4);
            }
        }
        if (_spritesDirty)
        {
            _spritesDirty = false;
            _device.Retire(_sprites);
            if (_spriteView >= 0) _device.Retire(new DescriptorLease(_device.Resources, _spriteView));
            _sprites = null;
            _spriteView = -1;
            _spriteCount = 0;
            if (_spriteSource is { Length: >= 4 } source)
            {
                int n = source.Length / 4;
                _sprites = _uploader.CreateBuffer<float>(list, source.AsSpan(0, n * 4), ResourceStates.NonPixelShaderResource);
                _spriteView = _uploader.StructuredView(_sprites, n, 16);
                _spriteCount = (uint)n;
            }
        }
        if (_waterDirty)
        {
            _waterDirty = false;
            _device.Retire(_waterMesh);
            if (_waterView >= 0) _device.Retire(new DescriptorLease(_device.Resources, _waterView));
            _waterMesh = null;
            _waterView = -1;
            _waterCount = 0;
            if (_waterSource is { Length: >= 9 } source)
            {
                int n = source.Length / 3;
                _waterMesh = _uploader.CreateBuffer<float>(list, source.AsSpan(0, n * 3), ResourceStates.NonPixelShaderResource);
                _waterView = _uploader.StructuredView(_waterMesh, n, 12);
                _waterCount = (uint)(n - n % 3);
            }
        }
    }

    private void EnsureVolumeShapes(ID3D12GraphicsCommandList list)
    {
        if (_volumeShape[0] is not null) return;
        (float[] Vertices, ushort[] Indices)[] shapes = [LightSphere(3), LightCone(24)];
        for (int slot = 0; slot < 2; slot++)
        {
            var (vertices, indices) = shapes[slot];
            _volumeShape[slot] = _uploader.CreateBuffer<float>(list, vertices, ResourceStates.NonPixelShaderResource);
            _volumeShapeView[slot] = _uploader.StructuredView(_volumeShape[slot]!, vertices.Length / 3, 12);
            _volumeIndices[slot] = _uploader.CreateBuffer<ushort>(list, indices, ResourceStates.IndexBuffer);
            _volumeIndexCount[slot] = (uint)indices.Length;
        }
    }

    private static (float[] Vertices, ushort[] Indices) Oriented(List<Vector3> vertices, List<(int A, int B, int C)> triangles, Vector3 inside)
    {
        var indices = new List<ushort>(triangles.Count * 3);
        foreach (var (a, b, c) in triangles)
        {
            var n = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
            var centre = (vertices[a] + vertices[b] + vertices[c]) / 3f;
            bool outward = Vector3.Dot(n, centre - inside) > 0f;
            indices.AddRange(outward ? [(ushort)a, (ushort)b, (ushort)c] : [(ushort)a, (ushort)c, (ushort)b]);
        }
        return ([.. vertices.SelectMany(v => new[] { v.X, v.Y, v.Z })], [.. indices]);
    }

    private static (float[] Vertices, ushort[] Indices) LightSphere(int detail)
    {
        var vertices = new List<Vector3> { -Vector3.UnitX, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitY, -Vector3.UnitZ, Vector3.UnitZ };
        var triangles = new List<(int, int, int)> { (0, 4, 2), (4, 1, 2), (1, 5, 2), (5, 0, 2), (4, 0, 3), (1, 4, 3), (5, 1, 3), (0, 5, 3) };
        var lookup = new Dictionary<Vector3, int>();
        for (int i = 0; i < vertices.Count; i++) lookup[vertices[i]] = i;
        int Mid(int a, int b)
        {
            var m = Vector3.Normalize(vertices[a] + vertices[b]);
            if (!lookup.TryGetValue(m, out int i))
            {
                i = vertices.Count;
                vertices.Add(m);
                lookup[m] = i;
            }
            return i;
        }
        for (int d = 0; d < detail; d++)
        {
            var next = new List<(int, int, int)>(triangles.Count * 4);
            foreach (var (a, b, c) in triangles)
            {
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                next.AddRange([(a, ab, ca), (b, bc, ab), (c, ca, bc), (ab, bc, ca)]);
            }
            triangles = next;
        }
        return Oriented(vertices, triangles, Vector3.Zero);
    }

    private static (float[] Vertices, ushort[] Indices) LightCone(int segments)
    {
        float k = 1f / MathF.Cos(MathF.PI / segments);
        var vertices = new List<Vector3> { Vector3.Zero, Vector3.UnitZ };
        var triangles = new List<(int, int, int)>();
        for (int i = 0; i < segments; i++)
        {
            float a = i * MathF.Tau / segments;
            vertices.Add(new Vector3(MathF.Cos(a) * k, MathF.Sin(a) * k, 1f));
        }
        for (int i = 0; i < segments; i++)
        {
            int r0 = 2 + i, r1 = 2 + (i + 1) % segments;
            triangles.Add((0, r0, r1));
            triangles.Add((1, r1, r0));
        }
        return Oriented(vertices, triangles, new Vector3(0f, 0f, 0.66f));
    }

    private WorldConstants BuildWorldConstants(FrameRequest frame, WorldFrame world, ScreenTargets t, bool shadowed)
    {
        var camera = frame.Camera;
        var eye = camera.Eye;
        var view = camera.View;
        var night = Math.Clamp(world.Night, 0f, 1f);
        var holes = _waterHoles;
        var wc = new WorldConstants
        {
            CascadeParams = new Vector4(1f / CascadeSize, WorldShadowBias, shadowed ? 1f : 0f, CascadeCount),
            Sun = V4(world.Sun == Vector3.Zero ? Vector3.UnitY : world.Sun, night),
            SunColour = V4(world.SunColour, world.CloudCover),
            Zenith = V4(world.Zenith, (float)(frame.Time % 100000.0)),
            Horizon = V4(world.Horizon, world.WaterFog),
            Deep = V4(world.WaterDeep, world.WaterLevel),
            DirAmbient = V4(world.DirectionalAmbient, world.VertexOcclusion ? 1f : 0f),
            ArtificialUp = V4(world.ArtificialUp, world.CameraSpaceAlbedo ? 1f : 0f),
            ArtificialDown = V4(world.ArtificialDown, world.LightScale),
            WaterArea = new Vector4(eye.X, world.WaterLevel, eye.Z, world.Far * 0.98f),
            Misc = new Vector4(frame.View.AlphaReference, world.EmissiveAlways, world.EmissiveNight, camera.PixelAngle(t.Height)),
            WaterHole0 = holes.Length > 0 ? holes[0] : new Vector4(1, 1, 0, 0),
            WaterHole1 = holes.Length > 1 ? holes[1] : new Vector4(1, 1, 0, 0),
            LightRight = new Vector4(view.M11, view.M21, view.M31, 0f),
            LightUp = new Vector4(view.M12, view.M22, view.M32, 0f),
            Bindings = new UInt4((uint)(_cascades?.Srv ?? 0), world.Visibility is not null && _lodSrv >= 0 && _lodReadable ? (uint)_lodSrv : 0u, (uint)_gAlbedo!.Srv, (uint)_gNormal!.Srv),
            Bindings2 = new UInt4((uint)_gSpecular!.Srv, (uint)t.SceneDepth.Srv, 0, 0),
        };
        for (int c = 0; c < CascadeCount; c++) wc.CascadeViewProj[c] = _cascadeVp[c];
        return wc;
    }

    private void RenderWorld(ID3D12GraphicsCommandList list, FrameRequest frame, WorldFrame world, ScreenTargets t, bool skyLight, ref int draws, ref long triangles)
    {
        _worldPipelines ??= new WorldPipelines(_device);
        var pipelines = _worldPipelines;
        ProcessWorld(list);
        UpdateVisibility(list, world.Visibility);
        UpdateWorldBuffers(list);
        EnsureWorldTargets(t);
        var camera = frame.Camera;
        var eye = camera.Eye;
        UpdateDetail(eye, frame.Moving);
        float aspect = t.Width / (float)t.Height;
        bool shadowed = RenderCascades(list, frame, world, t, aspect, ref draws, ref triangles);

        var wc = BuildWorldConstants(frame, world, t, shadowed);
        var night = Math.Clamp(world.Night, 0f, 1f);
        ulong worldCb = _ring.Constants(wc);
        list.SetGraphicsRootConstantBufferView(3, worldCb);

        TargetTexture[] targets = [t.Scene, _gAlbedo!, _gNormal!, _gSpecular!];
        foreach (var target in targets) target.Transition(list, ResourceStates.RenderTarget);
        t.SceneDepth.Transition(list, ResourceStates.DepthWrite);
        var rtvs = targets.Select(x => _device.Targets.Cpu(x.Rtv)).ToArray();
        var dsv = _device.Depths.Cpu(t.SceneDepth.Dsv);
        list.OMSetRenderTargets((uint)rtvs.Length, rtvs.AsSpan(), false, dsv);
        var bg = frame.Sky.Background;
        list.ClearRenderTargetView(rtvs[0], new Color4(bg.X, bg.Y, bg.Z, 1f));
        for (int i = 1; i < rtvs.Length; i++) list.ClearRenderTargetView(rtvs[i], new Color4(0f, 0f, 0f, 0f));
        list.ClearDepthStencilView(dsv, ClearFlags.Depth, 0f, 0);
        list.RSSetViewport(0, 0, t.Width, t.Height);
        list.RSSetScissorRect(t.Width, t.Height);
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);

        var planes = FrustumPlanes(camera.View * camera.Projection(aspect));
        var visibility = world.Visibility;
        float small = world.SmallDistance;
        var visibleBatches = new List<WorldGpuBatch>();
        var visibleGroups = new List<WorldGpuGroup>();
        foreach (var chunk in _worldChunks.Values)
        {
            foreach (var b in chunk.Batches)
                if (InView(planes, eye, b.Center, b.Radius, b.Small, small, 5) && !Hidden(b, visibility)) visibleBatches.Add(b);
            foreach (var g in chunk.Groups)
                if (!g.TooFar(eye) && InView(planes, eye, g.Center, g.Radius, g.Small, small, 5) && !Hidden(g, visibility)) visibleGroups.Add(g);
        }
        ID3D12PipelineState? bound = null;
        void Use(ID3D12PipelineState pso)
        {
            if (ReferenceEquals(pso, bound)) return;
            list.SetPipelineState(pso);
            bound = pso;
        }
        void DrawPass(Func<WorldGpuMesh, ID3D12PipelineState?> select, ref int d, ref long tri)
        {
            foreach (var b in visibleBatches)
                if (select(b.Mesh) is { } pso)
                {
                    Use(pso);
                    DrawWorld(list, b.Mesh, 0, null, ref d, ref tri);
                }
            foreach (var g in visibleGroups)
                foreach (var m in g.Meshes)
                    if (select(m) is { } pso)
                    {
                        Use(pso);
                        DrawWorld(list, m, 0, g, ref d, ref tri);
                    }
        }
        DrawPass(m => m.Blend ? null : m.Coverage ? pipelines.Coverage : pipelines.Opaque, ref draws, ref triangles);

        if (skyLight && frame.Sky.Physical is { DrawBackground: true })
        {
            Use(pipelines.PhysicalSky);
            list.DrawInstanced(3, 1, 0, 0);
        }
        else
        {
            Use(pipelines.Sky);
            list.DrawInstanced(3, 1, 0, 0);
        }
        DrawPass(m => m.Decal ? pipelines.Decal : null, ref draws, ref triangles);
        if (world.Water)
        {
            Use(pipelines.Water);
            uint[] plane = [0, 0, 0, 0];
            list.SetGraphicsRoot32BitConstants(1, plane.AsSpan());
            list.DrawInstanced(6, 1, 0, 0);
            if (_waterView >= 0 && _waterCount > 0)
            {
                uint[] mesh = [(uint)_waterView, 1, 0, 0];
                list.SetGraphicsRoot32BitConstants(1, mesh.AsSpan());
                list.DrawInstanced(_waterCount, 1, 0, 0);
            }
        }
        var alpha = new List<(WorldGpuMesh Mesh, WorldGpuGroup? Group)>();
        foreach (var b in visibleBatches)
            if (b.Mesh.Blend && !b.Mesh.Decal) alpha.Add((b.Mesh, null));
        foreach (var g in visibleGroups)
            foreach (var m in g.Meshes)
                if (m.Blend && !m.Decal) alpha.Add((m, g));
        if (alpha.Count > 0)
        {
            Use(pipelines.Alpha);
            foreach (var (m, g) in alpha) DrawWorld(list, m, 0, g, ref draws, ref triangles);
        }
        if (night > 0.01f && _spriteView >= 0 && _spriteCount > 0)
        {
            Use(pipelines.Sprites);
            uint[] pass = [(uint)_spriteView, 0, 0, 0];
            list.SetGraphicsRoot32BitConstants(1, pass.AsSpan());
            list.DrawInstanced(6, _spriteCount, 0, 0);
        }
        if (world.LightScale > 0f && _volumeCount[0] + _volumeCount[1] > 0)
        {
            t.SceneDepth.Transition(list, ShaderRead);
            _gAlbedo!.Transition(list, ShaderRead);
            _gNormal!.Transition(list, ShaderRead);
            _gSpecular!.Transition(list, ShaderRead);
            list.OMSetRenderTargets(rtvs[0], null);
            Use(pipelines.Volumes);
            for (int slot = 0; slot < 2; slot++)
            {
                if (_volumeCount[slot] == 0) continue;
                uint[] pass = [(uint)_volumeShapeView[slot], (uint)slot, (uint)_volumeLightView[slot], 0];
                list.SetGraphicsRoot32BitConstants(1, pass.AsSpan());
                list.IASetIndexBuffer(new IndexBufferView(_volumeIndices[slot]!.GPUVirtualAddress, _volumeIndexCount[slot] * 2, Format.R16_UInt));
                list.DrawIndexedInstanced(_volumeIndexCount[slot], _volumeCount[slot], 0, 0, 0);
                draws++;
            }
        }
        _lastCpuMs = Stats.CpuMs > 0 ? Stats.CpuMs : _lastCpuMs;
    }

    private void DisposeWorld()
    {
        _detailQueue.Writer.TryComplete();
        foreach (var c in _worldChunks.Values) FreeWorldChunk(c);
        _worldChunks.Clear();
        if (_worldUpload is { } upload) FreeWorldChunk(upload.Gpu);
        TrimShared(true);
        _device.WaitIdle();
        foreach (var slot in _worldTextures.Values) slot.Texture?.Dispose();
        _worldTextures.Clear();
        _cascades?.Dispose();
        _gAlbedo?.Dispose();
        _gNormal?.Dispose();
        _gSpecular?.Dispose();
        _lodTexture?.Dispose();
        foreach (var r in _volumeShape) r?.Dispose();
        foreach (var r in _volumeIndices) r?.Dispose();
        foreach (var r in _volumeLights) r?.Dispose();
        _sprites?.Dispose();
        _waterMesh?.Dispose();
        _worldPipelines?.Dispose();
        _worldConstants?.Dispose();
    }
}
