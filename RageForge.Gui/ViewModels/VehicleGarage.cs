/* RAGEFORGE - Vehicle Garage */

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Gta6.Model;
using RageForge.Gta6.Vehicles;
using RageForge.Gta6.World;
using RageForge.Gui.Controls;

namespace RageForge.Gui.ViewModels;

public sealed record GarageChoice(string Label, object? Value)
{
    public override string ToString() => Label;
}

public sealed partial class LiverySlot : ObservableObject
{
    private readonly VehicleGarage _owner;

    public LiverySlot(VehicleGarage owner, uint slot, string label, IReadOnlyList<GarageChoice> options, GarageChoice? selected)
    {
        _owner = owner;
        Slot = slot;
        Label = label;
        Options = options;
        _selected = selected;
    }

    public uint Slot { get; }

    public string Label { get; }

    public IReadOnlyList<GarageChoice> Options { get; }

    [ObservableProperty]
    private GarageChoice? _selected;

    partial void OnSelectedChanged(GarageChoice? value)
    {
        if (value?.Value is int option) _owner.SetLiveryOption(Slot, option);
    }
}

public sealed partial class VehicleGarage : ObservableObject
{
    public ObservableCollection<GarageChoice> Finishes { get; } = [];
    public ObservableCollection<GarageChoice> Colours { get; } = [];
    public ObservableCollection<GarageChoice> Liveries { get; } = [];
    public ObservableCollection<GarageChoice> Plates { get; } = [];
    public ObservableCollection<GarageChoice> Builds { get; } = [];
    public ObservableCollection<GarageChoice> Configurations { get; } = [];
    public ObservableCollection<LiverySlot> LiverySlots { get; } = [];

    public Func<Task<string>>? Horn { get; set; }

    public Func<bool, Task<string>>? Siren { get; set; }

    [ObservableProperty]
    private GarageChoice? _selectedConfiguration;

