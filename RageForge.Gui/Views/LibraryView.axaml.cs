/* RAGEFORGE - Library View */

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Views;

public sealed partial class LibraryView : UserControl
{
    private Border? _selectedTile;
    private LibraryViewModel? _watched;

    private readonly RageForge.Gui.Controls.ViewportPair _pair;

    public LibraryView()
    {
        InitializeComponent();
        _pair = new RageForge.Gui.Controls.ViewportPair(DetailGl, DetailD3D12, DetailLookMenu, () => Vm?.Preview?.Scene is not null && !DetailD3D12.SupportsScenes);
        RowList.SizeChanged += (_, _) => UpdateColumns();
        DataContextChanged += (_, _) =>
        {
            if (_watched is not null) _watched.PropertyChanged -= OnVmChanged;
            _watched = Vm;
            if (_watched is not null) _watched.PropertyChanged += OnVmChanged;
            UpdateColumns();
        };
        RowList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (TileAt(e.Source) is not { } border || Vm is not { } vm) return;
            if (e.Source is Visual v && v.FindAncestorOfType<ToggleButton>(includeSelf: true) is not null) return;
            Select(border);
            vm.Selected = border.Tag as LibraryTile;
            if (e.ClickCount == 2 && border.Tag is LibraryTile tile)
                vm.OpenCommand.Execute(tile);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Vm is { IsDetail: true } detail)
            {
                detail.CloseDetailCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter && Vm?.Selected is { } t && Vm.IsDetail == false)
            {
                Vm.OpenCommand.Execute(t);
                e.Handled = true;
            }
        };
    }

    private LibraryViewModel? Vm => DataContext as LibraryViewModel;

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.Preview)) _pair.Apply();
        if (e.PropertyName == nameof(LibraryViewModel.Columns)) UpdateColumns();
    }

    private static Border? TileAt(object? source)
    {
        for (var v = source as Visual; v is not null; v = v.GetVisualParent())
            if (v is Border b && b.Classes.Contains("tile")) return b;
        return null;
    }

    private void Select(Border border)
    {
        _selectedTile?.Classes.Remove("selected");
        _selectedTile = border;
        border.Classes.Add("selected");
    }

    private void UpdateColumns()
    {
        if (Vm is not { } vm) return;
        double width = RowList.Bounds.Width - 30;
        if (width <= 0) return;
        vm.Columns = LibraryViewModel.TilesPerRow;
        vm.TileSize = Math.Max(48, Math.Floor(width / LibraryViewModel.TilesPerRow) - 8);
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }
}
