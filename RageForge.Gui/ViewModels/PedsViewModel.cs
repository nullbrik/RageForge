/* RAGEFORGE - Peds View Model */

using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Peds;

namespace RageForge.Gui.ViewModels;

public sealed record PedItem(PedCharacter Character)
{
    public string Name => Character.Name;
    public string Kind => Character.KindLabel;
    public string Glyph => "";
}

public sealed partial class PedsViewModel : ViewModelBase, IDisposable
{
    private readonly Func<string> _gameRoot;
    private readonly Func<IReadOnlyList<IndexEntry>> _index;
    private readonly Func<Task<TextureCatalog>> _catalog;
    private readonly Action<string> _status;
    private IReadOnlyList<IndexEntry>? _builtFrom;
    private List<PedCharacter> _all = [];
    private Task<FacePresets>? _faces;
    private IReadOnlyList<IndexEntry>? _facesFrom;
    private CancellationTokenSource? _filterCts;
    private CancellationTokenSource? _loadCts;

    public PedsViewModel(Func<string> gameRoot, Func<IReadOnlyList<IndexEntry>> index, Func<Task<TextureCatalog>> catalog, Action<string> status)
    {
        _gameRoot = gameRoot;
        _index = index;
        _catalog = catalog;
        _status = status;
    }

    public IReadOnlyList<string> Filters { get; } = ["All", "People", "Animals"];

    [ObservableProperty] private ObservableCollection<PedItem> _peds = [];
    [ObservableProperty] private PedItem? _selectedPed;
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private string _filter = "All";
    [ObservableProperty] private IReadOnlyList<DecodedMesh>? _meshes;
    [ObservableProperty] private HairLighting? _hairLighting;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _info = "Pick a character to assemble it.";
    [ObservableProperty] private string _listInfo = string.Empty;
    [ObservableProperty] private ObservableCollection<string> _outfits = [];
    [ObservableProperty] private int _selectedOutfit = -1;
    [ObservableProperty] private bool _hasOutfits;
    [ObservableProperty] private bool _canExport;
    [ObservableProperty] private bool _canExportClips;

    private AssembledPed? _assembled;

    private ModelWardrobes? _wardrobes;
    private IReadOnlyList<uint> _outfitVariations = [];
    private PedCharacter? _base;
    private bool _changingOutfits;

    partial void OnSelectedOutfitChanged(int value)
    {
        if (_changingOutfits || _base is not { WardrobeId: not 0 } ped || _wardrobes is not { } wardrobes || value < 0 || value >= _outfitVariations.Count) return;
        if (wardrobes.Dressed(ped.WardrobeId, _outfitVariations[value]) is { Count: > 0 } parts)
            _ = ShowAsync(PedLibrary.FromParts(ped.Name, ped.Name, parts, ped.WardrobeId) with { Kind = ped.Kind });
    }
    [ObservableProperty] private string _animationSearch = string.Empty;
    [ObservableProperty] private ObservableCollection<string> _animationDictionaries = [];
    [ObservableProperty] private string? _selectedDictionary;
    [ObservableProperty] private ObservableCollection<string> _clips = [];
    [ObservableProperty] private string? _selectedClip;
    [ObservableProperty] private string _animationInfo = "Type part of a dictionary name (e.g. idle, walk, fast_rope).";

    public event Action? PoseChanged;

    private Task<AnimationCatalog>? _animations;
    private IReadOnlyList<IndexEntry>? _animationsFrom;
    private Task<List<Skeleton>>? _bodies;
    private CancellationTokenSource? _animationCts;
    private ClipDictionary? _clipDictionary;
    private Poser? _poser;
    private Avalonia.Threading.DispatcherTimer? _timer;
    private readonly System.Diagnostics.Stopwatch _playClock = new();

    partial void OnAnimationSearchChanged(string value) => _ = SearchAnimationsAsync();

    partial void OnSelectedDictionaryChanged(string? value) => _ = OpenDictionaryAsync(value);

