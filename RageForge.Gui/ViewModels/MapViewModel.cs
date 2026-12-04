/* RAGEFORGE - Map 2D View Model */

using System.Collections.ObjectModel;
using System.Numerics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;
using RageForge.Gui.Imaging;
using RageForge.Gui.Sources;

namespace RageForge.Gui.ViewModels;

public readonly record struct MapSegment(Vector2 From, Vector2 To, int Class, uint Street);

public sealed record MapPlace(IndexEntry Entry, Vector2 Position, float Radius, bool Interior)
{
    public string Name => Entry.Name;
    public string Kind => Interior ? "Interior" : "Map placement";
    public string Location => $"{Position.X:F0}, {Position.Y:F0}";
}

public sealed partial class MapViewModel : ViewModelBase
{
    public static readonly float[] SpeedClasses = [12f, 20f, 30f, float.MaxValue];

    private readonly MainViewModel _main;
    private bool _loading;
    private IReadOnlyList<IndexEntry>? _loadedFrom;
    private Dictionary<uint, (string Key, string Label)> _streets = [];

    public MapViewModel(MainViewModel main)
    {
        _main = main;
    }

    public event Action? DataChanged;
    public event Action<Vector2, float>? FocusRequested;

    public HeightMap? Terrain { get; private set; }
    public Bitmap? TerrainImage { get; private set; }
    public IReadOnlyList<MapSegment> Roads { get; private set; } = [];
    public IReadOnlyList<Vector2> Junctions { get; private set; } = [];
    public IReadOnlyList<Vector2> Signals { get; private set; } = [];
    public IReadOnlyList<MapPlace> Places { get; private set; } = [];

    public ObservableCollection<MapPlace> SearchHits { get; } = [];

    [ObservableProperty] private bool _showTerrain = true;
    [ObservableProperty] private bool _showRoads = true;
    [ObservableProperty] private bool _showJunctions = true;
    [ObservableProperty] private bool _showPlacements = true;
    [ObservableProperty] private bool _showInteriors = true;
    [ObservableProperty] private bool _measuring;
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private MapPlace? _selectedPlace;
    [ObservableProperty] private string _info = "Open this page to read the height map, roads and placements of the index.";
    [ObservableProperty] private string _cursorText = string.Empty;
    [ObservableProperty] private string _measureText = string.Empty;

    partial void OnShowTerrainChanged(bool value) => DataChanged?.Invoke();
    partial void OnShowRoadsChanged(bool value) => DataChanged?.Invoke();
    partial void OnShowJunctionsChanged(bool value) => DataChanged?.Invoke();
    partial void OnShowPlacementsChanged(bool value) => DataChanged?.Invoke();
    partial void OnShowInteriorsChanged(bool value) => DataChanged?.Invoke();

    partial void OnMeasuringChanged(bool value)
    {
        MeasureText = value ? "Click points on the map; right click clears." : string.Empty;
        DataChanged?.Invoke();
    }

    partial void OnSelectedPlaceChanged(MapPlace? value)
    {
        if (value is not null) FocusRequested?.Invoke(value.Position, Math.Max(60f, value.Radius * 3));
        DataChanged?.Invoke();
    }

    partial void OnSearchChanged(string value)
    {
        SearchHits.Clear();
        string q = value.Trim();
        if (q.Length < 2) return;
        foreach (var p in Places.Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(200))
            SearchHits.Add(p);
    }

