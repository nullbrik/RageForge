/* RAGEFORGE - Game List View Model */

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Gta5.Maps;
using RageForge.Gta6.World;
using RageForge.Gui.Models;
using RageForge.Gui.Sources;

namespace RageForge.Gui.ViewModels;

public sealed partial class GameListViewModel : ViewModelBase
{
    private const int MaxShown = 5000;

    private readonly Func<IReadOnlyList<RowItem>> _items;
    private readonly Func<RowItem, IProgress<string>, CancellationToken, Task<WorldScene>>? _load;
    private readonly Func<bool, IProgress<string>, CancellationToken, Task<MapStreamer>>? _openStream;
    private readonly Func<RowItem, Vector3?>? _centerOf;
    private MapStreamer? _streamer;
    private readonly string _pending;
    private readonly Action<string> _status;
    private IReadOnlyList<RowItem> _all = [];
    private CancellationTokenSource? _loadCts;
    private RowItem? _loadedRow;

    public GameListViewModel(string placeholder, string pending, Func<IReadOnlyList<RowItem>> items, Action<string> status,
        Func<RowItem, IProgress<string>, CancellationToken, Task<WorldScene>>? load = null,
        Func<bool, IProgress<string>, CancellationToken, Task<MapStreamer>>? openStream = null,
        Func<RowItem, Vector3?>? centerOf = null)
    {
        _openStream = openStream;
        _centerOf = centerOf;
        Placeholder = placeholder;
        _pending = pending;
        _items = items;
        _status = status;
        _load = load;
        Filters = ["All"];
    }

    public string Placeholder { get; }

    public bool CanLoad => _load is not null;

    public bool CanStream => _openStream is not null;

    public event Action<MapChunk, Scene>? ChunkReady;
    public event Action<MapChunk>? ChunkDropped;
    public event Action<Vector3, float, float>? StreamStarted;
    public event Action<float[], IReadOnlyList<Vector4>>? WaterReady;
    public event Action<float[]>? LightsReady;
    public event Action<IReadOnlyList<Gta5LodLight>>? LodLightsChanged;

    public Func<int> UploadBacklog { get; set; } = () => 0;

    public Func<RageForge.Gta6.Ttpf.TtpfFormat, bool> NativeFormats { get; set; } = _ => false;

    public ObservableCollection<string> Filters { get; }

    [ObservableProperty] private ObservableCollection<RowItem> _rows = [];
    [ObservableProperty] private RowItem? _selected;
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private string _filter = "All";
    [ObservableProperty] private string _listInfo = string.Empty;
    [ObservableProperty] private string _info = string.Empty;
    [ObservableProperty] private Scene? _scene;
    [ObservableProperty] private Vector4 _focus;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _sceneInfo = string.Empty;
    [ObservableProperty] private bool _isStreaming;
    [ObservableProperty] private double _timeOfDay = DayHour;
    [ObservableProperty] private bool _showWater = true;
    [ObservableProperty] private bool _showShadows = true;

    [ObservableProperty] private bool _enableDlc;

    [RelayCommand]
    private void ToggleShadows() => ShowShadows = !ShowShadows;

    [RelayCommand]
    private async Task ToggleDlcAsync()
    {
        EnableDlc = !EnableDlc;
        if (IsStreaming && _camera is { } camera) await OpenStreamAsync(camera);
    }

    [ObservableProperty] private string _weather = "EXTRASUNNY";

    [ObservableProperty] private IReadOnlyList<string> _weatherNames = [];

    public event Action<Func<double, RageForge.Gui.Controls.Atmosphere>?>? WeatherChanged;

    [RelayCommand]
    private void SetWeather(string name) => Weather = name;

    partial void OnWeatherChanged(string value) => ApplyWeather();

    private void ApplyWeather()
    {
        if (_streamer is { } streamer)
            WeatherChanged?.Invoke(streamer.Weather(Weather) is { } cycle ? hours => streamer.Atmosphere(cycle, hours) : null);
    }

