/* RAGEFORGE - Map Streamer */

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

public readonly record struct MapChunk(int Map, int Level);

public sealed class MapStreamer
{
    public const float ViewRadius = 16000f;
    private const int MaxInflight = 3;
    private const int MaxUploadBacklog = 2;
    private const double RetireGrace = 4;

    private readonly IStreamedWorld _world;
    private readonly Dictionary<MapChunk, long> _loaded = [];
    private readonly Dictionary<MapChunk, CancellationTokenSource> _loading = [];
    private readonly Dictionary<MapChunk, double> _retiring = [];
    private readonly Dictionary<MapChunk, long> _stale = [];
    private readonly HashSet<MapChunk> _timed = [];
    private readonly Dictionary<MapChunk, int[]> _nodes = [];
    private readonly Dictionary<MapChunk, List<Gta5LodNode>> _waiting = [];
    private int _hour = 13;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private bool _streaming;
    private int _generation;
    private int _failed;
    private Vector2 _camera;
    private Vector3 _eye;
    private float _height;

    public MapStreamer(IStreamedWorld world)
    {
        _world = world;
        Tree = new Gta5LodTree(world.EntityCount);
    }

    public Gta5LodTree Tree { get; }

    private void Forget(MapChunk chunk)
    {
        _waiting.Remove(chunk);
        if (_nodes.Remove(chunk, out var ids))
            Tree.Remove(ids);
    }

    private bool ParentReady(MapChunk chunk)
    {
        int parent = Index.ParentMapOf(chunk.Map);
        return parent < 0 || _nodes.ContainsKey(new MapChunk(parent, Index.LevelOfMap(parent)));
    }

    private void Attach(MapChunk chunk, List<Gta5LodNode> nodes)
    {
        if (!ParentReady(chunk))
        {
            _waiting[chunk] = nodes;
            return;
        }
        Tree.Add(nodes);
        _nodes[chunk] = [.. nodes.Select(n => n.Id)];
        foreach (var child in _waiting.Keys.Where(c => Index.ParentMapOf(c.Map) == chunk.Map).ToList())
            if (_waiting.Remove(child, out var waiting))
                Attach(child, waiting);
    }

    private void Drop(MapChunk chunk)
    {
        Forget(chunk);
        ChunkDropped?.Invoke(chunk);
    }

    public event Action<MapChunk, Scene>? ChunkReady;
    public event Action<MapChunk>? ChunkDropped;
    public event Action<string, bool>? InfoChanged;
    public event Action<IReadOnlyList<Gta5LodLight>>? LodLightsChanged;

    private string _lightMaps = string.Empty;

    private void UpdateLodLights()
    {
        var maps = _loaded.Keys.Select(c => c.Map).Where(Index.HasLodLights).Order().ToList();
        string key = $"{_hour}:{string.Join(',', maps)}";
        if (key == _lightMaps) return;
        _lightMaps = key;
        LodLightsChanged?.Invoke([.. maps.SelectMany(Index.LodLightsOf).Where(l => IsOnAt(l.Info.TimeAndStateFlags, _hour))]);
    }

    public static bool IsOnAt(uint timeAndStateFlags, int hour)
    {
        uint hours = timeAndStateFlags & 0xFFFFFF;
        return hours == 0 || (hours & (1u << Math.Clamp(hour, 0, 23))) != 0;
    }

    public Func<int> UploadBacklog { get; set; } = () => 0;

    public Func<TtpfFormat, bool> NativeFormats
    {
        set => _world.NativeFormats = value;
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
            UpdateLodLights();
        }
    }

    private IStreamedWorld Index => _world;

    public Vector3 DefaultCenter => _world.DefaultCenter;

    public string Title => _world.Title;

    public IReadOnlyList<string> WeatherNames => _world.WeatherNames;

    public RageForge.Core.Lighting.Timecycle? Weather(string name) => _world.Weather(name);

    public RageForge.Gui.Controls.Atmosphere Atmosphere(RageForge.Core.Lighting.Timecycle cycle, double hours) => _world.Atmosphere(cycle, hours);

    public float[] WaterTriangles => _world.WaterTriangles;

    public IReadOnlyList<Vector4> WaterHoles => _world.WaterHoles;

    public float[] Lights => _world.Lights;

    public void Start(Vector3 eye, float height)
    {
        Stop();
        _streaming = true;
        _failed = 0;
        _eye = eye;
        _camera = new Vector2(eye.X, eye.Y);
        _height = height;
        Pump();
    }

    public void UpdateCamera(Vector3 target, float height)
    {
        if (!_streaming) return;
        _camera = new Vector2(target.X, target.Y);
        _eye = target;
        _height = height;
        Evict();
        Pump();
    }

    public void Resume()
    {
        if (_streaming) Pump();
    }

    public void Reload() => Refresh(_ => true);

    private void Refresh(Func<MapChunk, bool> which)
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
        _waiting.Clear();
        _streaming = false;
        _lightMaps = string.Empty;
    }

    private HashSet<MapChunk> _wanted = [];

    private List<MapChunk> Wanted()
    {
        var chunks = Index.MapsAt(_eye).ConvertAll(m => new MapChunk(m, Index.LevelOfMap(m)));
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

    private void Retire(List<MapChunk> wanted)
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

    private async Task LoadAsync(MapChunk chunk, int generation)
    {
        var cts = new CancellationTokenSource();
        _loading[chunk] = cts;
        try
        {
            int hour = _hour;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            var (scene, bytes, timed, nodes) = await Task.Run(() => Build(chunk, hour, cts.Token), cts.Token);
            MemoryLog.Event($"stream chunk L{chunk.Level} map {chunk.Map}: {scene?.Instances.Count ?? 0} instances, {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms, {_loading.Count} loading");
            if (generation != _generation || cts.IsCancellationRequested) return;
            _loaded[chunk] = bytes;
            bool replaced = _stale.Remove(chunk);
            if (timed) _timed.Add(chunk);
            else _timed.Remove(chunk);
            Forget(chunk);
            Attach(chunk, nodes);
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

    private (Scene? Scene, long Bytes, bool Timed, List<Gta5LodNode> Nodes) Build(MapChunk chunk, int hour, CancellationToken ct)
    {
        var built = _world.Build(chunk.Map, chunk.Level, hour, ct);
        if (built.Scene is not { } scene) return (null, 0, built.Timed, built.Nodes);
        long bytes = scene.Batches.Concat(scene.ModelBatches.Values.SelectMany(l => l))
            .Sum(b => (long)b.Vertices.Length * sizeof(float) + (long)b.Indices.Length * (b.Vertices.Length / SceneBatcher.Stride <= ushort.MaxValue + 1 ? sizeof(ushort) : sizeof(uint)));
        bytes += scene.InstanceGroups.Sum(g => (long)g.Transforms.Length * 64);
        return (scene, bytes, built.Timed, built.Nodes);
    }

    private void Report()
    {
        if (!_streaming) return;
        long total = _loaded.Values.Sum();
        int hd = _loaded.Keys.Count(c => c.Level == 0), lod = _loaded.Count - hd;
        string info = $"{_world.Title} map streaming    {_camera.X:F0}, {_camera.Y:F0}    {hd:N0} detail + {lod:N0} LOD ymaps"
            + (_loading.Count > 0 ? $", {_loading.Count} loading" : string.Empty)
            + $"    {total >> 20:N0} MB geometry"
            + (_failed > 0 ? $"    {_failed} failed" : string.Empty);
        InfoChanged?.Invoke(info, _loading.Count > 0);
    }
}
