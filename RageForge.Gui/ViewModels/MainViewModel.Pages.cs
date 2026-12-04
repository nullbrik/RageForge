/* RAGEFORGE - Main View Model Pages */

using CommunityToolkit.Mvvm.ComponentModel;

namespace RageForge.Gui.ViewModels;

public sealed partial class MainViewModel
{
    public const string JobsPage = "jobs";
    public const string StatusPage = "status";
    public const string LibraryPage = "library";
    public const string MapPage = "map";
    public const string TexturesPage = "textures";

    public JobsViewModel Jobs { get; private set; } = null!;

    public StatusViewModel StatusPageModel { get; private set; } = null!;

    public LibraryViewModel Library { get; private set; } = null!;

    public PaletteViewModel Palette { get; private set; } = null!;

    public CharactersViewModel Characters { get; private set; } = null!;

    public MapViewModel Map { get; private set; } = null!;

    public TexturesViewModel Textures { get; private set; } = null!;

    public IReadOnlyList<(string Page, string Label, string Detail, string Glyph)> NativePages { get; } =
    [
        (LibraryPage, "Library", "Every model as thumbnails", "\uE8F1"),
        (MapPage, "Map 2D", "Top-down map with terrain, roads, junctions and placements", "\uE826"),
        (TexturesPage, "Textures", "Every texture of the texture stores, with Used by", "\uEB9F"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExplorerMode), nameof(IsJobsPage), nameof(IsStatusPage), nameof(IsLibraryPage), nameof(IsMapPage), nameof(IsTexturesPage))]
    private string? _page;

    public bool IsJobsPage
    {
        get => Page == JobsPage;
        set => SetPage(JobsPage, value);
    }

    public bool IsStatusPage
    {
        get => Page == StatusPage;
        set => SetPage(StatusPage, value);
    }

    public bool IsLibraryPage
    {
        get => Page == LibraryPage;
        set => SetPage(LibraryPage, value);
    }

    public bool IsTexturesPage
    {
        get => Page == TexturesPage;
        set => SetPage(TexturesPage, value);
    }

    public bool IsMapPage
    {
        get => Page == MapPage;
        set => SetPage(MapPage, value);
    }

    private void SetPage(string page, bool on)
    {
        if (on)
            Page = page;
        else if (Page == page)
            OnPropertyChanged(nameof(Page));
        NotifyPages();
    }

    private void NotifyPages()
    {
        OnPropertyChanged(nameof(IsJobsPage));
        OnPropertyChanged(nameof(IsStatusPage));
        OnPropertyChanged(nameof(IsLibraryPage));
        OnPropertyChanged(nameof(IsMapPage));
        OnPropertyChanged(nameof(IsTexturesPage));
    }

    partial void OnPageChanged(string? value)
    {
        if (value is null) return;
        IsWorldMode = false;
        IsPedsMode = false;
        if (value == JobsPage) _ = Jobs.LoadCommandsAsync();
        if (value == StatusPage) _ = StatusPageModel.RefreshAsync();
        if (value == LibraryPage) Library.Activate();
        if (value == MapPage) _ = Map.ActivateAsync();
        if (value == TexturesPage) _ = Textures.ActivateAsync();
    }

    public void ShowPage(string page)
    {
        switch (page)
        {
            case "explorer":
                IsExplorerMode = true;
                break;
            case "world":
                IsWorldMode = true;
                break;
            case "peds":
                IsPedsMode = true;
                break;
            default:
                Page = page;
                break;
        }
    }

    private void InitializePages()
    {
        Jobs = new JobsViewModel(() => FolderPath);
        StatusPageModel = new StatusViewModel(this);
        Library = new LibraryViewModel(this);
        Textures = new TexturesViewModel(this);
        Map = new MapViewModel(this);
        Palette = new PaletteViewModel(this);
        Characters = new CharactersViewModel(this);
        Jobs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(JobsViewModel.ActiveCount)) OnPropertyChanged(nameof(JobsBadge));
        };
    }

    public string JobsBadge => Jobs.ActiveCount > 0 ? $"Jobs ({Jobs.ActiveCount})" : "Jobs";

    public JobItem? BuildTextureUsers()
    {
        if (Gta6 is not { HasIndex: true } gta6)
        {
            Status = "Load or build the index first (Index menu).";
            return null;
        }
        var all = gta6.All;
        string root = gta6.FolderPath;
        return Jobs.Enqueue("Texture users index", (job, ct) =>
        {
            var users = RageForge.Gta6.Ttpf.TextureUsers.Build(root, all, (done, total) =>
            {
                ct.ThrowIfCancellationRequested();
                job.Report($"{done:N0}/{total:N0} models");
            });
            users.Save(RageForge.Gta6.Ttpf.TextureUsers.DefaultPath);
            return $"{users.Models.Count:N0} models, {users.Materials.Count:N0} materials -> {RageForge.Gta6.Ttpf.TextureUsers.DefaultPath}";
        });
    }

    private void DisposePages()
    {
        Library.Dispose();
        Jobs.Dispose();
    }
}