    private const double DawnHour = 6.75;
    private const double DayHour = 13.0;
    private const double SunsetHour = 18.25;
    private const double NightHour = 23.0;

    public event Action<int>? HourChanged;

    public bool IsDawn => Math.Abs(TimeOfDay - DawnHour) < 0.01;
    public bool IsDay => Math.Abs(TimeOfDay - DayHour) < 0.01;
    public bool IsSunset => Math.Abs(TimeOfDay - SunsetHour) < 0.01;
    public bool IsNight => Math.Abs(TimeOfDay - NightHour) < 0.01;

    [RelayCommand]
    private void SetTime(string preset) => TimeOfDay = preset switch
    {
        "dawn" => DawnHour,
        "sunset" => SunsetHour,
        "night" => NightHour,
        _ => DayHour,
    };

    [RelayCommand]
    private void ToggleWater() => ShowWater = !ShowWater;

    partial void OnTimeOfDayChanged(double value)
    {
        OnPropertyChanged(nameof(IsDawn));
        OnPropertyChanged(nameof(IsDay));
        OnPropertyChanged(nameof(IsSunset));
        OnPropertyChanged(nameof(IsNight));
        int hour = (int)Math.Floor(value) % 24;
        HourChanged?.Invoke(hour);
        if (_streamer is { } streamer)
            streamer.Hour = hour;
        if (!IsStreaming && _loadedRow is not null)
            Reload();
    }

    public bool HasScene => Scene is not null || IsStreaming;

    partial void OnSceneChanged(Scene? value) => OnPropertyChanged(nameof(HasScene));

    partial void OnIsStreamingChanged(bool value) => OnPropertyChanged(nameof(HasScene));

    public float StreamCameraRadius { get; set; } = 180f;

    public event Action? StreamSwapped;

    private (Vector3 Eye, float Height)? _camera;

    [RelayCommand]
    private Task StreamMapAsync() => OpenStreamAsync(null);

    private async Task OpenStreamAsync((Vector3 Eye, float Height)? keep)
    {
        if (_openStream is null)
        {
            _status(_pending);
            return;
        }
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = _loadCts = new CancellationTokenSource();
        IsLoading = true;
        SceneInfo = "Preparing map streaming...";
        try
        {
            var streamer = await _openStream(EnableDlc, new Progress<string>(s => { if (cts == _loadCts) SceneInfo = s; }), cts.Token);
            if (cts != _loadCts) return;
            Attach(streamer);
            WaterReady?.Invoke(streamer.WaterTriangles, streamer.WaterHoles);
            LightsReady?.Invoke(streamer.Lights);
            WeatherNames = streamer.WeatherNames;
            if (WeatherNames.Count > 0 && !WeatherNames.Contains(Weather))
                Weather = WeatherNames[0];
            ApplyWeather();
            var center = keep?.Eye ?? (Selected is { } row ? _centerOf?.Invoke(row) : null) ?? streamer.DefaultCenter;
            _loadedRow = null;
            Scene = null;
            Focus = Vector4.Zero;
            IsStreaming = true;
            if (keep is null) StreamStarted?.Invoke(center, MapStreamer.ViewRadius, StreamCameraRadius);
            else StreamSwapped?.Invoke();
            streamer.Start(center, keep?.Height ?? 270f);
            _status($"World: streaming the {streamer.Title} map from {center.X:F0}, {center.Y:F0}");
        }
        catch (OperationCanceledException)
        {
            if (cts == _loadCts) SceneInfo = "Loading cancelled.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.IO.InvalidDataException or System.IO.IOException)
        {
            if (cts == _loadCts) SceneInfo = $"Loading failed: {ex.Message}";
        }
        finally
        {
            if (cts == _loadCts && !IsStreaming) IsLoading = false;
        }
    }

    public RageForge.Gta5.Maps.Gta5LodTree? LodTree => _streamer?.Tree;

    public const float ExportRadius = RageForge.Gta6.Export.SceneGlbExporter.DefaultRadius;

    public Vector3? ExportCenter => _camera?.Eye ?? (Focus.W > 0 ? new Vector3(Focus.X, Focus.Y, Focus.Z) : null);

    private void Attach(MapStreamer streamer)
    {
        if (ReferenceEquals(streamer, _streamer)) return;
        StopStreaming();
        _streamer = streamer;
        streamer.UploadBacklog = () => UploadBacklog();
        streamer.Hour = (int)Math.Floor(TimeOfDay) % 24;
        streamer.NativeFormats = f => NativeFormats(f);
        streamer.ChunkReady += (chunk, scene) => ChunkReady?.Invoke(chunk, scene);
        streamer.ChunkDropped += chunk => ChunkDropped?.Invoke(chunk);
        streamer.LodLightsChanged += lights => LodLightsChanged?.Invoke(lights);
        streamer.InfoChanged += (info, loading) =>
        {
            if (!IsStreaming) return;
            SceneInfo = info;
            IsLoading = loading;
        };
    }

    public void UpdateCamera(Vector3 target, float height)
    {
        _camera = (target, height);
        _streamer?.UpdateCamera(target, height);
    }

    public void ResumeStreaming() => _streamer?.Resume();

    private void StopStreaming()
    {
        _streamer?.Stop();
        IsStreaming = false;
    }

    public void Activate()
    {
        _all = _items();
        var kinds = _all.Select(i => i.Type).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k).ToList();
        Filters.Clear();
        Filters.Add("All");
        foreach (var k in kinds)
            Filters.Add(k);
        Filter = "All";
        Apply();
        Info = _all.Count == 0 ? "Nothing to show yet: the archives are still loading." : _pending;
    }

