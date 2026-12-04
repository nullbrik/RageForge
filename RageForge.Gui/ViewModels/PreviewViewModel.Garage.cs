/* RAGEFORGE - Preview Garage */

namespace RageForge.Gui.ViewModels;

public sealed partial class PreviewViewModel
{
    public VehicleGarage? Garage { get; init; }

    public bool HasGarage => Garage is not null;

    public void ReloadModel()
    {
        if (_disposed || !IsModel) return;
        _ = LoadAsync();
    }
}
