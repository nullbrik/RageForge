/* RAGEFORGE - GTA V Map Streamer */

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using RageForge.Gta5.Maps;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;
using RageForge.Gui.Sources;

namespace RageForge.Gui.ViewModels;

public readonly record struct Gta5Chunk(int Map, int Level);

public sealed class Gta5MapStreamer
{
    public const float ViewRadius = 16000f;
    private const int MaxInflight = 3;
    private const int MaxUploadBacklog = 2;
    private const double RetireGrace = 4;
    private const int MaxGrassPerChunk = 150_000;
    private const uint FullResolution = uint.MaxValue;

    private readonly Gta5World _world;
    private readonly Gta5WorldLoader _loader;
    private readonly Dictionary<Gta5Chunk, long> _loaded = [];
    private readonly Dictionary<Gta5Chunk, CancellationTokenSource> _loading = [];
    private readonly Dictionary<Gta5Chunk, double> _retiring = [];
    private readonly Dictionary<Gta5Chunk, long> _stale = [];
    private readonly HashSet<Gta5Chunk> _timed = [];
    private readonly Dictionary<Gta5Chunk, int[]> _nodes = [];
    private int _hour = 13;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private bool _streaming;
    private int _generation;
    private int _failed;
    private Vector2 _camera;
    private float _height;

    public Gta5MapStreamer(Gta5World world)
    {
        _world = world;
        _loader = new Gta5WorldLoader(world, FullResolution, FullResolution);
        Tree = new Gta5LodTree(world.Index.EntityCount);
    }

    public Gta5LodTree Tree { get; }

    private void Forget(Gta5Chunk chunk)
    {
        if (_nodes.Remove(chunk, out var ids))
            Tree.Remove(ids);
    }

    private void Drop(Gta5Chunk chunk)
    {
        Forget(chunk);
        ChunkDropped?.Invoke(chunk);
    }

    public event Action<Gta5Chunk, Scene>? ChunkReady;
    public event Action<Gta5Chunk>? ChunkDropped;
    public event Action<string, bool>? InfoChanged;
    public event Action<IReadOnlyList<Gta5LodLight>>? LodLightsChanged;

    private string _lightMaps = string.Empty;

    private void UpdateLodLights()
    {
        var maps = _loaded.Keys.Select(c => c.Map).Where(Index.HasLodLights).Order().ToList();
        string key = string.Join(',', maps);
        if (key == _lightMaps) return;
        _lightMaps = key;
        LodLightsChanged?.Invoke([.. maps.SelectMany(Index.LodLightsOf)]);
    }

    public Func<int> UploadBacklog { get; set; } = () => 0;

    public Func<TtpfFormat, bool> NativeFormats
    {
        set => _loader.NativeFormats = value;
    }

    public bool IsStreaming => _streaming;

    public int Hour
    {
        get => _hour;
        set
        {
            if (value == _hour) return;
            _hour = value;
            Refresh(_timed.Contains);
        }
    }

    public Gta5MapIndex Index => _world.Index;

    public Gta5Timecycle? Weather(string name) => _world.Weathers.GetValueOrDefault(name);

    public float[] WaterTriangles => _waterTriangles ??= Gta5Water.Triangles(_world.Water.SelectMany(a => a.Quads));

    public IReadOnlyList<Vector4> WaterHoles => [.. _world.Water.Select(a => a.Bounds)];

    private float[]? _waterTriangles;

    public float[] Lights
    {
        get
        {
            var lights = Index.DistantLights;
            var data = new float[lights.Count * 4];
            for (int i = 0; i < lights.Count; i++)
            {
                var l = lights[i];
                uint v = l.Rgbi;
                uint packed = ((v >> 16) & 0xFF) | (((v >> 8) & 0xFF) << 8) | ((v & 0xFF) << 16) | ((v >> 24) << 24);
                data[i * 4] = l.Position.X;
                data[i * 4 + 1] = l.Position.Y;
                data[i * 4 + 2] = l.Position.Z;
                data[i * 4 + 3] = BitConverter.UInt32BitsToSingle(packed);
            }
            return data;
        }
    }

