/* RAGEFORGE - Game List View Model */

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Gui.Models;

namespace RageForge.Gui.ViewModels;

public sealed partial class GameListViewModel : ViewModelBase
{
    private const int MaxShown = 5000;

    private readonly Func<IReadOnlyList<RowItem>> _items;
    private readonly string _pending;
    private readonly Action<string> _status;
    private readonly Action<RowItem>? _open;
    private readonly Func<RowItem, bool>? _canExport;
    private readonly Action<RowItem>? _export;
    private IReadOnlyList<RowItem> _all = [];

    public GameListViewModel(string placeholder, string pending, Func<IReadOnlyList<RowItem>> items, Action<string> status,
        Action<RowItem>? open = null, Func<RowItem, bool>? canExport = null, Action<RowItem>? export = null)
    {
        _open = open;
        _canExport = canExport;
        _export = export;
        Placeholder = placeholder;
        _pending = pending;
        _items = items;
        _status = status;
        Filters = ["All"];
    }

    public string Placeholder { get; }

    public bool CanExport => _export is not null && _all.Count > 0 && _canExport?.Invoke(_all[0]) == true;

    public ObservableCollection<string> Filters { get; }

    [ObservableProperty] private ObservableCollection<RowItem> _rows = [];
    [ObservableProperty] private RowItem? _selected;
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private string _filter = "All";
    [ObservableProperty] private string _listInfo = string.Empty;
    [ObservableProperty] private string _info = string.Empty;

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
        OnPropertyChanged(nameof(CanExport));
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
    private void LoadSelected()
    {
        if (Selected is null)
        {
            _status("Select an item first.");
            return;
        }
        if (_open is not null)
            _open(Selected);
        else
            _status(_pending);
    }

    [RelayCommand]
    private void ExportSelected()
    {
        if (Selected is null)
        {
            _status("Select an item first.");
            return;
        }
        if (_canExport?.Invoke(Selected) != true)
        {
            _status($"{Selected.Name} cannot be exported.");
            return;
        }
        _export?.Invoke(Selected);
    }
}
