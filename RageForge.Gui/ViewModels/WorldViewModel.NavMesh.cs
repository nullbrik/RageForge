/* RAGEFORGE - World View Model Navigation Layer */

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gui.ViewModels;

public sealed partial class WorldViewModel
{
    private const float NavMeshRadius = 450f;
    private const int MaxNavMeshInflight = 4;
    private readonly Dictionary<int, StreamChunk> _navShown = [];
    private readonly HashSet<int> _navLoading = [];
    private List<(IndexEntry Entry, Vector2 Min, Vector2 Max)>? _navTiles;
    private Task? _navIndexing;
    private int _navGeneration;

    [ObservableProperty] private bool _showNavMesh;

    [ObservableProperty] private bool _navMeshRoadsOnly;

    [RelayCommand]
    private void ToggleNavMesh() => ShowNavMesh = !ShowNavMesh;

    [RelayCommand]
    private void ToggleNavMeshRoads() => NavMeshRoadsOnly = !NavMeshRoadsOnly;

    partial void OnShowNavMeshChanged(bool value)
    {
        if (value) RefreshNavMesh();
        else DropNavMesh();
    }

    partial void OnNavMeshRoadsOnlyChanged(bool value)
    {
        DropNavMesh();
        RefreshNavMesh();
    }

    private static StreamChunk NavChunk(int tile) => new(new GridCell(tile, int.MinValue), StreamTier.Navigation);

    private void DropNavMesh()
    {
        _navGeneration++;
        foreach (var chunk in _navShown.Values) ChunkDropped?.Invoke(chunk);
        _navShown.Clear();
        _navLoading.Clear();
    }

    private void RefreshNavMesh()
    {
        if (!ShowNavMesh || !_streaming) return;
        if (_navTiles is null)
        {
            _navIndexing ??= IndexNavMeshAsync();
            return;
        }
        float reach = NavMeshRadius + MathF.Min(_height, 600f);
        bool Near(int i)
        {
            var (_, min, max) = _navTiles[i];
            float dx = MathF.Max(MathF.Max(min.X - _camera.X, 0), _camera.X - max.X), dy = MathF.Max(MathF.Max(min.Y - _camera.Y, 0), _camera.Y - max.Y);
            return dx * dx + dy * dy <= reach * reach;
        }
        foreach (int tile in _navShown.Keys.Where(t => !Near(t)).ToList())
        {
            ChunkDropped?.Invoke(_navShown[tile]);
            _navShown.Remove(tile);
        }
        var wanted = Enumerable.Range(0, _navTiles.Count).Where(i => !_navShown.ContainsKey(i) && !_navLoading.Contains(i) && Near(i))
            .OrderBy(i => Vector2.Distance((_navTiles[i].Min + _navTiles[i].Max) / 2, _camera)).ToList();
        foreach (int tile in wanted)
        {
            if (_navLoading.Count >= MaxNavMeshInflight) break;
            _ = LoadNavTileAsync(tile, _navGeneration);
        }
    }

    private async Task IndexNavMeshAsync()
    {
        var index = _index();
        string root = _gameRoot();
        var tiles = await Task.Run(() =>
        {
            var found = new System.Collections.Concurrent.ConcurrentBag<(IndexEntry, Vector2, Vector2)>();
            var candidates = index.Where(e => e.Archive.Equals("navmeshes.rpf", System.StringComparison.OrdinalIgnoreCase) && e.Kind is ResourceKind.Resource or ResourceKind.RageObj).ToList();
            Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = System.Math.Max(2, System.Environment.ProcessorCount / 4) }, e =>
            {
                try
                {
                    var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                    if (NavMesh.Probe(r) && NavMesh.Bounds(r) is { } b) found.Add((e, new Vector2(b.Min.X, b.Min.Y), new Vector2(b.Max.X, b.Max.Y)));
                }
                catch (System.Exception ex) when (ex is IOException or InvalidDataException or System.InvalidOperationException or System.ArgumentException or System.IndexOutOfRangeException)
                {
                }
            });
            return found.OrderBy(t => t.Item1.Offset).ToList();
        });
        _navTiles = tiles;
        _status($"World: {tiles.Count:N0} navigation tiles indexed");
        RefreshNavMesh();
    }

    private async Task LoadNavTileAsync(int tile, int generation)
    {
        _navLoading.Add(tile);
        var entry = _navTiles![tile].Entry;
        string root = _gameRoot();
        bool roads = NavMeshRoadsOnly;
        Scene? scene = null;
        try
        {
            scene = await Task.Run(() =>
            {
                var r = entry.Load(Path.Combine(root, entry.Archive), withGfx: false);
                if (NavMesh.Parse(r) is not { Polygons.Length: > 0 } mesh) return null;
                var decoded = mesh.ToMesh(roads);
                if (decoded.Indices.Count == 0) return null;
                var centre = (mesh.Min + mesh.Max) / 2;
                var model = new SceneModel(0, "navmesh", [decoded], centre, (mesh.Max - mesh.Min).Length() / 2);
                return new Scene { Models = [model], Instances = [new SceneInstance(0, -1, Matrix4x4.Identity)], MissingModels = 0 };
            });
        }
        catch (System.Exception ex) when (ex is IOException or InvalidDataException or System.InvalidOperationException or System.ArgumentException or System.IndexOutOfRangeException)
        {
        }
        finally
        {
            if (generation == _navGeneration) _navLoading.Remove(tile);
        }
        if (generation != _navGeneration || !ShowNavMesh) return;
        var chunk = NavChunk(tile);
        _navShown[tile] = chunk;
        if (scene is not null) ChunkReady?.Invoke(chunk, scene);
        RefreshNavMesh();
    }
}