    public void Start(Vector2 camera, float height)
    {
        Stop();
        _streaming = true;
        _failed = 0;
        _camera = camera;
        _height = height;
        Pump();
    }

    public void UpdateCamera(Vector3 target, float height)
    {
        if (!_streaming) return;
        _camera = new Vector2(target.X, target.Y);
        _height = height;
        Evict();
        Pump();
    }

    public void Resume()
    {
        if (_streaming) Pump();
    }

    public void Reload() => Refresh(_ => true);

    private void Refresh(Func<Gta5Chunk, bool> which)
    {
        if (!_streaming) return;
        _generation++;
        foreach (var cts in _loading.Values)
            cts.Cancel();
        _loading.Clear();
        foreach (var (chunk, bytes) in _loaded.Where(kv => which(kv.Key)).ToList())
        {
            _stale[chunk] = bytes;
            _loaded.Remove(chunk);
            _retiring.Remove(chunk);
        }
        Pump();
    }

    public void Stop()
    {
        _generation++;
        foreach (var cts in _loading.Values)
            cts.Cancel();
        _loading.Clear();
        foreach (var chunk in _loaded.Keys.Concat(_stale.Keys))
            Drop(chunk);
        _loaded.Clear();
        _stale.Clear();
        _timed.Clear();
        _retiring.Clear();
        _streaming = false;
        _lightMaps = string.Empty;
    }

    public static Vector3 Downtown { get; } = new(200f, -900f, 30f);

    private HashSet<Gta5Chunk> _wanted = [];

    private List<Gta5Chunk> Wanted()
    {
        var chunks = Index.MapsAt(_camera).ConvertAll(m => new Gta5Chunk(m, Index.LevelOfMap(m)));
        chunks.Sort((a, b) => a.Level != b.Level ? b.Level.CompareTo(a.Level) : Vector2.DistanceSquared(Index.CenterOfMap(a.Map), _camera).CompareTo(Vector2.DistanceSquared(Index.CenterOfMap(b.Map), _camera)));
        _wanted = [.. chunks];
        return chunks;
    }

    private void Evict()
    {
        Wanted();
        foreach (var (chunk, cts) in _loading.Where(kv => !_wanted.Contains(kv.Key)).ToList())
        {
            cts.Cancel();
            _loading.Remove(chunk);
        }
    }

    private void Retire(List<Gta5Chunk> wanted)
    {
        double now = _clock.Elapsed.TotalSeconds;
        bool complete = wanted.TrueForAll(_loaded.ContainsKey);
        foreach (var chunk in _loaded.Keys.Where(c => !_wanted.Contains(c)).ToList())
        {
            if (!_retiring.TryGetValue(chunk, out double since))
                _retiring[chunk] = since = now;
            if (!complete && now - since <= RetireGrace) continue;
            _retiring.Remove(chunk);
            _loaded.Remove(chunk);
            Drop(chunk);
        }
        foreach (var chunk in _retiring.Keys.Where(c => !_loaded.ContainsKey(c) || _wanted.Contains(c)).ToList())
            _retiring.Remove(chunk);
        foreach (var chunk in _stale.Keys.Where(c => !_wanted.Contains(c)).ToList())
        {
            _stale.Remove(chunk);
            if (!_loaded.ContainsKey(chunk)) Drop(chunk);
        }
    }

    private void Pump()
    {
        if (!_streaming) return;
        var wanted = Wanted();
        foreach (var chunk in wanted)
        {
            if (_loading.Count >= MaxInflight || UploadBacklog() > MaxUploadBacklog) break;
            if (_loaded.ContainsKey(chunk) || _loading.ContainsKey(chunk)) continue;
            _ = LoadAsync(chunk, _generation);
        }
        Retire(wanted);
        UpdateLodLights();
        Report();
    }

