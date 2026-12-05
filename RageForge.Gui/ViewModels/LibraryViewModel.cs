/* RAGEFORGE - Library View Model */

using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Gta6.Index;

namespace RageForge.Gui.ViewModels;

public sealed partial class LibraryTile : ObservableObject
{
    private readonly LibraryViewModel _owner;
    private bool _requested;
    private Bitmap? _thumbnail;

    public LibraryTile(LibraryViewModel owner, IndexEntry entry)
    {
        _owner = owner;
        Entry = entry;
        Title = LibraryViewModel.DisplayName(entry.Name);
    }

    public IndexEntry Entry { get; }

    public string Id => LibraryThumbnails.Key(Entry);

    public string Title { get; }

    public string Name => Entry.Name;

    public string CategoryLabel => Categorizer.Label(Entry.Category);

    public string SizeText => StatusViewModel.Human((long)Entry.Size);

    internal bool IsWanted => _owner.IsShown(this);

    public Bitmap? Thumbnail
    {
        get
        {
            if (!_requested)
            {
                _requested = true;
                _owner.RequestThumbnail(this);
            }
            return _thumbnail;
        }
    }

    public bool HasThumbnail => _thumbnail is not null;

    [ObservableProperty] private bool _thumbnailFailed;

    public bool IsFavourite
    {
        get => _owner.IsFavourite(this);
        set => _owner.SetFavourite(this, value);
    }

    public string Glyph => ThumbnailFailed ? "" : "";

    partial void OnThumbnailFailedChanged(bool value) => OnPropertyChanged(nameof(Glyph));

    internal void SetThumbnail(Bitmap bitmap)
    {
        _thumbnail = bitmap;
        OnPropertyChanged(nameof(Thumbnail));
        OnPropertyChanged(nameof(HasThumbnail));
    }

    internal void NotifyFavourite() => OnPropertyChanged(nameof(IsFavourite));
}

public sealed record LibraryRow(IReadOnlyList<LibraryTile> Tiles);

public sealed record LibraryShelf(string Key, string Label, int Count, string Glyph)
{
    public string CountText => Count < 0 ? string.Empty : Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
}

public sealed class LibraryState
{
    public List<string> Favourites { get; set; } = [];
    public List<string> Recents { get; set; } = [];
}

public sealed partial class LibraryViewModel : ViewModelBase, IDisposable
{
    public const string FavouritesShelf = "favourites";
    public const string RecentShelf = "recent";
    public const string AllShelf = "all";
    private const int MaxRecents = 60;

    private static readonly string[] VariantSuffixes = ["_lod", "_slod", "batchlod", "_batch_lod", "_batch_slod", "_mid", "_lo"];
    private static readonly string[] NamePrefixes = ["prop_am_", "prop_", "p_", "veg_", "int_", "w_", "wpn_"];

    private readonly MainViewModel _main;
    private readonly string _statePath;
    private readonly LibraryState _state;
    private volatile HashSet<LibraryTile> _shown = [];
    private IReadOnlyList<IndexEntry>? _builtFrom;
    private List<LibraryTile> _all = [];
    private Dictionary<string, LibraryTile> _byId = [];
    private List<LibraryTile> _filtered = [];
    private CancellationTokenSource? _filterCts;

    public LibraryViewModel(MainViewModel main)
    {
        _main = main;
        string key = main.Source.Kind.ToString().ToLowerInvariant();
        _statePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RageForge", $"library_{key}.json");
        _state = LoadState(_statePath);
        Thumbnails = new LibraryThumbnails(key, () => main.FolderPath,
            () => main.Source is Sources.Gta6Source g ? g.GetCatalogAsync() : Task.FromResult(new RageForge.Gta6.Model.TextureCatalog()));
    }

    public LibraryThumbnails Thumbnails { get; }

    public ObservableCollection<LibraryShelf> Shelves { get; } = [];

