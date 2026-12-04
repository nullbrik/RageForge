/* RAGEFORGE - Command Palette View Model */

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RageForge.Gta6.Index;
using RageForge.Gui.Sources;

namespace RageForge.Gui.ViewModels;

public sealed record PaletteHit(string Label, string Detail, string Kind, string Glyph, Action Run);

public sealed partial class PaletteViewModel : ViewModelBase
{
    private const int MaxModels = 40;
    private const int MaxPlaces = 10;

    private readonly MainViewModel _main;
    private CancellationTokenSource? _cts;

    public PaletteViewModel(MainViewModel main)
    {
        _main = main;
    }

    public ObservableCollection<PaletteHit> Hits { get; } = [];

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private int _selectedIndex = -1;
    [ObservableProperty] private string _hint = string.Empty;

    public event Action? Opened;

    public void Toggle()
    {
        if (IsOpen)
        {
            Close();
            return;
        }
        Query = string.Empty;
        IsOpen = true;
        if (_main.IsNativeWorld) _main.Library.Activate();
        Refresh();
        Opened?.Invoke();
    }

    public void Close()
    {
        IsOpen = false;
        _cts?.Cancel();
    }

    public void Move(int by)
    {
        if (Hits.Count == 0) return;
        SelectedIndex = Math.Clamp(SelectedIndex + by, 0, Hits.Count - 1);
    }

    public void Choose(PaletteHit? hit = null)
    {
        hit ??= SelectedIndex >= 0 && SelectedIndex < Hits.Count ? Hits[SelectedIndex] : null;
        if (hit is null) return;
        Close();
        hit.Run();
    }

    partial void OnQueryChanged(string value) => Refresh();

    private IEnumerable<PaletteHit> Pages()
    {
        yield return new PaletteHit("Explorer", "Archives and files", "page", "", () => _main.ShowPage("explorer"));
        if (_main.HasWorld) yield return new PaletteHit("World", "The map in 3D", "page", "", () => _main.ShowPage("world"));
        if (_main.IsNativeWorld)
        {
            yield return new PaletteHit("Peds", "Characters and animals", "page", "", () => _main.ShowPage("peds"));
            foreach (var (page, label, detail, glyph) in _main.NativePages)
                yield return new PaletteHit(label, detail, "page", glyph, () => _main.ShowPage(page));
        }
        yield return new PaletteHit("Jobs", "Long tasks with progress", "page", "", () => _main.ShowPage(MainViewModel.JobsPage));
        yield return new PaletteHit("Status", "Index, caches and disk use", "page", "", () => _main.ShowPage(MainViewModel.StatusPage));
    }

    private IEnumerable<PaletteHit> Commands()
    {
        if (_main.HasIndexMenu)
        {
            yield return new PaletteHit("Load index", "Index menu", "command", "", () => _main.LoadIndexCommand.Execute(null));
            yield return new PaletteHit("Build / update index", "Index menu", "command", "", () => _main.BuildIndexCommand.Execute(null));
            yield return new PaletteHit("Cutscenes", "Search by name or cast, play a clip, export", "command", "", _main.RequestCutscenes);
            yield return new PaletteHit("Build the texture users index", "For Used by on the Textures page", "command", "", () =>
            {
                if (_main.BuildTextureUsers() is not null) _main.ShowPage(MainViewModel.JobsPage);
            });
        }
        yield return new PaletteHit(_main.IsDark ? "Light theme" : "Dark theme", "View menu", "command", _main.ThemeGlyph, () => _main.ToggleThemeCommand.Execute(null));
    }

    private void Refresh()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        var cts = _cts = new CancellationTokenSource();
        string q = Query.Trim();
        var hits = new List<PaletteHit>();
        hits.AddRange(Pages().Concat(Commands()).Where(h => q.Length == 0 || h.Label.Contains(q, StringComparison.OrdinalIgnoreCase)));
        var library = _main.IsNativeWorld ? _main.Library : null;
        if (q.Length == 0 && library is not null)
        {
            foreach (var id in library.Favourites.Take(8))
                if (library.Find(id) is { } t) hits.Add(ModelHit(t, "favourite"));
            foreach (var id in library.Recents.Take(8))
                if (library.Find(id) is { } t) hits.Add(ModelHit(t, "recent"));
        }
        Apply(hits, q.Length == 0 ? "Pages, commands, favourites and recent models. Type to search every model and place." : string.Empty);
        if (q.Length < 2 || library is null) return;
        var places = _main.Source is Gta6Source g ? g.All : [];
        _ = Task.Run(() =>
        {
            var found = new List<PaletteHit>();
            int n = 0;
            foreach (var t in library.All)
            {
                if (cts.IsCancellationRequested) return found;
                if (LibraryViewModel.IsCopy(t.Name)) continue;
                if (!t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) && !t.Title.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(ModelHit(t, "model"));
                if (++n >= MaxModels) break;
            }
            n = 0;
            foreach (var e in places)
            {
                if (cts.IsCancellationRequested) return found;
                if (e.Tag is not ("it" or "mp") || !e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                var entry = e;
                found.Add(new PaletteHit(e.Name, e.Tag == "it" ? "Interior" : "Map placement", "place", "", () => _main.OpenInWorld(Models.RowItem.ForEntry(entry))));
                if (++n >= MaxPlaces) break;
            }
            return found;
        }, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || t.IsCanceled || t.IsFaulted) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (cts.IsCancellationRequested) return;
                Apply([.. hits, .. t.Result], hits.Count + t.Result.Count == 0 ? "No matches." : string.Empty);
            });
        }, TaskScheduler.Default);
    }

    private PaletteHit ModelHit(LibraryTile t, string kind) =>
        new($"{t.Title}", $"{t.Name}  ·  {Categorizer.Label(t.Entry.Category)}", kind, kind == "favourite" ? "" : kind == "recent" ? "" : "",
            () => _main.Open(Models.RowItem.ForEntry(t.Entry)));

    private void Apply(List<PaletteHit> hits, string hint)
    {
        Hits.Clear();
        foreach (var h in hits) Hits.Add(h);
        SelectedIndex = Hits.Count > 0 ? 0 : -1;
        Hint = hint;
    }
}