    private async Task LoadAsync(Gta5Chunk chunk, int generation)
    {
        var cts = new CancellationTokenSource();
        _loading[chunk] = cts;
        try
        {
            int hour = _hour;
            var (scene, bytes, timed, nodes) = await Task.Run(() => Build(chunk, hour, cts.Token), cts.Token);
            if (generation != _generation || cts.IsCancellationRequested) return;
            _loaded[chunk] = bytes;
            bool replaced = _stale.Remove(chunk);
            if (timed) _timed.Add(chunk);
            else _timed.Remove(chunk);
            Forget(chunk);
            if (nodes.Count > 0)
            {
                Tree.Add(nodes);
                _nodes[chunk] = [.. nodes.Select(n => n.Id)];
            }
            if (scene is not null) ChunkReady?.Invoke(chunk, scene);
            else if (replaced) ChunkDropped?.Invoke(chunk);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception) when (generation == _generation && !cts.IsCancellationRequested)
        {
            _loaded[chunk] = 0;
            _failed++;
        }
        finally
        {
            if (_loading.TryGetValue(chunk, out var current) && current == cts)
                _loading.Remove(chunk);
            cts.Dispose();
            if (generation == _generation)
                Pump();
        }
    }

    private static List<Gta5GrassBatch> Thin(List<Gta5GrassBatch> batches)
    {
        long total = batches.Sum(b => (long)b.Instances.Length);
        if (total <= MaxGrassPerChunk) return batches;
        uint keep = (uint)(uint.MaxValue * ((double)MaxGrassPerChunk / total));
        return batches.ConvertAll(b => b with { Instances = [.. b.Instances.Where(i => Spread(i) <= keep)] });
    }

    private static uint Spread(Gta5GrassInstance i)
    {
        uint h = (uint)i.X * 73856093u ^ (uint)i.Y * 19349663u ^ (uint)i.Z * 83492791u;
        h ^= h >> 16;
        h *= 0x7feb352du;
        h ^= h >> 15;
        h *= 0x846ca68bu;
        return h ^ (h >> 16);
    }

    private (Scene? Scene, long Bytes, bool Timed, List<Gta5LodNode> Nodes) Build(Gta5Chunk chunk, int hour, CancellationToken ct)
    {
        var placements = Index.Placements(chunk.Map);
        ct.ThrowIfCancellationRequested();
        var entities = placements.ConvertAll(p => p.Entity);
        var nodes = placements.ConvertAll(p => Gta5LodNode.From(p.Id, Index.ParentOf(p.Id), p.Entity, _world.Archetype(p.Entity.Archetype)?.LodDistance ?? 0f));
        var lodIds = new Dictionary<Gta5MapEntity, int>(placements.Count, ReferenceEqualityComparer.Instance);
        foreach (var (entity, id) in placements)
            lodIds[entity] = id;
        var grass = Thin([.. Index.Grass(chunk.Map)]);
        if (entities.Count == 0 && grass.Count == 0) return (null, 0, false, nodes);
        var placed = _world.Expand(entities);
        var (scene, stats, _) = _loader.Build(placed, Gta5MapIndex.SizeOf(chunk.Level), ct, null, FullResolution, grass, hour, lodIds);
        if (scene.Instances.Count == 0) return (null, 0, stats.Timed > 0, nodes);
        long bytes = scene.Batches.Concat(scene.ModelBatches.Values.SelectMany(l => l))
            .Sum(b => (long)b.Vertices.Length * sizeof(float) + (long)b.Indices.Length * (b.Vertices.Length / SceneBatcher.Stride <= ushort.MaxValue + 1 ? sizeof(ushort) : sizeof(uint)));
        bytes += scene.InstanceGroups.Sum(g => (long)g.Transforms.Length * 64);
        return (scene, bytes, stats.Timed > 0, nodes);
    }

    private void Report()
    {
        if (!_streaming) return;
        long total = _loaded.Values.Sum();
        int hd = _loaded.Keys.Count(c => c.Level == 0), lod = _loaded.Count - hd;
        string info = $"GTA V map streaming    {_camera.X:F0}, {_camera.Y:F0}    {hd:N0} detail + {lod:N0} LOD ymaps"
            + (_loading.Count > 0 ? $", {_loading.Count} loading" : string.Empty)
            + $"    {total >> 20:N0} MB geometry"
            + (_failed > 0 ? $"    {_failed} failed" : string.Empty);
        InfoChanged?.Invoke(info, _loading.Count > 0);
    }
}
