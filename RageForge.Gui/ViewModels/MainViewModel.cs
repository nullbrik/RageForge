/* RAGEFORGE - Main View Model */

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gui.Models;
using RageForge.Gui.Sources;

namespace RageForge.Gui.ViewModels;

public sealed partial class MainViewModel : ViewModelBase, IBrowserHost, IDisposable
{
    private const int MaxRows = 50000;

    private static readonly string ThemePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RageForge", "theme.txt");

    private readonly Stack<TreeNode> _back = new();
    private readonly Stack<TreeNode> _forward = new();
    private CancellationTokenSource? _rowsCts;
    private bool _navigating;
    private bool _silentSearch;

    public MainViewModel(IGameSource source)
    {
        Source = source;
        Roots = new ObservableCollection<TreeNode>(source.Roots);
        var gta6 = source as Gta6Source;
        World = new WorldViewModel(
            () => FolderPath,
            () => gta6?.All ?? [],
            () => gta6?.ModelEntries() ?? ModelLookup.Build([]),
            () => gta6?.GetCatalogAsync() ?? Task.FromResult(new TextureCatalog()),
            s => Status = s);
        Peds = new PedsViewModel(
            () => FolderPath,
            () => gta6?.All ?? [],
            () => gta6?.GetCatalogAsync() ?? Task.FromResult(new TextureCatalog()),
            s => Status = s);
        GameWorld = new GameListViewModel(
            "Search places (ymap name)",
            "Double-click a map placement (ymap), or select it and press Load selected, to walk it in 3D.",
            () => Source.WorldItems,
            s => Status = s,
            Source.Kind is GameKind.Gta5 or GameKind.Rdr2 ? (row, progress, ct) => Source.LoadWorldAsync(row, progress, ct) : null,
            Source switch
            {
                Gta5Source gta5 => async (dlc, progress, ct) => new MapStreamer(new Gta5StreamedWorld(await gta5.WorldAsync(progress, ct, dlc))),
                Rdr2Source rdr2 => async (_, progress, ct) => new MapStreamer(await rdr2.StreamedWorldAsync(progress, ct)),
                _ => null,
            },
            Source is Rdr2Source ? Rdr2Source.CenterOf : Gta5Source.CenterOf);
        if (source is Gta5Source gta5Source)
            GameWorld.HourChanged += hour => gta5Source.Hour = hour;
        if (source is Rdr2Source rdr2Source)
            GameWorld.HourChanged += hour => rdr2Source.Hour = hour;
        World.PropertyChanged += OnLoadingChanged;
        Peds.PropertyChanged += OnLoadingChanged;
        GameWorld.PropertyChanged += OnLoadingChanged;
        try
        {
            _isDark = File.Exists(ThemePath) && File.ReadAllText(ThemePath).Trim() == "dark";
        }
        catch (IOException)
        {
        }
        ApplyTheme(_isDark);
        source.Attach(this);
        InitializePages();
    }

    public IGameSource Source { get; }

    private Gta6Source? Gta6 => Source as Gta6Source;

    public ObservableCollection<TreeNode> Roots { get; }

    public WorldViewModel World { get; }

    public PedsViewModel Peds { get; }

    public GameListViewModel GameWorld { get; }

    public bool IsAnyLoading => IsBusy || World.IsLoading || Peds.IsLoading || GameWorld.IsLoading;

