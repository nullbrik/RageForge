/* RAGEFORGE - Peds View Model Body */

using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Peds;

namespace RageForge.Gui.ViewModels;

public sealed partial class BodyControlItem(BodyControl control, Action changed) : ObservableObject
{
    public string Name => Control.Name;
    public BodyControl Control { get; } = control;
    public double Minimum => Control.Minimum;

    [ObservableProperty] private double _value;

    partial void OnValueChanged(double value) => changed();
}

public sealed record BodyRigs(RigProgram? FemaleBody, RigProgram? FemaleGarment, RigProgram? MaleBody, RigProgram? MaleGarment, string? Xml, IReadOnlyList<BodyPreset> Presets, IReadOnlyDictionary<uint, PresetItem> Items);

public sealed partial class PedsViewModel
{
    private Task<BodyRigs?>? _bodyRigs;
    private object? _bodyRigsFrom;
    private bool _settingBody;
    private bool _female = true;

    [ObservableProperty] private ObservableCollection<BodyControlItem> _bodyControls = [];
    [ObservableProperty] private ObservableCollection<string> _bodyPresets = [];
    [ObservableProperty] private string? _selectedBodyPreset;
    [ObservableProperty] private bool _hasBodyShapes;
    [ObservableProperty] private string _bodyInfo = string.Empty;

    private Task<BodyRigs?> BodyRigsAsync()
    {
        var index = _index();
        var root = _gameRoot();
        if (_bodyRigs is null || !ReferenceEquals(_bodyRigsFrom, index))
        {
            _bodyRigsFrom = index;
            _bodyRigs = Task.Run(() =>
            {
                try
                {
                    var dict = BodyShapes.RigDictionary(root, index, RageForge.Gta6.Index.GameIndexer.DefaultIndexDir);
                    RigProgram? Rig(string path) => dict is not null && BodyShapes.DictionaryRig(dict, path) is { } b ? RigProgram.Parse(b) : null;
                    var xml = BodyShapes.BodyTypeXml(root, index);
                    return (BodyRigs?)new BodyRigs(Rig(BodyShapes.FemaleBodyRig), Rig(BodyShapes.FemaleGarmentRig), Rig(BodyShapes.MaleBodyRig), Rig(BodyShapes.MaleGarmentRig),
                        xml, xml is null ? [] : BodyShapes.Presets(xml), BodyShapes.PresetItems(root, index));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
                {
                    return null;
                }
            });
        }
        return _bodyRigs;
    }

    private async Task PrepareBodyAsync(PedCharacter ped)
    {
        HasBodyShapes = false;
        if (ped.Kind == PedKind.Animal || await BodyRigsAsync() is not { } rigs || (rigs.FemaleBody is null && rigs.MaleBody is null)) return;
        _female = !ped.Body.StartsWith('m');
        _settingBody = true;
        BodyControls = new ObservableCollection<BodyControlItem>(BodyShapes.Controls.Select(c => new BodyControlItem(c, ApplyBody)));
        BodyPresets = new ObservableCollection<string>(rigs.Presets.Select(p => p.Label));
        SelectedBodyPreset = null;
        string source = "neutral";
        var tagged = ped.WardrobeId != 0 && _wardrobes is { } wi ? BodyShapes.PresetItemKeys.SelectMany(k => wi.VariationTags(ped.WardrobeId, k)).Distinct().ToList() : [];
        var items = tagged.Where(i => rigs.Items.TryGetValue(i, out var it) && BodyShapes.SetsBody(it)).ToList();
        SetFaceRigFloats(BodyShapes.RigFloats(rigs.Items, tagged));
        if (items.Count > 0 && BodyShapes.FromItems(rigs.Items, items) is { } fromItems)
        {
            SetBody(fromItems);
            source = $"wardrobe preset items {string.Join(", ", items.Select(i => i.ToString("x8")))}";
        }
        else if (ped.WardrobeId != 0 && _wardrobes is { } w && rigs.Xml is { } xml)
            foreach (uint tag in w.VariationTags(ped.WardrobeId, BodyShapes.ProfileTag))
                if (BodyShapes.ForProfile(xml, tag) is { } preset)
                {
                    SetBody(preset);
                    SelectedBodyPreset = preset.Label;
                    source = $"wardrobe preset {preset.Label}";
                    break;
                }
        _settingBody = false;
        HasBodyShapes = true;
        BodyInfo = $"{rigs.Presets.Count} presets, {source}";
        ApplyBody();
    }

    private void SetBody(BodyPreset preset)
    {
        foreach (var c in BodyControls)
            c.Value = preset.Controls.FirstOrDefault(x => x.Control == c.Name) is { Control: not null } v ? v.Value : 0;
    }

    partial void OnSelectedBodyPresetChanged(string? value)
    {
        if (_settingBody || value is null || _bodyRigs is not { IsCompleted: true } task || task.Result is not { } rigs) return;
        if (rigs.Presets.FirstOrDefault(p => p.Label == value) is not { } preset) return;
        _settingBody = true;
        SetBody(preset);
        _settingBody = false;
        ApplyBody();
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ResetBody()
    {
        _settingBody = true;
        foreach (var c in BodyControls) c.Value = 0;
        SelectedBodyPreset = null;
        _settingBody = false;
        ApplyBody();
    }

    private void ApplyBody()
    {
        if (_settingBody || _poser is not { } poser || _bodyRigs is not { IsCompleted: true } task || task.Result is not { } rigs) return;
        var programs = new[] { _female ? rigs.FemaleBody : rigs.MaleBody, _female ? rigs.FemaleGarment : rigs.MaleGarment }.OfType<RigProgram>().ToList();
        var inputs = BodyShapes.Inputs(BodyControls.Select(c => (c.Name, (float)c.Value)));
        poser.Shape(BodyShapes.Shape(poser.Rig, programs, inputs));
        if (_timer is null) poser.Apply(-1);
        PoseChanged?.Invoke();
    }
}