    public async Task ActivateAsync()
    {
        if (_main.Source is not Gta6Source gta6 || _loading) return;
        var all = gta6.All;
        if (ReferenceEquals(all, _loadedFrom)) return;
        if (all.Count == 0)
        {
            Info = "Load or build the index first (Index menu).";
            return;
        }
        _loading = true;
        _loadedFrom = all;
        string root = gta6.FolderPath;
        try
        {
            Info = "Reading placements...";
            Places = await Task.Run(() => all.Where(e => e.Tag is "mp" or "it" && e.HasBounds)
                .Select(e => new MapPlace(e, new Vector2(e.Bounds.X, e.Bounds.Y), e.Bounds.W, e.Tag == "it")).ToList());
            DataChanged?.Invoke();
            Info = "Reading the height map...";
            var (terrain, rgba) = await Task.Run(() =>
            {
                var map = HeightMap.Load(all, root);
                return (map, map is null ? null : Shade(map));
            });
            Terrain = terrain;
            TerrainImage = terrain is not null && rgba is not null ? BitmapFactory.FromRgba(rgba, terrain.Width, terrain.Height) : null;
            if (terrain is not null)
                FocusRequested?.Invoke(new Vector2((terrain.Min.X + terrain.Max.X) / 2, (terrain.Min.Y + terrain.Max.Y) / 2),
                    Math.Max(terrain.Max.X - terrain.Min.X, terrain.Max.Y - terrain.Min.Y) / 2);
            DataChanged?.Invoke();
            Info = "Reading the road network...";
            var (roads, junctions, signals, streets) = await Task.Run<(List<MapSegment>, List<Vector2>, List<Vector2>, Dictionary<uint, (string Key, string Label)>)>(() =>
            {
                var network = RoadNetwork.Load(all, root);
                if (network is null) return ([], [], [], []);
                var segs = new List<MapSegment>();
                foreach (var (from, to, _) in network.Segments())
                {
                    float speed = MathF.Max(from.SpeedLimit, to.SpeedLimit);
                    segs.Add(new MapSegment(new Vector2(from.Position.X, from.Position.Y), new Vector2(to.Position.X, to.Position.Y),
                        Array.FindIndex(SpeedClasses, c => speed <= c), from.Street != 0 ? from.Street : to.Street));
                }
                var byKey = new Dictionary<uint, Vector3>();
                foreach (var n in network.Nodes) byKey.TryAdd(n.Key, n.Position);
                var plain = new List<Vector2>();
                var lit = new List<Vector2>();
                foreach (var j in network.Junctions)
                    if (byKey.TryGetValue(j.Node, out var p))
                        (j.Signalised ? lit : plain).Add(new Vector2(p.X, p.Y));
                Dictionary<uint, (string Key, string Label)> labels;
                try { labels = RoadNetwork.LoadStreetLabels(all, root); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { labels = []; }
                return (segs, plain, lit, labels);
            });
            Roads = roads;
            Junctions = junctions;
            Signals = signals;
            _streets = streets;
            DataChanged?.Invoke();
            Info = $"{Places.Count(p => !p.Interior):N0} placements, {Places.Count(p => p.Interior):N0} interiors, {Roads.Count:N0} road segments, {Junctions.Count + Signals.Count:N0} junctions"
                   + (terrain is null ? ", no height map" : $", height map {terrain.Width}x{terrain.Height} at {terrain.CellSize:F1} m");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            Info = $"Cannot read the map data: {ex.Message}";
            _loadedFrom = null;
        }
        finally
        {
            _loading = false;
        }
    }

    public static byte[] Shade(HeightMap map)
    {
        int w = map.Width, h = map.Height;
        var rgba = new byte[w * h * 4];
        float step = (map.Max.Z - map.Min.Z) / 255f;
        float cell = MathF.Max(0.01f, map.CellSize);
        var light = Vector3.Normalize(new Vector3(-1, 1, 1.4f));
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                byte v = map.Sample(x, y);
                int o = ((h - 1 - y) * w + x) * 4;
                rgba[o + 3] = 255;
                if (v == map.Fill)
                {
                    rgba[o] = 22;
                    rgba[o + 1] = 40;
                    rgba[o + 2] = 58;
                    continue;
                }
                float dx = (map.Sample(x + 1, y) - map.Sample(x - 1, y)) * step / (2 * cell);
                float dy = (map.Sample(x, y + 1) - map.Sample(x, y - 1)) * step / (2 * cell);
                float shade = Math.Clamp(Vector3.Dot(Vector3.Normalize(new Vector3(-dx, -dy, 1)), light), 0.25f, 1f);
                var c = Ramp(v / 255f);
                rgba[o] = (byte)(c.X * shade * 255);
                rgba[o + 1] = (byte)(c.Y * shade * 255);
                rgba[o + 2] = (byte)(c.Z * shade * 255);
            }
        return rgba;
    }