    public ObservableCollection<LibraryRow> Rows { get; } = [];

    [ObservableProperty] private LibraryShelf? _selectedShelf;
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private bool _hideCopies = true;
    public const int TilesPerRow = 5;

    [ObservableProperty] private int _columns = TilesPerRow;
    [ObservableProperty] private double _tileSize = 150;
    [ObservableProperty] private string _info = string.Empty;
    [ObservableProperty] private string _heading = "Library";
    [ObservableProperty] private LibraryTile? _selected;

    public IReadOnlyList<string> Favourites => _state.Favourites;

    public IReadOnlyList<string> Recents => _state.Recents;

    public IReadOnlyList<LibraryTile> All => _all;

    public LibraryTile? Find(string id) => _byId.GetValueOrDefault(id);

    public static string DisplayName(string name)
    {
        string n = name.ToLowerInvariant();
        foreach (var s in new[] { "_hi", "_mid", "_lo" })
            if (n.EndsWith(s, StringComparison.Ordinal)) n = n[..^s.Length];
        foreach (var p in NamePrefixes)
            if (n.StartsWith(p, StringComparison.Ordinal) && n.Length > p.Length)
            {
                n = n[p.Length..];
                break;
            }
        n = n.Replace('_', ' ').Trim();
        return n.Length == 0 ? name : char.ToUpperInvariant(n[0]) + n[1..];
    }

