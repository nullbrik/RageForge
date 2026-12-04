/* RAGEFORGE - Peds View Model Dirt */

using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using RageForge.Gta6.Peds;

namespace RageForge.Gui.ViewModels;

public sealed partial class PedsViewModel
{
    private Task<List<DirtPreset>>? _dirt;
    private object? _dirtFrom;

    [ObservableProperty] private ObservableCollection<DirtPreset> _dirtPresets = [];
    [ObservableProperty] private DirtPreset? _selectedDirtPreset;
    [ObservableProperty] private bool _hasDirtPresets;
    [ObservableProperty] private string _dirtInfo = "Dirt and blood presets are listed, not applied.";

    partial void OnSelectedDirtPresetChanged(DirtPreset? value) =>
        DirtInfo = value is null ? "Dirt and blood presets are listed, not applied." : $"{value.Name}: {value.Summary}";

    private async Task ListDirtAsync()
    {
        var index = _index();
        var root = _gameRoot();
        if (_dirt is null || !ReferenceEquals(_dirtFrom, index))
        {
            _dirtFrom = index;
            _dirt = Task.Run(() =>
            {
                try { return RageForge.Gta6.Peds.DirtPresets.Xml(root, index) is { } xml ? RageForge.Gta6.Peds.DirtPresets.Parse(xml) : []; }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { return new List<DirtPreset>(); }
            });
        }
        var list = await _dirt;
        if (DirtPresets.Count != list.Count) DirtPresets = new ObservableCollection<DirtPreset>(list.OrderBy(p => p.IsBlood ? 0 : 1).ThenBy(p => p.Name, StringComparer.Ordinal));
        HasDirtPresets = DirtPresets.Count > 0;
    }
}
