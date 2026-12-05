/* RAGEFORGE - Command Palette View */

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Views;

public sealed partial class PaletteView : UserControl
{
    private PaletteViewModel? _watched;

    public PaletteView()
    {
        InitializeComponent();
        Backdrop.PointerPressed += (_, _) => Vm?.Close();
        QueryBox.KeyDown += OnKey;
        HitList.KeyDown += OnKey;
        HitList.Tapped += (_, _) => Vm?.Choose();
        DataContextChanged += (_, _) =>
        {
            if (_watched is not null) _watched.Opened -= FocusQuery;
            _watched = Vm;
            if (_watched is not null) _watched.Opened += FocusQuery;
        };
    }

    private PaletteViewModel? Vm => DataContext as PaletteViewModel;

    private void FocusQuery() => Dispatcher.UIThread.Post(() =>
    {
        QueryBox.Focus();
        QueryBox.SelectAll();
    }, DispatcherPriority.Input);

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        switch (e.Key)
        {
            case Key.Escape:
                vm.Close();
                break;
            case Key.Down:
                vm.Move(1);
                HitList.ScrollIntoView(vm.SelectedIndex);
                break;
            case Key.Up:
                vm.Move(-1);
                HitList.ScrollIntoView(vm.SelectedIndex);
                break;
            case Key.Enter:
                vm.Choose();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
