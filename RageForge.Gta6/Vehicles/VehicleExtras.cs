/* RAGEFORGE - Vehicle Extras */

using System.Globalization;
using RageForge.Gta6.Model;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public static class VehicleExtras
{
    public static uint ParseHex(string text) =>
        uint.TryParse(text.Trim().Replace("0x", "", StringComparison.OrdinalIgnoreCase), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h) ? h : 0;

    public static Dictionary<uint, int> ParseOptions(string text)
    {
        var result = new Dictionary<uint, int>();
        foreach (var pair in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = pair.Split('=');
            if (kv.Length == 2 && int.TryParse(kv[1], CultureInfo.InvariantCulture, out int option)) result[ParseHex(kv[0])] = option;
        }
        return result;
    }

    public static void Apply(VehicleLibrary library, AssembledVehicle vehicle, TextureCatalog catalog, string? plate, string? text, string? livery, IDictionary<string, object?> extras)
    {
        uint model = VehicleAssembler.ModelOf(vehicle.Model);
        if (plate is not null || text is not null)
        {
            var def = plate is null ? library.Plates.Plates.FirstOrDefault() : library.Plates.Find(plate);
            if (def is not null)
            {
                var composed = VehiclePlates.Compose(def, catalog, text, model);
                int n = composed is not null ? VehiclePlates.Apply(vehicle.All, composed) : VehiclePlates.Apply(vehicle.All, def, catalog);
                extras["plate"] = new { Plate = MetaJson.Hex(def.Name), Text = composed?.Text, Meshes = n };
            }
        }
        if (livery is { Length: > 0 })
        {
            var parts = livery.Split(':', 2);
            uint brand = ParseHex(parts[0]);
            var options = parts.Length > 1 ? ParseOptions(parts[1]) : [];
            if ((library.Liveries.For(model).FirstOrDefault(l => l.Brand == brand) ?? library.Liveries.For(model).FirstOrDefault()) is { } chosen)
            {
                var surfaces = vehicle.Body.Concat(vehicle.Pieces.Where(p => p.Kind is "part" or "body").SelectMany(p => p.Meshes)).ToList();
                var decals = VehicleLiveries.Decals(surfaces, chosen, catalog, options);
                vehicle.Pieces.Add(new VehiclePiece($"livery_{MetaJson.Hex(chosen.Brand)}", "livery", 0, decals));
                extras["livery"] = new { Brand = MetaJson.Hex(chosen.Brand), Decals = decals.Count, Placed = chosen.Stickers.Count(s => s.Sticker is { Texture: not 0 } && s.Layout is not null && s.Option == options.GetValueOrDefault(s.Slot)), ZoneMeshes = surfaces.Count(m => m.Colors1 is not null), Slots = VehicleLiveries.Slots(chosen).Select(x => $"{MetaJson.Hex(x.Slot)}:{x.Options}").ToList(), Options = options.ToDictionary(kv => MetaJson.Hex(kv.Key), kv => kv.Value) };
            }
        }
    }
}