    partial void OnSelectedClipChanged(string? value) => PlayClip(value);

    private Task<AnimationCatalog> Animations()
    {
        var index = _index();
        var root = _gameRoot();
        if (_animations is null || !ReferenceEquals(_animationsFrom, index))
        {
            _animationsFrom = index;
            _animations = Task.Run(() => AnimationCatalog.Load(root, index, GameIndexer.DefaultIndexDir));
        }
        return _animations;
    }

    private Task<List<Skeleton>> Bodies()
    {
        var index = _index();
        var root = _gameRoot();
        return _bodies ??= Task.Run(() => new[] { "ambient_malebody", "ambient_femalebody" }
            .Select(n => index.Where(e => e.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).MaxBy(e => e.Size))
            .OfType<IndexEntry>()
            .Select(e => Skeleton.Find(e.Load(Path.Combine(root, e.Archive), withGfx: false)))
            .OfType<Skeleton>().ToList());
    }

    private async Task SearchAnimationsAsync()
    {
        _animationCts?.Cancel();
        var cts = _animationCts = new CancellationTokenSource();
        var search = AnimationSearch.Trim();
        try
        {
            await Task.Delay(200, cts.Token);
            if (search.Length < 2)
            {
                AnimationDictionaries = [];
                return;
            }
            if (_animations is null || !_animations.IsCompleted) AnimationInfo = "Listing animation dictionaries (first time only)...";
            var catalog = await Animations();
            if (cts.IsCancellationRequested) return;
            var matches = await Task.Run(() => catalog.Dictionaries.Select(d => d.Name)
                .Where(n => n.Contains(search, StringComparison.OrdinalIgnoreCase)).Take(500).ToList(), cts.Token);
            AnimationDictionaries = new ObservableCollection<string>(matches);
            AnimationInfo = $"{matches.Count:N0}{(matches.Count == 500 ? "+" : "")} dictionaries match ({catalog.Dictionaries.Count:N0} in all)";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            AnimationInfo = ex.Message;
        }
    }

    private async Task OpenDictionaryAsync(string? name)
    {
        StopAnimation();
        Clips = [];
        _clipDictionary = null;
        CanExportClips = false;
        if (name is null) return;
        try
        {
            var catalog = await Animations();
            var entry = catalog.Dictionaries.FirstOrDefault(d => d.Name == name);
            if (entry is null) return;
            var dictionary = await Task.Run(() => catalog.Open(entry));
            if (SelectedDictionary != name) return;
            _clipDictionary = dictionary;
            CanExportClips = dictionary is { Clips.Count: > 0 };
            Clips = new ObservableCollection<string>(dictionary?.Clips.Where(c => c.Bindings.Count > 0).Select(c => c.Name).Order() ?? Enumerable.Empty<string>());
            AnimationInfo = dictionary is null ? $"{name}: not a readable clip dictionary" : $"{Clips.Count} clips in {name}";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            AnimationInfo = $"{name}: {ex.Message}";
        }
    }

