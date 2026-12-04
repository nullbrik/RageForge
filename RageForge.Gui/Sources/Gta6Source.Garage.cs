/* RAGEFORGE - GTA VI Source Garage */

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Vehicles;
using RageForge.Gta6.Weapons;
using RageForge.Gta6.World;
using RageForge.Gui.Models;
using RageForge.Gui.ViewModels;

namespace RageForge.Gui.Sources;

public sealed partial class Gta6Source
{
    private VehicleLibrary? _library;
    private IReadOnlyList<IndexEntry>? _librarySource;
    private Dictionary<uint, IndexEntry>? _weaponParts;
    private RageForge.Gta6.Peds.ClothingLibrary? _weaponFinishes;

    private VehicleLibrary Library()
    {
        var data = Vehicles();
        var paint = Paint();
        lock (_modelEntriesGate)
        {
            if (_library is null || !ReferenceEquals(_librarySource, _all))
            {
                _library = new VehicleLibrary(_all, FolderPath, data, paint);
                _librarySource = _all;
                _weaponParts = null;
            }
            return _library;
        }
    }

    private PreviewViewModel OpenWithGarage(RowItem row)
    {
        var garage = row.Entry is { Category: AssetCategory.Vehicles or AssetCategory.Weapons } ? new VehicleGarage() : null;
        var vm = new PreviewViewModel(row, FolderPath, GetCatalogAsync, ModelEntries) { Attachments = (e, r, c, m) => Attachments(e, r, c, m, garage), Garage = garage };
        if (garage is not null) garage.Reload = vm.ReloadModel;
        return vm;
    }

    private static string ColourLabel(uint stored) => string.Create(CultureInfo.InvariantCulture, $"#{stored & 0xff:x2}{(stored >> 8) & 0xff:x2}{(stored >> 16) & 0xff:x2}");

    private IReadOnlyList<DecodedMesh> Attachments(IndexEntry entry, RageResource body, TextureCatalog catalog, IReadOnlyList<DecodedMesh> meshes, VehicleGarage? garage)
    {
        try
        {
            if (entry.Category == AssetCategory.Weapons) return WeaponAttachments(entry, body, catalog, meshes, garage);
            if (entry.Category != AssetCategory.Vehicles || Vehicles() is not { } data) return [];
            var library = Library();
            var vehicle = VehicleBuild.Assemble(body, entry.Name, meshes, library, library.Models, catalog, new VehicleBuildOptions { Configuration = garage?.Configuration ?? 0 });
            var extra = new List<DecodedMesh>(vehicle.Pieces.SelectMany(p => p.Meshes));
            if (garage?.Plate is PlateDefinition plate)
            {
                if (VehiclePlates.Compose(plate, catalog, garage.PlateText, VehicleAssembler.ModelOf(entry.Name)) is { } composed) VehiclePlates.Apply(meshes.Concat(extra), composed);
                else VehiclePlates.Apply(meshes.Concat(extra), plate, catalog);
            }
            if (garage?.Livery is VehicleLivery livery) extra.AddRange(VehicleLiveries.Decals([.. meshes, .. extra], livery, catalog, garage.LiveryOptions));
            if (garage is { Filled: false }) FillVehicle(garage, entry, library, data);
            return extra;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or FormatException)
        {
            CrashLog.Write("vehicle attachments", ex);
            return [];
        }
    }

    private void FillVehicle(VehicleGarage garage, IndexEntry entry, VehicleLibrary library, VehicleData data)
    {
        uint model = VehicleAssembler.ModelOf(entry.Name);
        string sheet = library.Describe(entry.Name) + library.DescribeParts(entry.Name, garage.Configuration);
        var finishes = new List<GarageChoice> { new("Game finish", null) };
        foreach (var coat in library.Paint.Coats.Values.OrderBy(c => c.Name))
            finishes.Add(new GarageChoice($"{MetaJson.Hex(coat.Name)}  {coat.Describe()}", VehicleAssembler.Finish(null, coat) with { Roughness = coat.OverrideBaseRoughness ? coat.BaseRoughness : -1f }));
        var colours = new List<GarageChoice> { new("Configuration colour", null) };
        foreach (uint c in data.ConfigurationsOf(model).Select(c => c.BodyColour).Concat(data.VariationsOf(model).SelectMany(v => v.Palette)).Select(c => c & 0x00ff_ffff).Distinct().Take(64))
            colours.Add(new GarageChoice(ColourLabel(c), c));
        var liveries = new List<GarageChoice> { new("No livery", null) };
        liveries.AddRange(library.Liveries.For(model).Select(l => new GarageChoice($"{MetaJson.Hex(l.Brand)} ({l.Stickers.Count} stickers)", l)));
        var plates = new List<GarageChoice> { new("Model plate", null) };
        plates.AddRange(library.Plates.Plates.Select(p => new GarageChoice(MetaJson.Hex(p.Name), p)));
        Avalonia.Threading.Dispatcher.UIThread.Post(() => garage.Fill(true, sheet, finishes, colours, liveries, plates, []));
    }

    private IReadOnlyList<DecodedMesh> WeaponAttachments(IndexEntry entry, RageResource body, TextureCatalog catalog, IReadOnlyList<DecodedMesh> meshes, VehicleGarage? garage)
    {
        var library = Library();
        if (library.Weapons.FamilyOf(entry.Name) is not { } family) return [];
        Dictionary<uint, IndexEntry> parts;
        lock (_modelEntriesGate)
            parts = _weaponParts ??= WeaponAssembler.PartModels(_all);
        uint?[]? Finish(uint preset)
        {
            lock (_modelEntriesGate)
                _weaponFinishes ??= RageForge.Gta6.Peds.ClothingLibrary.Load(FolderPath, _all);
            return _weaponFinishes.Has(preset) ? _weaponFinishes.ColoursOf(preset) : null;
        }
        var build = garage?.Build as WeaponBuild ?? (garage is null ? family.Builds.FirstOrDefault() : null);
        var assembled = WeaponAssembler.Assemble(body, entry.Name, build, family, parts, FolderPath, catalog, Finish);
        if (assembled.Count > 0)
            foreach (var m in meshes) m.Indices.Clear();
        if (garage is { Filled: false })
        {
            string sheet = library.DescribeWeapon(entry.Name);
            var builds = new List<GarageChoice> { new("First part of each slot", null) };
            builds.AddRange(family.Builds.Select(b => new GarageChoice($"{MetaJson.Hex(b.Preset)} ({b.Parts.Count} parts)", b)));
            Avalonia.Threading.Dispatcher.UIThread.Post(() => garage.Fill(false, sheet, [], [], [], [], builds));
        }
        return assembled;
    }
}