    private void OnLoadingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorldViewModel.IsLoading))
            OnPropertyChanged(nameof(IsAnyLoading));
    }


    public bool IsNativeWorld => Gta6 is not null;

    public string FolderPath => Source.FolderPath;

    public string WindowTitle => $"RageForge - {Source.Title}";

    public bool HasWorld => Source.HasWorld;

    public bool HasIndexMenu => Gta6 is not null;

    public bool CanExport => Source.CanExport;

    public bool CanOpenFiles => Source.Kind is GameKind.Gta5 or GameKind.Rdr2;

    public async Task OpenFilesAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        if (!Source.CanOpenFiles)
        {
            Status = Source.Kind is GameKind.Gta5 or GameKind.Rdr2 ? "Wait for the archives to finish loading." : "Opening loose files is only available for GTA V and RDR2.";
            return;
        }
        try
        {
            var row = await Source.OpenFilesAsync(paths);
            Status = paths.Count == 1 ? $"Opened {Path.GetFileName(paths[0])}" : $"Opened {paths.Count} files";
            if (row is not null)
                Open(row);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = $"Cannot open: {ex.Message}";
        }
    }

    public async Task ExportAsync(IReadOnlyList<RowItem> rows, string outDir)
    {
        if (!CanExport || rows.Count == 0) return;
        IsBusy = true;
        try
        {
            await Source.ExportAsync(rows, outDir, new Progress<string>(s => Status = s), CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = $"Export failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExplorerMode))]
    private bool _isWorldMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExplorerMode))]
    private bool _isPedsMode;

    public bool IsExplorerMode
    {
        get => !IsWorldMode && !IsPedsMode && Page is null;
        set
        {
            if (!value)
            {
                OnPropertyChanged(nameof(IsExplorerMode));
                return;
            }
            IsWorldMode = false;
            IsPedsMode = false;
            Page = null;
        }
    }

    partial void OnIsWorldModeChanged(bool value)
    {
        if (value && !HasWorld)
        {
            IsWorldMode = false;
            return;
        }
        if (!value) return;
        IsPedsMode = false;
        Page = null;
        if (!IsNativeWorld)
            GameWorld.Activate();
    }

    partial void OnIsPedsModeChanged(bool value)
    {
        if (!value) return;
        if (!IsNativeWorld)
        {
            IsPedsMode = false;
            return;
        }
        IsWorldMode = false;
        Page = null;
        Peds.Activate();
    }

    public void StreamFrom(string ymap, float cameraRadius)
    {
        if (IsNativeWorld) return;
        IsWorldMode = true;
        GameWorld.Search = ymap;
        GameWorld.Selected = GameWorld.Rows.FirstOrDefault(r => r.Name.Equals(ymap, StringComparison.OrdinalIgnoreCase)) ?? GameWorld.Rows.FirstOrDefault();
        if (cameraRadius > 0) GameWorld.StreamCameraRadius = cameraRadius;
        GameWorld.StreamMapCommand.Execute(null);
    }

    public void OpenWorldByName(string name)
    {
        if (!IsNativeWorld) return;
        if (name == "*")
        {
            IsWorldMode = true;
            World.LoadWorldCommand.Execute(null);
            return;
        }
        var hit = Gta6?.FindPlace(name);
        if (hit is null)
        {
            Status = $"'{name}' is not an indexed place.";
            return;
        }
        IsWorldMode = true;
        _ = World.LoadAsync(hit);
    }

    public void OpenInWorld(RowItem? row)
    {
        if (!IsNativeWorld || row?.Entry is not { Tag: "it" or "mp" } e)
        {
            Status = "Open in World works on interiors and map placements.";
            return;
        }
        IsWorldMode = true;
        _ = World.LoadAsync(e);
    }

    public event Action<PreviewViewModel>? ViewerRequested;

    public event Action<RowItem>? ModelExportRequested;

    public void RequestModelExport(RowItem? row)
    {
        if (row is not null && Source.CanExportModel(row))
            ModelExportRequested?.Invoke(row);
    }

    private Task<RageForge.Gta6.Anim.Cutscenes>? _cutscenes;
    private IReadOnlyList<RageForge.Gta6.Index.IndexEntry>? _cutscenesSource;

    private Gta6Source? WorldDataSource()
    {
        if (Gta6 is { HasIndex: true } gta6) return gta6;
        Status = "Load or build the index first (Index menu).";
        return null;
    }

    private async Task RunExportAsync(string label, Func<IProgress<string>, string> work)
    {
        IsBusy = true;
        try
        {
            bool finished = false;
            Status = $"{label}...";
            var result = await Jobs.RunAsync(label, (job, _) => work(new Progress<string>(s =>
            {
                job.Report(s);
                if (!finished) Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!finished) Status = s; });
            })));
            finished = true;
            Status = result ?? $"{label} cancelled.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            Status = $"{label} failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExportHeightMapAsync(string path)
    {
        if (WorldDataSource() is not { } gta6) return;
        var all = gta6.All;
        string root = gta6.FolderPath;
        await RunExportAsync("Height map export", _ =>
        {
            if (RageForge.Gta6.World.HeightMap.Load(all, root) is not { } map) return "No world height map found in common.rpf.";
            File.WriteAllBytes(path, RageForge.Gta6.Export.Gta6WorldExporter.HeightMapPng(map));
            return $"{RageForge.Gta6.Export.Gta6WorldExporter.Describe(map)} -> {path}";
        });
    }

    public async Task ExportRoadsAsync(string path)
    {
        if (WorldDataSource() is not { } gta6) return;
        var all = gta6.All;
        string root = gta6.FolderPath;
        await RunExportAsync("Road network export", _ =>
        {
            if (RageForge.Gta6.World.RoadNetwork.Load(all, root) is not { } roads) return "No road network found.";
            var (glb, segments) = RageForge.Gta6.Export.Gta6WorldExporter.RoadsGlb(roads);
            File.WriteAllBytes(path, glb);
            return $"{roads.Nodes.Count:N0} nodes, {roads.Links.Count:N0} links, {segments:N0} road segments -> {path}";
        });
    }

    private Task<RageForge.Gta6.Anim.Cutscenes> Cutscenes(Gta6Source gta6)
    {
        var all = gta6.All;
        if (_cutscenes is null || !ReferenceEquals(_cutscenesSource, all))
        {
            string root = gta6.FolderPath;
            _cutscenesSource = all;
            _cutscenes = Task.Run(() => RageForge.Gta6.Anim.Cutscenes.Load(root, all, RageForge.Gta6.Index.GameIndexer.DefaultIndexDir));
        }
        return _cutscenes;
    }

    public async Task<IReadOnlyList<string>> CutsceneNamesAsync()
    {
        if (WorldDataSource() is not { } gta6) return [];
        try
        {
            Status = "Listing cutscenes...";
            var names = (await Cutscenes(gta6)).Scenes.ToList();
            Status = $"{names.Count:N0} cutscenes";
            return names;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            _cutscenes = null;
            Status = $"Cannot list the cutscenes: {ex.Message}";
            return [];
        }
    }

    public async Task ExportCutsceneAsync(string name, string folder)
    {
        if (WorldDataSource() is not { } gta6) return;
        var catalog = await Cutscenes(gta6);
        var all = gta6.All;
        string root = gta6.FolderPath;
        await RunExportAsync($"Cutscene {name}", progress =>
        {
            var result = RageForge.Gta6.Export.Gta6AnimationExporter.Cutscene(root, all, catalog, name, folder, progress.Report);
            return result is null
                ? $"{name}: no readable clip dictionary."
                : $"{result.Name}: {result.Written} of {result.Clips} clips written to {folder}, {result.Unresolved} windows without animation, {result.Peds} peds and {result.Props} props in the scene files";
        });
    }

    public async Task ExportConvertedAsync(IReadOnlyList<RowItem> rows, string outDir)
    {
        if (!CanExport || rows.Count == 0) return;
        IsBusy = true;
        try
        {
            var result = await Source.ExportConvertedAsync(rows, outDir, new Progress<string>(s => Status = s), CancellationToken.None);
            Status = $"{result.Files:N0} files exported to {outDir}" + (result.Failed > 0 ? $", {result.Failed} failed" : string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or NotSupportedException)
        {
            Status = $"Export failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExportAreaAsync(string path)
    {
        if (GameWorld.ExportCenter is not { } center)
        {
            Status = "Load a map or stream the whole map first, then move the camera to the area to export.";
            return;
        }
        IsBusy = true;
        try
        {
            var result = await Source.ExportAreaAsync(center, GameListViewModel.ExportRadius, path, new Progress<string>(s => Status = s), CancellationToken.None);
            if (result.Failed > 0) Status += $" ({result.Failed:N0} models not found)";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or NotSupportedException)
        {
            Status = $"Export failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExportModelAsync(RowItem row, string folder, RageForge.Gta5.Models.Gta5ModelExport what)
    {
        IsBusy = true;
        try
        {
            var progress = new Progress<string>(s => Status = s);
            var result = await Source.ExportModelAsync(row, folder, what, progress, CancellationToken.None);
            Status = $"{row.Name}: {result.Files:N0} files exported to {folder}" + (result.Failed > 0 ? $", {result.Failed} failed" : string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Status = $"Export failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [ObservableProperty] private string _status = "Ready.";
    [ObservableProperty] private string _itemsText = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyLoading))]
    private bool _isBusy;
    [ObservableProperty] private TreeNode? _currentNode;
    [ObservableProperty] private TreeNode? _selectedTreeNode;
    [ObservableProperty] private ObservableCollection<RowItem> _rows = [];
    [ObservableProperty] private RowItem? _selectedRow;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _sortColumn = "Name";
    [ObservableProperty] private bool _sortDescending;
    [ObservableProperty] private bool _isDark;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    private bool _canGoBack;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ForwardCommand))]
    private bool _canGoForward;

    public string LocationText => CurrentNode?.Path ?? string.Empty;

    public string NameHeader => Header("Name");
    public string TypeHeader => Header("Type");
    public string SizeHeader => Header("Size");
    public string LocationHeader => Header("Location");

    private string Header(string column) =>
        SortColumn == column ? $"{column}  {(SortDescending ? "▾" : "▴")}" : column;

    partial void OnSortColumnChanged(string value) => NotifyHeaders();

    partial void OnSortDescendingChanged(bool value) => NotifyHeaders();

    private void NotifyHeaders()
    {
        OnPropertyChanged(nameof(NameHeader));
        OnPropertyChanged(nameof(TypeHeader));
        OnPropertyChanged(nameof(SizeHeader));
        OnPropertyChanged(nameof(LocationHeader));
    }

    public bool HasIndex => Source.HasIndex;

    partial void OnCurrentNodeChanged(TreeNode? value) => OnPropertyChanged(nameof(LocationText));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(UpdateTip))]
    private Update.UpdateInfo? _update;

    public bool HasUpdate => Update is not null;

    public string UpdateTip => Update is { } u
        ? $"RageForge {u.Tag} is available (you have v{RageForge.Gui.Update.Updater.CurrentVersion}). " + (RageForge.Gui.Update.Updater.CanInstall(u) ? "Click to download it and restart." : "Click to open the release page.")
        : string.Empty;

    public async Task CheckForUpdateAsync()
    {
        try
        {
            Update = await RageForge.Gui.Update.Updater.CheckAsync();
        }
        catch (Exception)
        {
            Update = null;
        }
    }

    private bool _updating;

    [RelayCommand]
    private async Task OpenUpdatePageAsync()
    {
        if (Update is not { } u || _updating) return;
        if (RageForge.Gui.Update.Updater.CanInstall(u))
        {
            _updating = true;
            try
            {
                var progress = new Progress<double>(f => Status = $"Downloading RageForge {u.Tag}... {f:P0}");
                Status = $"Downloading RageForge {u.Tag}...";
                await RageForge.Gui.Update.Updater.InstallAsync(u, progress);
                Status = $"RageForge {u.Tag} downloaded, restarting...";
                if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
                    desktop.Shutdown();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
                or System.Net.Http.HttpRequestException or TaskCanceledException or System.ComponentModel.Win32Exception)
            {
                Status = $"Automatic update failed ({ex.Message}), opening the release page.";
            }
            finally
            {
                _updating = false;
            }
        }
        try
        {
            RageForge.Gui.Update.Updater.OpenReleasePage(u);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Status = $"Cannot open the release page: {ex.Message}";
        }
    }

    public string ThemeGlyph => IsDark ? "" : "";

    public string ThemeTip => IsDark ? "Switch to light theme" : "Switch to dark theme";

    [RelayCommand]
    private void ToggleTheme() => IsDark = !IsDark;

    partial void OnIsDarkChanged(bool value)
    {
        ApplyTheme(value);
        OnPropertyChanged(nameof(ThemeGlyph));
        OnPropertyChanged(nameof(ThemeTip));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ThemePath)!);
            File.WriteAllText(ThemePath, value ? "dark" : "light");
        }
        catch (IOException)
        {
        }
    }

    private static void ApplyTheme(bool dark)
    {
        if (Avalonia.Application.Current is { } app)
            app.RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
    }

    public async Task OpenGameFolderAsync(string folder)
    {
        try
        {
            GameFolders.Set(Source.Kind, folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("save settings", ex);
        }
        await Source.OpenFolderAsync(folder);
        OnPropertyChanged(nameof(FolderPath));
    }

    public Task InitializeAsync() => Source.OpenFolderAsync(Source.FolderPath);

    [RelayCommand]
    private Task LoadIndexAsync() => Gta6?.LoadIndexAsync() ?? Task.CompletedTask;

    [RelayCommand]
    private Task BuildIndexAsync() => Gta6?.BuildIndexAsync() ?? Task.CompletedTask;

    [RelayCommand]
    private void CancelIndex() => Gta6?.CancelIndex();

    void IBrowserHost.ResetHistory()
    {
        _back.Clear();
        _forward.Clear();
        UpdateHistory();
    }

    void IBrowserHost.SourceDataChanged()
    {
        if (!Roots.SequenceEqual(Source.Roots))
        {
            Roots.Clear();
            foreach (var root in Source.Roots)
                Roots.Add(root);
        }
        OnPropertyChanged(nameof(HasIndex));
        World.Refresh();
    }

    public void RefreshRows() => Refresh();

    partial void OnSelectedTreeNodeChanged(TreeNode? value)
    {
        if (!_navigating && value is not null && value != CurrentNode)
            Navigate(value);
        if (value is not null && Source.OnTreeNodeSelected(value) is { } message)
            Status = message;
    }

    public void Navigate(TreeNode node, bool record = true)
    {
        if (record && CurrentNode is { } cur && cur != node)
        {
            _back.Push(cur);
            _forward.Clear();
        }
        _navigating = true;
        try
        {
            CurrentNode = node;
            for (var p = node.Parent; p is not null; p = p.Parent)
                p.IsExpanded = true;
            SelectedTreeNode = node.Kind == NodeKind.Search ? null : node;
        }
        finally
        {
            _navigating = false;
        }
        UpdateHistory();
        _silentSearch = true;
        if (node.Kind != NodeKind.Search)
            SearchText = string.Empty;
        _silentSearch = false;
        Refresh();
    }

    private void UpdateHistory()
    {
        CanGoBack = _back.Count > 0;
        CanGoForward = _forward.Count > 0;
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back()
    {
        if (_back.Count == 0 || CurrentNode is null) return;
        _forward.Push(CurrentNode);
        Navigate(_back.Pop(), record: false);
    }

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Forward()
    {
        if (_forward.Count == 0 || CurrentNode is null) return;
        _back.Push(CurrentNode);
        Navigate(_forward.Pop(), record: false);
    }

    [RelayCommand]
    private void Up()
    {
        if (CurrentNode?.Parent is { } p)
            Navigate(p);
    }

    [RelayCommand]
    private void GlobalSearch()
    {
        var q = SearchText.Trim();
        if (q.Length == 0) return;
        if (Source.CannotSearchReason is { } reason)
        {
            Status = reason;
            return;
        }
        Navigate(new TreeNode { Kind = NodeKind.Search, Name = $"Search \"{q}\"", Query = q });
    }

    [RelayCommand]
    private void SortBy(string column)
    {
        if (SortColumn == column)
            SortDescending = !SortDescending;
        else
        {
            SortColumn = column;
            SortDescending = false;
        }
        Refresh();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_silentSearch && CurrentNode?.Kind != NodeKind.Search)
            _ = RefreshRowsAsync(debounce: true);
    }

    [RelayCommand]
    private void Refresh() => _ = RefreshRowsAsync(debounce: false);

    private async Task RefreshRowsAsync(bool debounce)
    {
        _rowsCts?.Cancel();
        var cts = _rowsCts = new CancellationTokenSource();
        var node = CurrentNode;
        if (node is null) return;
        var filter = node.Kind == NodeKind.Search ? string.Empty : SearchText.Trim();
        var column = SortColumn;
        bool desc = SortDescending;
        var folders = node.Children.ToList();

        List<RowItem> rows;
        int total;
        try
        {
            if (debounce)
                await Task.Delay(180, cts.Token);
            (rows, total) = await Task.Run(() => Source.BuildRows(node, folders, filter, column, desc, MaxRows, cts.Token), cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cts.IsCancellationRequested || node != CurrentNode) return;

        Rows = new ObservableCollection<RowItem>(rows);
        ItemsText = total > rows.Count ? $"{total:N0} items ({rows.Count:N0} shown, refine with search)" : $"{total:N0} items";
        if (Source.EmptyNodeHint(node) is { } hint)
            Status = hint;
    }

    public void Open(RowItem? row)
    {
        if (row is null) return;
        if (row.Folder is { } f)
        {
            Navigate(f);
            return;
        }
        if (Source.Open(row) is not { } vm) return;
        if (row.Entry is { } opened) Library.NoteOpened(opened);
        ViewerRequested?.Invoke(vm);
        _ = vm.LoadAsync();
    }

    public void OpenByName(string name)
    {
        if (Gta6 is null)
        {
            _ = OpenBySearchAsync(name);
            return;
        }
        if (Gta6.FindByName(name) is not { } hit)
        {
            Status = $"'{name}' is not in the index.";
            return;
        }
        Open(RowItem.ForEntry(hit));
    }

    private async Task OpenBySearchAsync(string name)
    {
        var node = new TreeNode { Kind = NodeKind.Search, Name = $"Search \"{name}\"", Query = name };
        for (int attempt = 0; attempt < 120; attempt++)
        {
            var (rows, _) = await Task.Run(() => Source.BuildRows(node, [], string.Empty, SortColumn, false, MaxRows, CancellationToken.None));
            var hit = rows.FirstOrDefault(r => r.Folder is null && Path.GetFileNameWithoutExtension(r.Name).Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? rows.FirstOrDefault(r => r.Folder is null && r.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
            if (hit is not null)
            {
                Open(hit);
                return;
            }
            await Task.Delay(1000);
        }
        Status = $"'{name}' was not found.";
    }

    public void ShowProperties(RowItem? row)
    {
        if (row is not null && Source.Properties(row) is { } vm)
            ViewerRequested?.Invoke(vm);
    }

    public string PathOf(RowItem row) => Source.PathOf(row);

    public void Dispose()
    {
        DisposePages();
        World.Dispose();
        Peds.Dispose();
        _rowsCts?.Cancel();
        _rowsCts?.Dispose();
        Source.Dispose();
    }
}
