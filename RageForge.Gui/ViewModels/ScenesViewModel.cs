/* RAGEFORGE - Scenes View Model */

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Core.Hashing;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Index;
using RageForge.Gta6.Peds;
using RageForge.Gui.Sources;

namespace RageForge.Gui.ViewModels;

public sealed record SceneRow(string Name, IReadOnlyList<string> Cast, int Props, int Cameras)
{
    public string CastText => Cast.Count == 0 ? string.Empty : string.Join(", ", Cast);
}

public sealed record SceneClipRow(string Clip, string Handle, string Character, string Match, bool CanPlay);

public sealed record SceneChoice(string Scene, string? Clip, string? Character);

public sealed partial class ScenesViewModel : ViewModelBase
{
    private readonly MainViewModel _main;
    private readonly IReadOnlyList<string> _names;
    private List<SceneRow> _all = [];
    private List<SceneFile> _files = [];
    private IReadOnlyList<PedCharacter> _library = [];
    private ModelWardrobes? _wardrobes;
    private CancellationTokenSource? _clipsCts;

    public ScenesViewModel(MainViewModel main, IReadOnlyList<string> scenes)
    {
        _main = main;
        _names = scenes;
        _all = [.. scenes.Select(s => new SceneRow(s, [], 0, 0))];
        Refilter();
        _ = LoadCastAsync();
    }

    public ObservableCollection<SceneRow> Rows { get; } = [];
    public ObservableCollection<SceneClipRow> Clips { get; } = [];

    [ObservableProperty] private string _nameFilter = string.Empty;
    [ObservableProperty] private string _castFilter = string.Empty;
    [ObservableProperty] private SceneRow? _selected;
    [ObservableProperty] private SceneClipRow? _selectedClip;
    [ObservableProperty] private string _count = string.Empty;
    [ObservableProperty] private string _castInfo = "Reading the scene casts...";
    [ObservableProperty] private string _clipsInfo = string.Empty;
    [ObservableProperty] private bool _castReady;

    public event Action<SceneChoice>? Chosen;

    partial void OnNameFilterChanged(string value) => Refilter();
    partial void OnCastFilterChanged(string value) => Refilter();

    partial void OnSelectedChanged(SceneRow? value)
    {
        Clips.Clear();
        ClipsInfo = value is null ? string.Empty : "Load the clips to see who plays which part and play a clip on its character.";
    }

    private static string[] Terms(string q) => q.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);

    private void Refilter()
    {
        var name = Terms(NameFilter);
        var cast = Terms(CastFilter);
        var rows = _all.Where(r => name.All(t => r.Name.Contains(t, StringComparison.OrdinalIgnoreCase))
                                   && cast.All(t => r.Cast.Any(c => c.Contains(t, StringComparison.OrdinalIgnoreCase)))).ToList();
        var keep = Selected?.Name;
        Rows.Clear();
        foreach (var r in rows) Rows.Add(r);
        if (keep is not null) Selected = Rows.FirstOrDefault(r => r.Name == keep);
        Count = $"{rows.Count:N0} of {_all.Count:N0} cutscenes";
    }

    private async Task LoadCastAsync()
    {
        if (_main.Source is not Gta6Source gta6) return;
        var index = gta6.All;
        string root = gta6.FolderPath;
        try
        {
            var (rows, files, library, wardrobes) = await Task.Run(() =>
            {
                var files = SceneCast.LoadFiles(root, index);
                var library = PedLibrary.Build(index);
                ModelWardrobes? wardrobes = null;
                try { wardrobes = ModelWardrobes.Load(root, index, GameIndexer.DefaultIndexDir); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { }
                var names = new Dictionary<ulong, string>();
                foreach (var c in library) names.TryAdd(Murmur3.NameId(c.Name.ToLowerInvariant()), c.Name);
                if (wardrobes is not null)
                    foreach (var m in wardrobes.Models) names.TryAdd(m.Id, m.Label);
                var rows = _names.Select(scene =>
                {
                    var objects = SceneCast.ObjectsOf(files, SceneCast.SceneOf(scene));
                    var cast = objects.Where(o => o.Kind == SceneObjectKind.Ped && o.Model != 0)
                        .Select(o => names.TryGetValue(o.Model, out var n) ? n : $"ped_{o.Model:x16}")
                        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
                    return new SceneRow(scene, cast, objects.Count(o => o.Kind == SceneObjectKind.Prop), objects.Count(o => o.Kind == SceneObjectKind.Camera));
                }).ToList();
                return (rows, files, (IReadOnlyList<PedCharacter>)library, wardrobes);
            });
            _all = rows;
            _files = files;
            _library = library;
            _wardrobes = wardrobes;
            CastReady = true;
            CastInfo = $"{rows.Count(r => r.Cast.Count > 0):N0} cutscenes with a known cast";
            Refilter();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            CastInfo = $"Cannot read the casts: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task LoadClipsAsync()
    {
        if (Selected is not { } row) return;
        _clipsCts?.Cancel();
        _clipsCts?.Dispose();
        var cts = _clipsCts = new CancellationTokenSource();
        Clips.Clear();
        ClipsInfo = "Opening the clip dictionary...";
        var catalog = await _main.CutsceneCatalogAsync();
        if (catalog is null || cts.IsCancellationRequested) return;
        try
        {
            var rows = await Task.Run(() =>
            {
                if (catalog.Open(row.Name) is not { } dictionary) return null;
                var objects = SceneCast.ObjectsOf(_files, SceneCast.SceneOf(row.Name));
                return dictionary.Clips.Where(c => !c.Name.EndsWith("_face", StringComparison.OrdinalIgnoreCase)).Select(c =>
                {
                    string handle = SceneCast.HandleOf(c.Name);
                    var member = SceneCast.Resolve(handle, objects, _library, _wardrobes);
                    string character = member.Character?.Name ?? string.Empty;
                    string match = member.Match switch
                    {
                        CastMatch.Wardrobe => "scene model wardrobe",
                        CastMatch.Model => "scene model",
                        CastMatch.Handle => "named by handle",
                        _ => member.Object is null ? "camera or prop" : "unknown model",
                    };
                    return new SceneClipRow(c.Name, handle, character, match, character.Length > 0 && member.Match is CastMatch.Model or CastMatch.Handle);
                }).ToList();
            }, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (rows is null)
            {
                ClipsInfo = "No readable clip dictionary.";
                return;
            }
            foreach (var r in rows) Clips.Add(r);
            ClipsInfo = $"{rows.Count:N0} clips, {rows.Count(r => r.Character.Length > 0):N0} on a known character";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {
            ClipsInfo = $"Cannot open the clips: {ex.Message}";
        }
    }

    [RelayCommand]
    private void Play(SceneClipRow? clip)
    {
        clip ??= SelectedClip;
        if (clip is not { CanPlay: true } || Selected is not { } row) return;
        Chosen?.Invoke(new SceneChoice(row.Name, clip.Clip, clip.Character));
    }

    [RelayCommand]
    private void Export()
    {
        if (Selected is { } row) Chosen?.Invoke(new SceneChoice(row.Name, null, null));
    }
}
