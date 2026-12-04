/* RAGEFORGE - Vehicle Garage */

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RageForge.Gta6.Model;
using RageForge.Gui.Controls;

namespace RageForge.Gui.ViewModels;

public sealed record GarageChoice(string Label, object? Value)
{
    public override string ToString() => Label;
}

public sealed partial class VehicleGarage : ObservableObject
{
    public ObservableCollection<GarageChoice> Finishes { get; } = [];
    public ObservableCollection<GarageChoice> Colours { get; } = [];
    public ObservableCollection<GarageChoice> Liveries { get; } = [];
    public ObservableCollection<GarageChoice> Plates { get; } = [];
    public ObservableCollection<GarageChoice> Builds { get; } = [];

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

    public void Fill(bool vehicle, string sheet, IEnumerable<GarageChoice> finishes, IEnumerable<GarageChoice> colours, IEnumerable<GarageChoice> liveries, IEnumerable<GarageChoice> plates, IEnumerable<GarageChoice> builds)
    {
        _filling = true;
        IsVehicle = vehicle;
        IsWeapon = !vehicle;
        Sheet = sheet;
        foreach (var (target, items) in new[] { (Finishes, finishes), (Colours, colours), (Liveries, liveries), (Plates, plates), (Builds, builds) })
        {
            target.Clear();
            foreach (var item in items) target.Add(item);
        }
        SelectedFinish = Finishes.Count > 0 ? Finishes[0] : null;
        SelectedColour = Colours.Count > 0 ? Colours[0] : null;
        SelectedLivery = Liveries.Count > 0 ? Liveries[0] : null;
        SelectedPlate = Plates.Count > 0 ? Plates[0] : null;
        SelectedBuild = Builds.Count > 0 ? Builds[0] : null;
        Filled = true;
        _filling = false;
        UpdatePaint();
    }

    private void UpdatePaint()
    {
        uint? colour = SelectedColour?.Value as uint?;
        var finish = SelectedFinish?.Value as PaintFinish;
        PaintOverride = colour is null && finish is null && Wear <= 0 ? null : new PaintOverride(colour, finish, (float)Wear);
    }

    partial void OnSelectedFinishChanged(GarageChoice? value) => UpdatePaint();

    partial void OnSelectedColourChanged(GarageChoice? value) => UpdatePaint();

    partial void OnWearChanged(double value) => UpdatePaint();

    partial void OnSelectedLiveryChanged(GarageChoice? value)
    {
        if (!_filling) Reload?.Invoke();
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
