/* RAGEFORGE - Map 2D View */

using Avalonia.Controls;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Views;

public sealed partial class MapView : UserControl
{
    public MapView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Surface.Model = DataContext as MapViewModel;
    }
}