    public static bool IsCopy(string name)
    {
        var n = name.AsSpan().TrimEnd("0123456789");
        foreach (var s in VariantSuffixes)
            if (n.EndsWith(s, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public void Activate()
    {
        if (_main.Source is not Sources.Gta6Source gta6) return;
        var index = gta6.All;
        if (ReferenceEquals(index, _builtFrom) && _all.Count > 0) return;
        _builtFrom = index;
        _ = BuildAsync(index);
    }

    private async Task BuildAsync(IReadOnlyList<IndexEntry> index)
    {
        Info = index.Count == 0 ? "Load or build the index first (Index menu)." : "Listing models...";
        var entries = await Task.Run(() => index.Where(e => Categorizer.IsModel(e.Category) && e.Tag is "dr" or "ft")
            .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.MaxBy(e => e.Size)!)
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList());
        _all = [.. entries.Select(e => new LibraryTile(this, e))];
        _byId = _all.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var previous = SelectedShelf?.Key;
        Shelves.Clear();
        Shelves.Add(new LibraryShelf(FavouritesShelf, "Favourites", _state.Favourites.Count(_byId.ContainsKey), ""));
        Shelves.Add(new LibraryShelf(RecentShelf, "Recent", _state.Recents.Count(_byId.ContainsKey), ""));
        Shelves.Add(new LibraryShelf(AllShelf, "All models", _all.Count, ""));
        foreach (var g in _all.GroupBy(t => t.Entry.Category).OrderBy(g => g.Key))
            Shelves.Add(new LibraryShelf(g.Key.ToString(), Categorizer.Label(g.Key), g.Count(), ""));
        Shelves.Add(new LibraryShelf(MainViewModel.MapPage, "Map 2D", -1, "\uE826"));
        Shelves.Add(new LibraryShelf(MainViewModel.TexturesPage, "Textures", -1, "\uEB9F"));
        SelectedShelf = Shelves.FirstOrDefault(s => s.Key == previous) ?? Shelves.FirstOrDefault(s => s.Key == (_state.Favourites.Count > 0 ? FavouritesShelf : AllShelf));
        Refilter();
    }

    private void RefreshShelfCounts()
    {
        for (int i = 0; i < Shelves.Count; i++)
        {
            var s = Shelves[i];
            int count = s.Key switch
            {
                FavouritesShelf => _state.Favourites.Count(_byId.ContainsKey),
                RecentShelf => _state.Recents.Count(_byId.ContainsKey),
                _ => s.Count,
            };
            if (count != s.Count)
            {
                bool selected = SelectedShelf == s;
                Shelves[i] = s with { Count = count };
                if (selected) SelectedShelf = Shelves[i];
            }
        }
    }

    partial void OnSelectedShelfChanged(LibraryShelf? value)
    {
        if (value is null) return;
        if (value.Count < 0)
        {
            _main.Page = value.Key;
            return;
        }
        Refilter();
    }

    partial void OnSearchChanged(string value) => Refilter(debounce: true);

    partial void OnHideCopiesChanged(bool value) => Refilter();

    partial void OnColumnsChanged(int value) => Regroup();

    private void Refilter(bool debounce = false) => _ = RefilterAsync(debounce);

    private async Task RefilterAsync(bool debounce)
    {
        _filterCts?.Cancel();
        var cts = _filterCts = new CancellationTokenSource();
        var shelf = SelectedShelf;
        string q = Search.Trim();
        bool hide = HideCopies;
        string[] favourites = [.. _state.Favourites], recents = [.. _state.Recents];
        try
        {
            if (debounce) await Task.Delay(180, cts.Token);
            var result = await Task.Run(() =>
            {
                IEnumerable<LibraryTile> items = shelf?.Key switch
                {
                    FavouritesShelf => favourites.Select(Find).OfType<LibraryTile>(),
                    RecentShelf => recents.Select(Find).OfType<LibraryTile>(),
                    null or AllShelf => _all,
                    var key => Enum.TryParse<AssetCategory>(key, out var c) ? _all.Where(t => t.Entry.Category == c) : _all,
                };
                if (q.Length > 0 && shelf?.Key is not (FavouritesShelf or RecentShelf))
                    items = _all;
                if (q.Length > 0)
                    items = items.Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Title.Contains(q, StringComparison.OrdinalIgnoreCase));
                if (hide && shelf?.Key is not (FavouritesShelf or RecentShelf))
                    items = items.Where(t => !IsCopy(t.Name));
                return items.ToList();
            }, cts.Token);
            if (cts.IsCancellationRequested) return;
            _filtered = result;
            Heading = q.Length > 0 ? $"Search \"{q}\"" : shelf?.Label ?? "Library";
            Info = $"{_filtered.Count:N0} models";
            Regroup();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Regroup()
    {
        int n = Math.Max(1, Columns);
        Rows.Clear();
        for (int i = 0; i < _filtered.Count; i += n)
            Rows.Add(new LibraryRow(_filtered.GetRange(i, Math.Min(n, _filtered.Count - i))));
        _shown = [.. _filtered];
    }

    internal bool IsShown(LibraryTile tile) => _shown.Contains(tile);

    internal void RequestThumbnail(LibraryTile tile) => Thumbnails.Request(tile);

    internal bool IsFavourite(LibraryTile tile) => _state.Favourites.Contains(tile.Id);

    internal void SetFavourite(LibraryTile tile, bool on)
    {
        _state.Favourites.Remove(tile.Id);
        if (on) _state.Favourites.Insert(0, tile.Id);
        SaveState();
        tile.NotifyFavourite();
        RefreshShelfCounts();
        if (SelectedShelf?.Key == FavouritesShelf) Refilter();
    }

    public void ToggleFavourite(string id)
    {
        if (Find(id) is { } t) SetFavourite(t, !IsFavourite(t));
    }

    public void NoteOpened(IndexEntry entry)
    {
        if (!Categorizer.IsModel(entry.Category)) return;
        string id = LibraryThumbnails.Key(entry);
        _state.Recents.Remove(id);
        _state.Recents.Insert(0, id);
        if (_state.Recents.Count > MaxRecents) _state.Recents.RemoveRange(MaxRecents, _state.Recents.Count - MaxRecents);
        SaveState();
        RefreshShelfCounts();
        if (SelectedShelf?.Key == RecentShelf) Refilter();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetail))]
    private LibraryTile? _detail;

    [ObservableProperty] private PreviewViewModel? _preview;

    public bool IsDetail => Detail is not null;

    public ObservableCollection<LibraryFact> Facts { get; } = [];

    public ObservableCollection<string> DetailTextures { get; } = [];

    [RelayCommand]
    private void Open(LibraryTile? tile)
    {
        tile ??= Selected;
        if (tile is null) return;
        if (_main.Source.Open(Models.RowItem.ForEntry(tile.Entry)) is not { } preview) return;
        NoteOpened(tile.Entry);
        CloseDetail();
        Selected = tile;
        Detail = tile;
        Preview = preview;
        preview.PropertyChanged += OnPreviewChanged;
        RefreshFacts();
        _ = preview.LoadAsync();
    }

    [RelayCommand]
    private void OpenWindow(LibraryTile? tile)
    {
        tile ??= Detail ?? Selected;
        if (tile is not null) _main.Open(Models.RowItem.ForEntry(tile.Entry));
    }

    [RelayCommand]
    private void CloseDetail()
    {
        if (Preview is { } old)
        {
            old.PropertyChanged -= OnPreviewChanged;
            old.Dispose();
        }
        Preview = null;
        Detail = null;
        Facts.Clear();
        DetailTextures.Clear();
    }

    private void OnPreviewChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PreviewViewModel.Meshes) or nameof(PreviewViewModel.Info)) RefreshFacts();
    }

    private void RefreshFacts()
    {
        Facts.Clear();
        DetailTextures.Clear();
        if (Detail is not { } tile) return;
        var e = tile.Entry;
        Facts.Add(new LibraryFact("Name", e.Name));
        Facts.Add(new LibraryFact("Category", tile.CategoryLabel));
        Facts.Add(new LibraryFact("Archive", e.Archive));
        Facts.Add(new LibraryFact("Offset", $"0x{e.Offset:X}"));
        Facts.Add(new LibraryFact("Size", tile.SizeText));
        if (Preview?.Meshes is { Count: > 0 } meshes)
        {
            long vertices = 0, triangles = 0;
            int textured = 0;
            var textures = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in meshes)
            {
                vertices += m.Positions.Count;
                triangles += m.Indices.Count / 3;
                if (m.Texture is not null) textured++;
                if (m.TextureName is { Length: > 0 } name) textures.Add(name);
                else if (m.TextureHash is { } hash) textures.Add($"0x{hash:x16}");
            }
            Facts.Add(new LibraryFact("Meshes", $"{meshes.Count:N0} ({textured:N0} textured)"));
            Facts.Add(new LibraryFact("Vertices", vertices.ToString("N0")));
            Facts.Add(new LibraryFact("Triangles", triangles.ToString("N0")));
            foreach (var t in textures) DetailTextures.Add(t);
        }
        else if (Preview is { } p)
            Facts.Add(new LibraryFact("Status", p.Info));
    }

    [RelayCommand]
    private void Favourite(LibraryTile? tile)
    {
        if (tile is not null) SetFavourite(tile, !IsFavourite(tile));
    }

    [RelayCommand]
    private void Export(LibraryTile? tile)
    {
        tile ??= Detail ?? Selected;
        if (tile is not null) _main.RequestModelExport(Models.RowItem.ForEntry(tile.Entry));
    }

    [RelayCommand]
    private void ClearThumbnails()
    {
        Thumbnails.Clear();
        Info = "Thumbnail cache cleared; tiles render again when shown.";
    }

    private static LibraryState LoadState(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<LibraryState>(File.ReadAllText(path)) is { } s) return s;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new LibraryState();
    }

    private void SaveState()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
            File.WriteAllText(_statePath, JsonSerializer.Serialize(_state));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        _filterCts?.Cancel();
        _filterCts?.Dispose();
        Thumbnails.Dispose();
    }
}

public sealed record LibraryFact(string Label, string Value);
