/* RAGEFORGE - Main View Model Pages */

using CommunityToolkit.Mvvm.ComponentModel;

namespace RageForge.Gui.ViewModels;

public sealed partial class MainViewModel
{
    public const string JobsPage = "jobs";

    public JobsViewModel Jobs { get; private set; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExplorerMode), nameof(IsJobsPage))]
    private string? _page;

    public bool IsJobsPage
    {
        get => Page == JobsPage;
        set => SetPage(JobsPage, value);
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
    }

    partial void OnPageChanged(string? value)
    {
        if (value is null) return;
        IsWorldMode = false;
        IsPedsMode = false;
        if (value == JobsPage) _ = Jobs.LoadCommandsAsync();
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
        Jobs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(JobsViewModel.ActiveCount)) OnPropertyChanged(nameof(JobsBadge));
        };
    }

    public string JobsBadge => Jobs.ActiveCount > 0 ? $"Jobs ({Jobs.ActiveCount})" : "Jobs";

    private void DisposePages()
    {
        Jobs.Dispose();
    }
}