    partial void OnSearchChanged(string value) => Apply();

    partial void OnFilterChanged(string value) => Apply();

    partial void OnSelectedChanged(RowItem? value)
    {
        if (value is not null)
            Info = $"{value.Name}    {value.Type}    {value.Location}\n{_pending}";
    }

    private void Apply()
    {
        var q = Search.Trim();
        var rows = _all.Where(i => (Filter is null or "All" || i.Type == Filter)
            && (q.Length == 0 || i.Name.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        Rows = new ObservableCollection<RowItem>(rows.Take(MaxShown));
        ListInfo = rows.Count > MaxShown ? $"{rows.Count:N0} items ({MaxShown:N0} shown)" : $"{rows.Count:N0} items";
    }

    [RelayCommand]
    private async Task LoadSelectedAsync()
    {
        if (Selected is null)
        {
            _status("Select an item first.");
            return;
        }
        if (_load is null)
        {
            _status(_pending);
            return;
        }
        await LoadAsync(Selected);
    }

    [RelayCommand]
    private void CancelLoad()
    {
        _loadCts?.Cancel();
        if (IsStreaming)
        {
            StopStreaming();
            SceneInfo = "Map streaming stopped.";
            IsLoading = false;
        }
    }

    public void Reload()
    {
        if (IsStreaming)
            _streamer?.Reload();
        else if (_loadedRow is { } row)
            _ = LoadAsync(row);
    }

    private async Task LoadAsync(RowItem row)
    {
        StopStreaming();
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = _loadCts = new CancellationTokenSource();
        IsLoading = true;
        SceneInfo = $"Loading {row.Name}...";
        try
        {
            var result = await _load!(row, new Progress<string>(s => { if (cts == _loadCts) SceneInfo = s; }), cts.Token);
            if (cts != _loadCts) return;
            Focus = result.Focus;
            Scene = result.Scene;
            SceneInfo = result.Info;
            _loadedRow = row;
            _status($"World: {result.Info}");
        }
        catch (OperationCanceledException)
        {
            if (cts == _loadCts) SceneInfo = "Loading cancelled.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.IO.InvalidDataException or System.IO.IOException)
        {
            if (cts == _loadCts) SceneInfo = $"Loading failed: {ex.Message}";
        }
        finally
        {
            if (cts == _loadCts) IsLoading = false;
        }
    }
}