    private void PlayClip(string? name)
    {
        StopAnimation();
        if (name is null || _poser is null || _clipDictionary?.Clips.FirstOrDefault(c => c.Name == name) is not { } clip) return;
        _poser.Play(clip);
        float duration = MathF.Max(_poser.Duration, SetClipFace(clip));
        if (duration <= 0)
        {
            AnimationInfo = $"{name}: no track drives this skeleton";
            return;
        }
        AnimationInfo = $"{name}: {duration:F2} s on {_poser.SkinnedMeshes} meshes" + ClipFaceInfo;
        _playClock.Restart();
        _timer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(33), Avalonia.Threading.DispatcherPriority.Render, (_, _) =>
        {
            if (_poser is not { } poser) return;
            float time = (float)(_playClock.Elapsed.TotalSeconds % duration);
            DriveFace(time);
            poser.Apply(time);
            StepHair(poser);
            PoseChanged?.Invoke();
        });
        _timer.Start();
    }

    public async Task ShowByNameAsync(string ped, string? animation)
    {
        Search = ped;
        for (int k = 0; k < 600 && !Peds.Any(p => p.Name.Equals(ped, StringComparison.OrdinalIgnoreCase)); k++) await Task.Delay(100);
        SelectedPed = Peds.FirstOrDefault(p => p.Name.Equals(ped, StringComparison.OrdinalIgnoreCase));
        if (animation?.Split(':') is not [var dictionary, var clip]) return;
        AnimationSearch = dictionary;
        for (int k = 0; k < 1200 && !AnimationDictionaries.Contains(dictionary); k++) await Task.Delay(100);
        SelectedDictionary = dictionary;
        for (int k = 0; k < 600 && !Clips.Contains(clip); k++) await Task.Delay(100);
        for (int k = 0; k < 600 && (IsLoading || _poser is null); k++) await Task.Delay(100);
        SelectedClip = clip;
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void StopAnimation()
    {
        _timer?.Stop();
        _timer = null;
        SetClipFace(null);
        if (_poser is not null)
        {
            _poser.Rest();
            PoseChanged?.Invoke();
        }
    }

    partial void OnSearchChanged(string value) => _ = RefreshAsync(debounce: true);

    partial void OnFilterChanged(string value) => _ = RefreshAsync(debounce: false);

    partial void OnSelectedPedChanged(PedItem? value)
    {
        if (value is null) return;
        _base = value.Character;
        _changingOutfits = true;
        _outfitVariations = value.Character.WardrobeId != 0 && _wardrobes is { } w ? w.Outfits(value.Character.WardrobeId) : [];
        Outfits = new ObservableCollection<string>(_outfitVariations.Select((v, i) => $"Outfit {i + 1}"));
        HasOutfits = _outfitVariations.Count > 1;
        SelectedOutfit = -1;
        _changingOutfits = false;
        _ = ShowAsync(value.Character);
    }

    public void Activate()
    {
        if (!ReferenceEquals(_builtFrom, _index())) _ = RefreshAsync(debounce: false);
    }

    private async Task RefreshAsync(bool debounce)
    {
        _filterCts?.Cancel();
        var cts = _filterCts = new CancellationTokenSource();
        var index = _index();
        var search = Search.Trim();
        var filter = Filter;
        List<PedItem> items;
        try
        {
            if (debounce) await Task.Delay(180, cts.Token);
            if (!ReferenceEquals(_builtFrom, index))
            {
                var root = _gameRoot();
                (_all, _wardrobes) = await Task.Run(() =>
                {
                    try
                    {
                        var wardrobes = ModelWardrobes.Load(root, index, RageForge.Gta6.Index.GameIndexer.DefaultIndexDir);
                        return (PedLibrary.Build(index, wardrobes), wardrobes);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
                    {
                        return (PedLibrary.Build(index), (ModelWardrobes?)null);
                    }
                }, cts.Token);
                _builtFrom = index;
            }
            var all = _all;
            items = await Task.Run(() => all
                .Where(c => filter == "All" || (filter == "Animals") == (c.Kind == PedKind.Animal))
                .Where(c => search.Length == 0 || c.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                .Select(c => new PedItem(c)).ToList(), cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cts.IsCancellationRequested) return;
        Peds = new ObservableCollection<PedItem>(items);
        ListInfo = index.Count == 0 ? "Open a game folder and load its index first." : $"{items.Count:N0} characters";
    }

    private Task<FacePresets> Faces()
    {
        var index = _index();
        var root = _gameRoot();
        if (_faces is null || !ReferenceEquals(_facesFrom, index))
        {
            _facesFrom = index;
            _faces = Task.Run(() =>
            {
                try
                {
                    return FacePresets.Load(root, index, RageForge.Gta6.Index.GameIndexer.DefaultIndexDir);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    return FacePresets.Empty;
                }
            });
        }
        return _faces;
    }

    private Task<HairLinks?>? _hair;
    private object? _hairFrom;

    private Task<HairLinks?> Hair()
    {
        var index = _index();
        var root = _gameRoot();
        if (_hair is null || !ReferenceEquals(_hairFrom, index))
        {
            _hairFrom = index;
            _hair = Task.Run(() =>
            {
                try { return (HairLinks?)HairLinks.Load(root, index, RageForge.Gta6.Index.GameIndexer.DefaultIndexDir); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
            });
        }
        return _hair;
    }

    private Task<HairStrandTables?>? _strandTables;
    private object? _strandTablesFrom;

    private Task<HairStrandTables?> StrandTablesAsync()
    {
        var index = _index();
        var root = _gameRoot();
        if (_strandTables is null || !ReferenceEquals(_strandTablesFrom, index))
        {
            _strandTablesFrom = index;
            _strandTables = Task.Run(() =>
            {
                try { return (HairStrandTables?)HairStrandTables.Load(root, index); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
            });
        }
        return _strandTables;
    }

    private Task<HairAssetSets?>? _hairSets;
    private object? _hairSetsFrom;

    private Task<HairAssetSets?> HairSetsAsync()
    {
        var index = _index();
        var root = _gameRoot();
        if (_hairSets is null || !ReferenceEquals(_hairSetsFrom, index))
        {
            _hairSetsFrom = index;
            _hairSets = Task.Run(() =>
            {
                try { return (HairAssetSets?)HairAssetSets.Load(root, index, RageForge.Gta6.Index.GameIndexer.DefaultIndexDir); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
            });
        }
        return _hairSets;
    }

    private Task<PartSkins?>? _partSkins;
    private object? _partSkinsFrom;

    private Task<PartSkins?> PartSkinsAsync()
    {
        var index = _index();
        var root = _gameRoot();
        if (_partSkins is null || !ReferenceEquals(_partSkinsFrom, index))
        {
            _partSkinsFrom = index;
            _partSkins = Task.Run(() =>
            {
                try { return (PartSkins?)PartSkins.Load(root, index); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
            });
        }
        return _partSkins;
    }

    private Task<SkinMaterials?>? _skinMaterials;
    private object? _skinMaterialsFrom;

    private Task<SkinMaterials?> SkinMaterialsAsync()
    {
        var index = _index();
        var root = _gameRoot();
        if (_skinMaterials is null || !ReferenceEquals(_skinMaterialsFrom, index))
        {
            _skinMaterialsFrom = index;
            _skinMaterials = Task.Run(() =>
            {
                try { return (SkinMaterials?)SkinMaterials.Load(root, index); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
            });
        }
        return _skinMaterials;
    }

    private Task<PedDecorations?>? _decorations;
    private object? _decorationsFrom;

    private Task<PedDecorations?> DecorationsAsync()
    {
        var index = _index();
        var root = _gameRoot();
        if (_decorations is null || !ReferenceEquals(_decorationsFrom, index))
        {
            _decorationsFrom = index;
            _decorations = Task.Run(() =>
            {
                try { return (PedDecorations?)PedDecorations.Load(root, index); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
            });
        }
        return _decorations;
    }

    private Task<SkinOverlays?>? _overlays;
    private object? _overlaysFrom;

    private Task<SkinOverlays?> Overlays()
    {
        var index = _index();
        var root = _gameRoot();
        if (_overlays is null || !ReferenceEquals(_overlaysFrom, index))
        {
            _overlaysFrom = index;
            _overlays = Task.Run(() =>
            {
                try { return (SkinOverlays?)SkinOverlays.Load(root, index); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
            });
        }
        return _overlays;
    }

    private Task<PedStitches?>? _stitches;
    private object? _stitchesFrom;

    private Task<PedStitches?> Stitches()
    {
        var index = _index();
        var root = _gameRoot();
        if (_stitches is null || !ReferenceEquals(_stitchesFrom, index))
        {
            _stitchesFrom = index;
            _stitches = Task.Run(() =>
            {
                try { return PedStitches.Load(root, index, RageForge.Gta6.Index.GameIndexer.DefaultIndexDir); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
            });
        }
        return _stitches;
    }

    private Task<ClothingLibrary?>? _clothing;
    private object? _clothingFrom;

    private Task<ClothingLibrary?> Clothing()
    {
        var index = _index();
        var root = _gameRoot();
        if (_clothing is null || !ReferenceEquals(_clothingFrom, index))
        {
            _clothingFrom = index;
            _clothing = Task.Run(() =>
            {
                try { return (ClothingLibrary?)ClothingLibrary.Load(root, index); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return null; }
            });
        }
        return _clothing;
    }

    private Task<RageForge.Gta6.Peds.Wardrobe?>? _wardrobe;
    private object? _wardrobeFrom;

    private Task<RageForge.Gta6.Peds.Wardrobe?> Wardrobe()
    {
        var index = _index();
        var root = _gameRoot();
        if (_wardrobe is null || !ReferenceEquals(_wardrobeFrom, index))
        {
            _wardrobeFrom = index;
            _wardrobe = Task.Run(() =>
            {
                try
                {
                    return (RageForge.Gta6.Peds.Wardrobe?)RageForge.Gta6.Peds.Wardrobe.Load(index, root);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
                {
                    return null;
                }
            });
        }
        return _wardrobe;
    }

    private static async Task Timed(string what, Task task)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await task;
        MemoryLog.Event($"peds {what} {clock.Elapsed.TotalSeconds:F2}s");
    }

    private static async Task<T> Timed<T>(string what, Task<T> task)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = await task;
        MemoryLog.Event($"peds {what} {clock.Elapsed.TotalSeconds:F2}s");
        return result;
    }

    private async Task<AssembledPed> AssembleAsync(PedCharacter ped, TextureCatalog catalog, CancellationToken ct)
    {
        var root = _gameRoot();
        var facesTask = ped.Head is null ? Task.FromResult(FacePresets.Empty) : Faces();
        var wardrobeTask = Wardrobe();
        var clothingTask = Clothing();
        var hairTask = Hair();
        var skinTask = SkinMaterialsAsync();
        var decorationsTask = DecorationsAsync();
        var overlaysTask = Overlays();
        var stitchesTask = Stitches();
        var strandTablesTask = StrandTablesAsync();
        var hairSetsTask = HairSetsAsync();
        var partSkinsTask = PartSkinsAsync();
        var hairBodiesTask = HairBodiesAsync();
        await Timed("caches", Task.WhenAll(facesTask, wardrobeTask, clothingTask, hairTask, skinTask, decorationsTask, overlaysTask, stitchesTask,
            strandTablesTask, hairSetsTask, partSkinsTask, hairBodiesTask));
        ct.ThrowIfCancellationRequested();
        var hair = await hairTask;
        if (HairLighting is null && hair is not null)
            HairLighting = await Task.Run(() => HairLighting.Load(catalog), ct);
        var faces = await facesTask;
        var wardrobe = await wardrobeTask;
        var clothing = await clothingTask;
        var skin = await skinTask;
        var decorations = await decorationsTask;
        var overlays = await overlaysTask;
        var stitches = await stitchesTask;
        var strandTables = hair is null ? null : await strandTablesTask;
        var hairSets = hair is null ? null : await hairSetsTask;
        var partSkins = await partSkinsTask;
        var hairBodies = hair is null ? null : await hairBodiesTask;
        var hairContext = HairContext;
        ct.ThrowIfCancellationRequested();
        return await Timed("assemble", Task.Run(() => PedAssembler.Assemble(root, ped, catalog, faces, wardrobe, clothing, hair, skin, decorations, overlays, stitches, strandTables, hairSets, partSkins, bodies: hairBodies, hairContext: hairContext), ct));
    }

    private async Task ShowAsync(PedCharacter ped)
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        IsLoading = true;
        Info = $"Assembling {ped.Name}...";
        var total = System.Diagnostics.Stopwatch.StartNew();
        if (MemoryLog.Enabled) PedAssembler.Trace = MemoryLog.Event;
        _status($"Peds: assembling {ped.Name} ({ped.Pieces.Count} pieces)...");
        try
        {
            var catalog = await Timed("catalog", _catalog());
            var assembled = await AssembleAsync(ped, catalog, cts.Token);
            if (cts.IsCancellationRequested) return;
            _timer?.Stop();
            _timer = null;
            var bodies = await Timed("bodies", Bodies());
            var poser = await Timed("poser", Task.Run(() => Poser.Create(assembled.Meshes, [.. bodies.Select(b => Skeleton.Compose(assembled.Skeletons ?? [], b))])));
            if (cts.IsCancellationRequested) return;
            _poser = poser;
            Meshes = assembled.Meshes;
            _assembled = assembled;
            CanExport = true;
            _ = PrepareHairAsync(assembled, _poser);
            _ = BuildExpressionsAsync(assembled, [.. bodies.Select(b => Skeleton.Compose(assembled.Skeletons ?? [], b))]);
            _ = PrepareBodyAsync(ped);
            _ = ListDirtAsync();
            _ = FitHeelsAsync(assembled);
            if (SelectedClip is { } clip) PlayClip(clip);
            long verts = assembled.Meshes.Sum(m => (long)m.Positions.Count);
            Info = $"{ped.Name}    {ped.KindLabel}    {ped.Pieces.Count} pieces    {assembled.Meshes.Count} meshes ({assembled.Textured} textured)    {verts:N0} vertices"
                + (assembled.FaceSource is { } f && f != ped.Head?.Name ? $"    face borrowed from {f}" : string.Empty);
            _status($"Peds: {ped.Name}: {string.Join(", ", ped.Pieces.Select(p => p.Name))}");
            MemoryLog.Event($"peds total {ped.Name} {total.Elapsed.TotalSeconds:F2}s");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or UnauthorizedAccessException)
        {
            if (!cts.IsCancellationRequested) Info = $"{ped.Name}: {ex.Message}";
        }
        finally
        {
            if (!cts.IsCancellationRequested) IsLoading = false;
        }
    }

    public string? ExportName => _assembled?.Character.Name;

    public async Task ExportAsync(string folder, RageForge.Gta5.Models.Gta5ModelExport what)
    {
        if (_assembled is not { } ped) return;
        StopAnimation();
        var root = _gameRoot();
        try
        {
            var bodies = await Bodies();
            var progress = new Progress<string>(_status);
            var result = await Task.Run(() => RageForge.Gta6.Export.Gta6ModelExporter.ExportPed(ped, root, bodies, folder, what, progress, CancellationToken.None));
            _status($"{ped.Character.Name}: {result.Files:N0} files exported to {folder}" + (result.Failed > 0 ? $", {result.Failed} failed" : string.Empty));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            _status($"Export failed: {ex.Message}");
        }
    }

    public string? ClipExportName => _clipDictionary?.Name ?? SelectedDictionary;

    public async Task ExportClipsAsync(string folder)
    {
        if (_clipDictionary is not { } clips) return;
        var root = _gameRoot();
        var index = _index();
        string target = Path.Combine(folder, RageForge.Gta5.Writers.GltfWriter.SafeName(ClipExportName ?? "clips"));
        AnimationInfo = $"Exporting {clips.Clips.Count} clips...";
        try
        {
            int written = await Task.Run(() => RageForge.Gta6.Export.Gta6AnimationExporter.WriteClips(root, index, clips, target, _ => { }));
            AnimationInfo = $"{written} of {clips.Clips.Count} clips exported";
            _status($"{written} of {clips.Clips.Count} clips of {ClipExportName} exported to {target}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            AnimationInfo = $"Export failed: {ex.Message}";
        }
    }

    public void Dispose()
    {
        _timer?.Stop();
        _animationCts?.Cancel();
        _animationCts?.Dispose();
        _filterCts?.Cancel();
        _filterCts?.Dispose();
        _loadCts?.Cancel();
        _loadCts?.Dispose();
    }
}
