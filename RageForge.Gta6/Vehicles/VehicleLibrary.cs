/* RAGEFORGE - Vehicle Library */

using System.Globalization;
using System.Text;
using RageForge.Core.Hashing;
using RageForge.Gta6.Index;
using RageForge.Gta6.Weapons;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed class VehicleLibrary
{
    private readonly Lazy<VehicleData?> _data;
    private readonly Lazy<VehiclePaint> _paint;
    private readonly Lazy<VehicleHandling> _handling;
    private readonly Lazy<VehicleLiveries> _liveries;
    private readonly Lazy<VehiclePlates> _plates;
    private readonly Lazy<VehicleLights> _lights;
    private readonly Lazy<WeaponCatalog> _weapons;
    private readonly Lazy<VehicleParts> _parts;
    private readonly Lazy<VehicleModelIndex> _models;
    private readonly Lazy<WeaponMaterials> _weaponMaterials;
    private readonly Lazy<Dictionary<uint, string>> _names;

    public VehicleLibrary(IReadOnlyList<IndexEntry> index, string gameRoot, VehicleData? data = null, VehiclePaint? paint = null)
    {
        Index = index;
        GameRoot = gameRoot;
        _data = data is not null ? new(data) : new(() => VehicleData.Load(index, gameRoot));
        _paint = paint is not null ? new(paint) : new(() => VehiclePaint.Load(index, gameRoot));
        _handling = new(() => VehicleHandling.Load(index, gameRoot));
        _liveries = new(() => VehicleLiveries.Load(index, gameRoot));
        _plates = new(() => VehiclePlates.Load(index, gameRoot));
        _lights = new(() => VehicleLights.Load(index, gameRoot));
        _weapons = new(() => WeaponCatalog.Load(index, gameRoot));
        _parts = new(() => VehicleParts.Load(index, gameRoot));
        _models = new(() => new VehicleModelIndex(index));
        _weaponMaterials = new(() => WeaponMaterials.Load(gameRoot, index));
        _names = new(() =>
        {
            var names = new Dictionary<uint, string>();
            foreach (var e in index.Where(e => Categorizer.IsModel(e.Category)))
            {
                string stem = e.Name;
                foreach (string suffix in (string[])["_hi", "_mid", "_lo", "_frag_hi", "_frag"])
                    if (stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { stem = stem[..^suffix.Length]; break; }
                names.TryAdd(Joaat.Hash(stem), stem.ToLowerInvariant());
            }
            return names;
        });
    }

    public IReadOnlyList<IndexEntry> Index { get; }
    public string GameRoot { get; }
    public VehicleData? Data => _data.Value;
    public VehiclePaint Paint => _paint.Value;
    public VehicleHandling Handling => _handling.Value;
    public VehicleLiveries Liveries => _liveries.Value;
    public VehiclePlates Plates => _plates.Value;
    public VehicleLights Lights => _lights.Value;
    public WeaponCatalog Weapons => _weapons.Value;
    public VehicleParts Parts => _parts.Value;
    public VehicleModelIndex Models => _models.Value;
    public WeaponMaterials WeaponMaterials => _weaponMaterials.Value;

    public uint PartHash(string text) => text.Length == 8 && uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h) ? h : Joaat.Hash(text.ToLowerInvariant());

    public string NameOf(uint hash) => _names.Value.TryGetValue(hash, out var n) ? n : FieldNames.Of(hash);

    private static string Colour(uint stored) => $"#{stored & 0xff:x2}{(stored >> 8) & 0xff:x2}{(stored >> 16) & 0xff:x2}";

    public string Describe(string bodyName)
    {
        var sb = new StringBuilder();
        uint model = VehicleAssembler.ModelOf(bodyName);
        sb.AppendLine(CultureInfo.InvariantCulture, $"model {NameOf(model)} ({MetaJson.Hex(model)})");
        if (Data is not { } data)
        {
            sb.AppendLine("no vehicle data");
            return sb.ToString();
        }
        if (data.ModelRecords.TryGetValue(model, out var record))
        {
            sb.AppendLine("[model info]");
            foreach (var (key, value) in record)
                if (key != "_struct" && value is not null && value.ToJsonString() is { Length: < 100 } text) sb.AppendLine(CultureInfo.InvariantCulture, $"  {key} = {text}");
        }
        var configurations = data.ConfigurationsOf(model).ToList();
        sb.AppendLine(CultureInfo.InvariantCulture, $"[configurations] {configurations.Count}");
        foreach (var c in configurations.Take(12))
            sb.AppendLine(CultureInfo.InvariantCulture, $"  body {Colour(c.BodyColour)}  parts {string.Join(", ", c.Parts.Take(10).Select(NameOf))}{(c.Parts.Length > 10 ? " ..." : "")}");
        foreach (var v in data.VariationsOf(model).Take(8))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"[variation {MetaJson.Hex(v.Name)}] palette {v.Palette.Distinct().Count()} colours");
            foreach (var s in v.Slots)
                sb.AppendLine(CultureInfo.InvariantCulture, $"  slot {MetaJson.Hex(s.Slot)}: {string.Join(", ", s.Options.Select(o => $"{NameOf(o.Part)} {o.Probability:0.#}%"))}");
        }
        if (VehicleAssembler.PartsOf(bodyName, data, Paint) is { } parts)
        {
            var primary = parts.FirstOrDefault(p => p.Colour == VehiclePaint.PrimaryPaint);
            sb.AppendLine("[paint]");
            if (Paint.Coats.TryGetValue(primary.Coat != 0 ? primary.Coat : VehiclePaint.DefaultCoat, out var coat))
                sb.AppendLine(CultureInfo.InvariantCulture, $"  body coat {MetaJson.Hex(coat.Name)}: {coat.Describe()}");
            if (Paint.Surfaces.TryGetValue(primary.Surface, out var surface))
                sb.AppendLine(CultureInfo.InvariantCulture, $"  body surface metal {surface.MetalLow:0.##}-{surface.MetalHigh:0.##} rough {surface.RoughLow:0.##}-{surface.RoughHigh:0.##}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  part ids with a colour {parts.Count(p => p.Colour != 0)}, coats {parts.Select(p => p.Coat).Where(c => c != 0).Distinct().Count()}");
        }
        uint handling = data.HandlingOf(model);
        if (handling == 0) handling = model;
        if (Handling.Records.ContainsKey(handling))
        {
            sb.AppendLine("[handling]");
            sb.Append(Handling.Describe(handling, h => _names.Value.GetValueOrDefault(h)));
        }
        var liveries = Liveries.For(model).ToList();
        if (liveries.Count > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"[liveries] {liveries.Count}");
            foreach (var l in liveries)
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {MetaJson.Hex(l.Brand)}: {l.Stickers.Count} stickers, {l.Stickers.Count(s => s.Layout is not null)} placed");
        }
        var patterns = Lights.For(data, model);
        if (patterns.Count > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"[light patterns] {patterns.Count}");
            foreach (var p in patterns)
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {MetaJson.Hex(p.Name)} speed {p.Speed:0.##} clock {p.Clock:x16}: {string.Join(", ", p.Lamps.Select(l => $"{FieldNames.Of(l.Bone)}x{l.Steps.Count}"))}");
        }
        return sb.ToString();
    }

    public string DescribeParts(string bodyName, int configuration)
    {
        var sb = new StringBuilder();
        uint model = VehicleAssembler.ModelOf(bodyName);
        var own = Parts.PackOf(model);
        sb.AppendLine(CultureInfo.InvariantCulture, $"model {NameOf(model)}: own pack {(own is null ? "none" : $"{own.Parts.Count} parts, {own.Switches.Count} switches, {own.KeyModifiers.Count} keys, {own.Fits.Count} wheel fits")}; library {Parts.Library.Parts.Count} parts, {Parts.Library.Switches.Count} switches, {Parts.Library.Fits.Count} wheel fits; {Parts.Packs.Count} vehicle packs");
        if (Paint.Looks is { } looks)
            sb.AppendLine(CultureInfo.InvariantCulture, $"look library: {looks.Colours.Count} colours, {looks.Surfaces.Count} surfaces, {looks.Groups.Count} groups, {looks.Binds.Count} bindings, {looks.Assigns.Count} assignments, {looks.PaintTypes.Count} paint types, {looks.Levels.Count} wear levels, {looks.Ladders.Count} wear ladders, {looks.Presets.Count} wear presets");
        if (Data is not { } data) return sb.ToString();
        var configurations = data.ConfigurationsOf(model).ToList();
        if (configurations.Count == 0) return sb.ToString();
        var c = configurations[Math.Clamp(configuration, 0, configurations.Count - 1)];
        var fit = Parts.Fit(model, c.Parts, configurations.SelectMany(x => x.Parts));
        sb.AppendLine(CultureInfo.InvariantCulture, $"[configuration {Math.Clamp(configuration, 0, configurations.Count - 1)} of {configurations.Count}] {c.Parts.Length} parts, keys {fit.Keys.Count}, hidden bones {fit.Hidden.Count}, rim ratio {fit.RimRatio:0.###}");
        foreach (var (e, body, source) in fit.Elements)
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {(e.Asset != 0 ? e.Asset.ToString("x16", CultureInfo.InvariantCulture) : NameOf(e.Model)),-32} bone {FieldNames.Of(e.Bone),-24} hides {e.Hides.Count}{(body ? " body" : "")}  {source}");
        foreach (var f in fit.WheelFits)
            sb.AppendLine(CultureInfo.InvariantCulture, $"  wheel fit {MetaJson.Hex(f.Name)} axles {f.Axles} width {f.Width:0.###} offset {f.Offset:0.###} spacing {f.Spacing:0.###}{(f.Relative ? " relative" : "")}");
        foreach (var n in fit.Notes) sb.AppendLine("  " + n);
        if (VehicleAssembler.PartsOf(bodyName, data, Paint) is { } set && Paint.Look(set, c.Parts, p => own?.Lists.GetValueOrDefault(p)) is { } look)
        {
            var plain = Paint.Looks!.Base(set);
            int changed = Enumerable.Range(0, 256).Count(i => look[i].Colour != plain[i].Colour || look[i].Surface != plain[i].Surface || look[i].Coat != plain[i].Coat);
            sb.AppendLine(CultureInfo.InvariantCulture, $"[look] {changed} part ids changed by the configuration, primary {look.Count(p => p.IsPrimary)}, palette rows {look.Count(p => p.FromPalette)}, coats {string.Join(", ", look.Select(p => p.Coat).Where(x => x != 0).Distinct().Select(MetaJson.Hex))}, wear levels {string.Join(", ", look.Where(p => p.WearLevel >= 0).GroupBy(p => p.WearLevel).Select(g => $"{g.Key}x{g.Count()}"))}");
            foreach (var p in look.Where(p => p.WearLevel >= 0 && Paint.Looks.PresetOf(p) is not null).DistinctBy(p => (p.Ladder, p.WearLevel)).Take(6))
            {
                var preset = Paint.Looks.PresetOf(p)!;
                sb.AppendLine(CultureInfo.InvariantCulture, $"  ladder {MetaJson.Hex(p.Ladder)} level {p.WearLevel}: preset {MetaJson.Hex(preset.Name)} age {MetaJson.Hex(preset.Age)} edge {MetaJson.Hex(preset.Edge)} ranges {MetaJson.Hex(preset.RangeA)}/{MetaJson.Hex(preset.RangeB)} material {MetaJson.Hex(Paint.Looks.MaterialOf(p))}");
            }
        }
        return sb.ToString();
    }

    public string DescribeWeapon(string modelName)
    {
        var sb = new StringBuilder();
        if (Weapons.FamilyOf(modelName) is not { } family)
            return $"{modelName}: no weapon family";
        sb.AppendLine(CultureInfo.InvariantCulture, $"weapon {NameOf(family.Model)}: {family.Slots.Count} slots, {family.Builds.Count} presets");
        foreach (var (slot, models) in family.Slots)
            sb.AppendLine(CultureInfo.InvariantCulture, $"  slot {MetaJson.Hex(slot)}: {string.Join(", ", models.Select(NameOf))}");
        foreach (var b in family.Builds)
            sb.AppendLine(CultureInfo.InvariantCulture, $"  preset {MetaJson.Hex(b.Preset)} weathering {b.Weathering}: {string.Join(", ", b.Parts.Select(p => NameOf(p.Model) + (p.Finish != 0 ? $" [{MetaJson.Hex(p.Finish)}]" : "")))}");
        var finishes = family.Builds.SelectMany(b => b.Parts).Select(p => p.Finish).Where(f => f != 0).Distinct().ToList();
        if (finishes.Count > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"[finish blocks] {finishes.Count} of {WeaponMaterials.Presets} weapon material presets");
            foreach (uint f in finishes)
            {
                if (WeaponMaterials.Block(f) is not { } block) { sb.AppendLine($"  {MetaJson.Hex(f)}: not in the material library"); continue; }
                for (int s = 0; s < block.Abrasion.Count; s++)
                {
                    if (block.Bases[s] == 0) continue;
                    var a = block.Abrasion[s];
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  {MetaJson.Hex(f)} sub {s}: base {MetaJson.Hex(block.Bases[s])} colour {(block.Colours[s] is { } c ? $"#{c & 0xff:x2}{(c >> 8) & 0xff:x2}{(c >> 16) & 0xff:x2}" : "-")} abrasion threshold {a.Threshold:0.###}±{a.Range:0.###} colour #{a.Colour & 0xff:x2}{(a.Colour >> 8) & 0xff:x2}{(a.Colour >> 16) & 0xff:x2} metal {a.Metallic:0.##} rough {a.Roughness:0.##} height {a.Height:0.###} variation {a.VariationBlend:0.##}");
                }
            }
        }
        return sb.ToString();
    }
}