    private static Vector3 Ramp(float t)
    {
        Span<Vector3> stops = [new(0.36f, 0.45f, 0.30f), new(0.50f, 0.52f, 0.34f), new(0.58f, 0.52f, 0.40f), new(0.62f, 0.60f, 0.58f), new(0.92f, 0.92f, 0.92f)];
        t = Math.Clamp(t * 2.2f, 0, 1) * (stops.Length - 1);
        int i = Math.Min(stops.Length - 2, (int)t);
        return Vector3.Lerp(stops[i], stops[i + 1], t - i);
    }

    public void Hover(Vector2 world, float metersPerPixel)
    {
        string text = $"X {world.X:F0}   Y {world.Y:F0}";
        if (Terrain is { } m)
        {
            int x = (int)((world.X - m.Min.X) / m.CellSize), y = (int)((world.Y - m.Min.Y) / m.CellSize);
            byte v = m.Sample(x, y);
            if (x >= 0 && y >= 0 && x < m.Width && y < m.Height)
                text += v == m.Fill ? "   sea" : $"   height {m.HeightAt(x, y):F0} m";
        }
        if (ShowRoads && NearestRoad(world, metersPerPixel * 6) is { } road && _streets.TryGetValue(road.Street, out var street))
            text += $"   {street.Label}";
        CursorText = text;
    }

    private MapSegment? NearestRoad(Vector2 p, float within)
    {
        MapSegment? best = null;
        float bestD = within * within;
        foreach (var s in Roads)
        {
            var ab = s.To - s.From;
            float len = ab.LengthSquared();
            float t = len > 0 ? Math.Clamp(Vector2.Dot(p - s.From, ab) / len, 0, 1) : 0;
            float d = Vector2.DistanceSquared(p, s.From + ab * t);
            if (d < bestD)
            {
                bestD = d;
                best = s;
            }
        }
        return best;
    }

    public MapPlace? PlaceAt(Vector2 world, float metersPerPixel)
    {
        MapPlace? best = null;
        float bestD = float.MaxValue;
        foreach (var p in Places)
        {
            if (p.Interior ? !ShowInteriors : !ShowPlacements) continue;
            float d = Vector2.Distance(world, p.Position);
            float reach = MathF.Max(p.Radius, metersPerPixel * 6);
            if (d <= reach && d / reach < bestD)
            {
                bestD = d / reach;
                best = p;
            }
        }
        return best;
    }

    public List<Vector2> MeasurePoints { get; } = [];

    public void AddMeasurePoint(Vector2 world)
    {
        MeasurePoints.Add(world);
        UpdateMeasure();
    }

    public void ClearMeasure()
    {
        MeasurePoints.Clear();
        UpdateMeasure();
    }

    private void UpdateMeasure()
    {
        float total = 0;
        for (int i = 1; i < MeasurePoints.Count; i++) total += Vector2.Distance(MeasurePoints[i - 1], MeasurePoints[i]);
        MeasureText = MeasurePoints.Count < 2 ? "Click points on the map; right click clears." : total >= 1000 ? $"{total / 1000:F2} km" : $"{total:F0} m";
        DataChanged?.Invoke();
    }

    [RelayCommand]
    private void OpenInWorld()
    {
        if (SelectedPlace is { } p) _main.OpenInWorld(Models.RowItem.ForEntry(p.Entry));
    }
}