    [ObservableProperty]
    private bool _sirenOn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSoundStatus))]
    private string? _soundStatus;

    public bool HasSoundStatus => !string.IsNullOrEmpty(SoundStatus);

    public bool HasLiverySlots => LiverySlots.Count > 0;

    public bool HasConfigurations => Configurations.Count > 1;

    public Action? Reload { get; set; }

    public bool Filled { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSheet))]
    private string? _sheet;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible))]
    private bool _isVehicle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible))]
    private bool _isWeapon;

    [ObservableProperty]
    private bool _isOpen = true;

    [ObservableProperty]
    private GarageChoice? _selectedFinish;

    [ObservableProperty]
    private GarageChoice? _selectedColour;

    [ObservableProperty]
    private double _wear;

    [ObservableProperty]
    private bool _wearFromConfiguration = true;

    [ObservableProperty]
    private double _primerAmount;

    public static double? StartWear { get; set; }

    public static double? StartPrimer { get; set; }

    public static int? StartConfiguration { get; set; }

    public VehicleGarage()
    {
        if (StartWear is { } wear)
        {
            _wear = Math.Clamp(wear, 0, 1);
            _wearFromConfiguration = false;
        }
        if (StartPrimer is { } primer) _primerAmount = Math.Clamp(primer, 0, 1);
        if (StartConfiguration is { } configuration) _configuration = Math.Max(configuration, 0);
    }

    [ObservableProperty]
    private GarageChoice? _selectedLivery;

    [ObservableProperty]
    private GarageChoice? _selectedPlate;

    [ObservableProperty]
    private GarageChoice? _selectedBuild;

    [ObservableProperty]
    private PaintOverride? _paintOverride;

    [ObservableProperty]
    private int _configuration;

    [ObservableProperty]
    private string? _plateText;

    public Dictionary<uint, int> LiveryOptions { get; } = [];

    partial void OnConfigurationChanged(int value)
    {
        if (!_filling) Reload?.Invoke();
    }

    partial void OnSelectedConfigurationChanged(GarageChoice? value)
    {
        if (value?.Value is int c && c != Configuration) Configuration = c;
    }

    [RelayCommand]
    private async Task PlayHorn()
    {
        if (Horn is not { } horn) return;
        SoundStatus = "Loading the horn...";
        SoundStatus = await horn();
    }

    partial void OnSirenOnChanged(bool value)
    {
        UpdatePaint();
        _ = SwitchSiren(value);
    }

    private async Task SwitchSiren(bool on)
    {
        if (Siren is not { } siren) return;
        if (on) SoundStatus = "Loading the siren...";
        SoundStatus = await siren(on);
    }

    public void Close()
    {
        if (SirenOn) SirenOn = false;
    }

    partial void OnPlateTextChanged(string? value)
    {
        if (!_filling) Reload?.Invoke();
    }

    public void SetLiveryOption(uint slot, int option)
    {
        LiveryOptions[slot] = option;
        if (!_filling) Reload?.Invoke();
    }

    public bool HasSheet => !string.IsNullOrEmpty(Sheet);

    public bool IsVisible => IsVehicle || IsWeapon;

    public object? Livery => SelectedLivery?.Value;

    public object? Plate => SelectedPlate?.Value;

    public object? Build => SelectedBuild?.Value;

    private bool _filling;

    public void Fill(bool vehicle, string sheet, IEnumerable<GarageChoice> finishes, IEnumerable<GarageChoice> colours, IEnumerable<GarageChoice> liveries, IEnumerable<GarageChoice> plates, IEnumerable<GarageChoice> builds, IEnumerable<GarageChoice>? configurations = null)
    {
        _filling = true;
        IsVehicle = vehicle;
        IsWeapon = !vehicle;
        Sheet = sheet;
        foreach (var (target, items) in new[] { (Finishes, finishes), (Colours, colours), (Liveries, liveries), (Plates, plates), (Builds, builds), (Configurations, configurations ?? []) })
        {
            target.Clear();
            foreach (var item in items) target.Add(item);
        }
        SelectedFinish = Finishes.Count > 0 ? Finishes[0] : null;
        SelectedColour = Colours.Count > 0 ? Colours[0] : null;
        SelectedLivery = Liveries.Count > 0 ? Liveries[0] : null;
        SelectedPlate = Plates.Count > 0 ? Plates[0] : null;
        SelectedBuild = Builds.Count > 0 ? Builds[0] : null;
        SelectedConfiguration = Configurations.FirstOrDefault(c => c.Value is int n && n == Configuration);
        OnPropertyChanged(nameof(HasConfigurations));
        Filled = true;
        _filling = false;
        UpdatePaint();
    }

    private void UpdatePaint()
    {
        uint? colour = SelectedColour?.Value as uint?;
        var finish = SelectedFinish?.Value as PaintFinish;
        PaintOverride = colour is null && finish is null && Wear <= 0 && !SirenOn && WearFromConfiguration && PrimerAmount <= 0 ? null
            : new PaintOverride(colour, finish, (float)Wear, SirenOn) { ConfigWear = WearFromConfiguration, Primer = (float)PrimerAmount };
    }

    partial void OnSelectedFinishChanged(GarageChoice? value) => UpdatePaint();

    partial void OnSelectedColourChanged(GarageChoice? value) => UpdatePaint();

    partial void OnWearChanged(double value) => UpdatePaint();

    partial void OnWearFromConfigurationChanged(bool value) => UpdatePaint();

    partial void OnPrimerAmountChanged(double value) => UpdatePaint();

    partial void OnSelectedLiveryChanged(GarageChoice? value)
    {
        bool outer = _filling;
        _filling = true;
        LiveryOptions.Clear();
        LiverySlots.Clear();
        if (value?.Value is VehicleLivery livery)
            foreach (var (slot, count) in VehicleLiveries.Slots(livery).Where(s => s.Options > 1))
            {
                var options = new List<GarageChoice>();
                int first = -1;
                for (int o = 0; o < count; o++)
                {
                    var placed = livery.Stickers.Where(s => s.Slot == slot && s.Option == o).ToList();
                    int drawn = placed.Count(s => s.Sticker is { Texture: not 0 } && s.Layout is not null);
                    if (drawn > 0 && first < 0) first = o;
                    string label = drawn == 0 ? $"{o + 1}  empty" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{o + 1}  {drawn} sticker{(drawn == 1 ? "" : "s")}  {placed[0].Probability:0.#}%");
                    options.Add(new GarageChoice(label, o));
                }
                first = Math.Max(first, 0);
                LiveryOptions[slot] = first;
                LiverySlots.Add(new LiverySlot(this, slot, MetaJson.Hex(slot), options, options[first]));
            }
        OnPropertyChanged(nameof(HasLiverySlots));
        _filling = outer;
        if (!outer) Reload?.Invoke();
    }

    partial void OnSelectedPlateChanged(GarageChoice? value)
    {
        if (!_filling) Reload?.Invoke();
    }

    partial void OnSelectedBuildChanged(GarageChoice? value)
    {
        if (!_filling) Reload?.Invoke();
    }
}
