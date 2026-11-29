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

public enum Gta5StreamTier
{
    Far,
    Mid,
    Near,
    Detail,
}

public readonly record struct Gta5Chunk(Gta5MapCell Cell, Gta5StreamTier Tier)
{
    public int Level => Cell.Level;
}

public sealed class Gta5MapStreamer
{
    public const float ViewRadius = 16000f;
    private const int MaxInflight = 3;
    private const int MaxUploadBacklog = 2;
    private const long GeometryBudget = 2048L << 20;
    private const float Hysteresis = 120f;
    private const double RetireGrace = 4;
    private const float DetailRadius = 120f;
    private const float NearRadius = 250f;
    private const float DetailLod = 60f;
    private const float NearLod = 150f;
    private const int MaxGrassPerChunk = 150_000;
    private const uint TextureSize = 128;
    private const uint FarBlockSize = 256;
    private const uint LodBlockSize = 256;
    private const uint DistantBlockSize = 128;

    private static readonly float[] Splits = [0f, 300f, 900f, 1800f, 3600f];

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
        _loader = new Gta5WorldLoader(world, TextureSize, LodBlockSize);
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
    }

    public static Vector3 Downtown { get; } = new(200f, -900f, 30f);

    private static float SizeOf(int level) => Gta5MapIndex.SizeOf(level);

    private float NearOf(Gta5MapCell cell)
    {
        float size = SizeOf(cell.Level), x0 = cell.X * size, y0 = cell.Y * size;
        float dx = MathF.Max(MathF.Max(x0 - _camera.X, 0), _camera.X - (x0 + size));
        float dy = MathF.Max(MathF.Max(y0 - _camera.Y, 0), _camera.Y - (y0 + size));
        return MathF.Sqrt(dx * dx + dy * dy + _height * _height);
    }

    private static Gta5MapCell ParentOf(Gta5MapCell cell) => new(cell.Level + 1, cell.X >> 1, cell.Y >> 1);

    private bool Rendered(Gta5Chunk chunk, float slack)
    {
        var cell = chunk.Cell;
        float near = NearOf(cell);
        if (near > ViewRadius + slack) return false;
        if (cell.Level < Gta5MapIndex.MaxLevel && NearOf(ParentOf(cell)) > Splits[cell.Level + 1] + slack) return false;
        return chunk.Tier switch
        {
            Gta5StreamTier.Detail => near <= DetailRadius + slack,
            Gta5StreamTier.Near => near <= NearRadius + slack,
            Gta5StreamTier.Mid => near > NearRadius - slack,
            _ => true,
        };
    }

    private float ReachOf(int level) =>
        level >= Gta5MapIndex.MaxLevel ? ViewRadius : MathF.Min(ViewRadius, Splits[level + 1] + SizeOf(level + 1) * 1.5f);

    private List<Gta5Chunk> Wanted()
    {
        var wanted = new List<(Gta5Chunk Chunk, float Priority)>();
        for (int level = 0; level <= Gta5MapIndex.MaxLevel; level++)
            foreach (var cell in Index.CellsWithin(level, _camera, ReachOf(level)))
            {
                float d = NearOf(cell);
                IEnumerable<Gta5StreamTier> tiers = level == 0 ? [Gta5StreamTier.Far, Gta5StreamTier.Mid, Gta5StreamTier.Near, Gta5StreamTier.Detail] : [Gta5StreamTier.Far];
                foreach (var tier in tiers)
                {
                    var chunk = new Gta5Chunk(cell, tier);
                    if (!Rendered(chunk, 0)) continue;
                    float priority = level > 0 ? 40f + d * 0.2f : d + (int)tier * SizeOf(0) * 0.4f;
                    wanted.Add((chunk, priority));
                }
            }
        wanted.Sort((a, b) => a.Priority.CompareTo(b.Priority));
        return wanted.ConvertAll(w => w.Chunk);
    }

    private void Evict()
    {
        foreach (var (chunk, cts) in _loading.Where(kv => !Rendered(kv.Key, Hysteresis)).ToList())
        {
            cts.Cancel();
            _loading.Remove(chunk);
        }
    }

    private static (float X0, float Y0, float X1, float Y1) AreaOf(Gta5Chunk chunk)
    {
        float size = SizeOf(chunk.Level);
        return (chunk.Cell.X * size, chunk.Cell.Y * size, (chunk.Cell.X + 1) * size, (chunk.Cell.Y + 1) * size);
    }

    private static bool Overlaps(Gta5Chunk a, Gta5Chunk b)
    {
        var (ax0, ay0, ax1, ay1) = AreaOf(a);
        var (bx0, by0, bx1, by1) = AreaOf(b);
        return ax0 < bx1 && bx0 < ax1 && ay0 < by1 && by0 < ay1;
    }

    private void Retire(List<Gta5Chunk> wanted)
    {
        List<Gta5Chunk>? missing = null;
        double now = _clock.Elapsed.TotalSeconds;
        foreach (var chunk in _loaded.Keys.Where(c => !Rendered(c, Hysteresis)).ToList())
        {
            if (!_retiring.TryGetValue(chunk, out double since))
                _retiring[chunk] = since = now;
            bool gone = now - since > RetireGrace || NearOf(chunk.Cell) > ViewRadius + Hysteresis * 2;
            if (!gone)
            {
                missing ??= wanted.FindAll(w => !_loaded.ContainsKey(w));
                if (missing.Exists(w => Overlaps(w, chunk))) continue;
            }
            _retiring.Remove(chunk);
            _loaded.Remove(chunk);
            Drop(chunk);
        }
        foreach (var chunk in _retiring.Keys.Where(c => !_loaded.ContainsKey(c) || Rendered(c, Hysteresis)).ToList())
            _retiring.Remove(chunk);
        foreach (var chunk in _stale.Keys.Where(c => !Rendered(c, Hysteresis)).ToList())
        {
            _stale.Remove(chunk);
            if (!_loaded.ContainsKey(chunk)) Drop(chunk);
        }
    }

    private static bool IsOptional(Gta5Chunk chunk) => chunk.Tier == Gta5StreamTier.Detail;

    private void Pump()
    {
        if (!_streaming) return;
        var wanted = Wanted();
        long total = _loaded.Values.Sum() + _stale.Values.Sum();
        List<Gta5Chunk>? evictable = null;
        foreach (var chunk in wanted)
        {
            if (_loading.Count >= MaxInflight || UploadBacklog() > MaxUploadBacklog) break;
            if (_loaded.ContainsKey(chunk) || _loading.ContainsKey(chunk)) continue;
            if (total >= GeometryBudget && IsOptional(chunk))
            {
                float d = NearOf(chunk.Cell);
                evictable ??= [.. _loaded.Keys.Where(c => IsOptional(c) || !Rendered(c, Hysteresis)).OrderBy(c => NearOf(c.Cell))];
                while (total >= GeometryBudget && evictable.Count > 0 && NearOf(evictable[^1].Cell) > d)
                {
                    var farthest = evictable[^1];
                    evictable.RemoveAt(evictable.Count - 1);
                    total -= _loaded[farthest];
                    _loaded.Remove(farthest);
                    _retiring.Remove(farthest);
                    Drop(farthest);
                }
                if (total >= GeometryBudget) continue;
            }
            _ = LoadAsync(chunk, _generation);
        }
        Retire(wanted);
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

    private Gta5StreamTier TierOf(Gta5MapEntity e)
    {
        if (e.IsInterior) return Gta5StreamTier.Far;
        float lod = e.LodDistance > 0 ? e.LodDistance : _world.Archetype(e.Archetype)?.LodDistance ?? 0;
        if (lod <= 0 || lod > NearLod) return Gta5StreamTier.Far;
        return lod <= DetailLod && e.ParentIndex < 0 ? Gta5StreamTier.Detail : Gta5StreamTier.Near;
    }

    private (Scene? Scene, long Bytes, bool Timed, List<Gta5LodNode> Nodes) Build(Gta5Chunk chunk, int hour, CancellationToken ct)
    {
        var placements = Index.Placements(chunk.Cell, ct);
        if (chunk.Level == 0)
        {
            var tier = chunk.Tier == Gta5StreamTier.Mid ? Gta5StreamTier.Near : chunk.Tier;
            placements = placements.FindAll(p => TierOf(p.Entity) == tier);
        }
        var entities = placements.ConvertAll(p => p.Entity);
        var nodes = placements.ConvertAll(p => Gta5LodNode.From(p.Id, Index.ParentOf(p.Id), p.Entity, _world.Archetype(p.Entity.Archetype)?.LodDistance ?? 0f));
        var lodIds = new Dictionary<Gta5MapEntity, int>(placements.Count, ReferenceEqualityComparer.Instance);
        foreach (var (entity, id) in placements)
            lodIds[entity] = id;
        var grass = chunk.Level == 0 && chunk.Tier == Gta5StreamTier.Detail ? Thin(Index.Grass(chunk.Cell, ct)) : [];
        if (entities.Count == 0 && grass.Count == 0) return (null, 0, false, nodes);
        var placed = _world.Expand(entities);
        uint blocks = chunk.Level switch
        {
            0 => chunk.Tier is Gta5StreamTier.Far or Gta5StreamTier.Mid ? FarBlockSize : Gta5WorldLoader.HdBlockSize,
            1 => LodBlockSize,
            _ => DistantBlockSize,
        };
        var (scene, stats, _) = _loader.Build(placed, SizeOf(chunk.Level), ct, null, blocks, grass, hour, lodIds);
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
        string info = $"GTA V map streaming    {_camera.X:F0}, {_camera.Y:F0}    {hd:N0} detail + {lod:N0} LOD chunks"
            + (_loading.Count > 0 ? $", {_loading.Count} loading" : string.Empty)
            + $"    {total >> 20:N0} MB geometry"
            + (total >= GeometryBudget ? " (memory budget reached)" : string.Empty)
            + (_failed > 0 ? $"    {_failed} failed" : string.Empty);
        InfoChanged?.Invoke(info, _loading.Count > 0);
    }
}
