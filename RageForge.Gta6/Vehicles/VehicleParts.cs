/* RAGEFORGE - Vehicle Parts */

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed record VehicleElement(uint Name, uint Bone, ulong Asset, uint Model, IReadOnlyList<uint> Hides);

public sealed record VehiclePartDef(uint Name, uint Slot, IReadOnlyList<VehicleElement> Elements, IReadOnlyList<uint> Modifiers, bool Shared);

public sealed record VehicleSwitchOption(uint Key, uint Also, VehicleElement? Element);

public sealed record VehicleSwitch(uint Name, uint? Owner, VehicleElement? Default, IReadOnlyList<VehicleSwitchOption> Options)
{
    public VehicleElement? Pick(IReadOnlySet<uint> keys)
    {
        VehicleSwitchOption? hit = null;
        foreach (var o in Options)
        {
            if (!keys.Contains(o.Key) || o.Also != 0 && !keys.Contains(o.Also)) continue;
            if (hit is null || hit.Also == 0 && o.Also != 0) hit = o;
        }
        return hit is not null ? hit.Element : Default;
    }
}

public sealed record WheelFit(uint Name, int Axles, float Width, float Offset, float Spacing, bool Relative, float RimRatio)
{
    public bool OnAxle(int axle) => (Axles, axle) is (0, 0) or (2, 1) or (3, _);
}

public sealed class VehiclePartPack
{
    public Dictionary<uint, VehiclePartDef> Parts { get; } = [];
    public Dictionary<uint, uint[]> Lists { get; } = [];
    public Dictionary<uint, uint> KeyModifiers { get; } = [];
    public Dictionary<uint, WheelFit> Fits { get; } = [];
    public List<VehicleSwitch> Switches { get; } = [];
}

public sealed record VehicleFitting(
    IReadOnlyList<(VehicleElement Element, bool Body, string Source)> Elements,
    IReadOnlySet<uint> Hidden,
    IReadOnlySet<uint> Keys,
    IReadOnlyList<WheelFit> WheelFits,
    float RimRatio,
    IReadOnlyList<string> Notes);

public sealed class VehicleParts
{
    public const uint PartStruct = 0x0caef606;
    public const uint ElementStruct = 0x77f2b89e;
    public const uint SwitchStruct = 0x6191ddc2;
    public const uint KeyStruct = 0xb21fa2e2;
    public const uint FitStruct = 0x9a172293;
    public const uint ModelInfoStruct = 0xe59aa857;
    public const uint Name = 0xe6e17f14;
    public const uint Elements = 0x7e5d1612;
    public const uint Slot = 0x37a6f9ef;
    public const uint ModifierList = 0x61e1e572;
    public const uint ElementBone = 0x079baba7;
    public const uint ElementHides = 0x2b490ab7;
    public const uint ElementModel = 0x8605bf0e;
    public const uint KeyField = 0xc3afd061;
    public const uint SwitchDefault = 0x89f7b2c6;
    public const uint SwitchOptions = 0x99773916;
    public const uint OptionKey = 0x3ffe5fbc;
    public const uint OptionElement = 0x58994e97;
    public const uint OptionAlso = 0x295c3278;
    public const uint FitRelative = 0x0341ff8f;
    public const uint FitOffset = 0x534c819f;
    public const uint FitAxles = 0xba434b0e;
    public const uint FitRim = 0x3d37e0df;
    public const uint GameName = 0x120e5836;
    public const uint HandlingId = 0xec41bd9c;
    public const uint ChassisSlot = 0xd418625e;
    public const uint BodySlot = 0x1c9dd6fe;
    public const uint WheelFitSlot = 0x39d5e253;
    public static readonly uint[] BrakeSlots = [0x814a6407, 0xee557cc2, 0x98b9b49a, 0xc98dbea6];
    public static readonly uint[] RimLightSlots = [0x439fddac, 0x2ba6699f];

    public required IReadOnlyDictionary<uint, VehiclePartPack> Packs { get; init; }
    public required VehiclePartPack Library { get; init; }

    private static string K(uint h) => FieldNames.Of(h);

    private static uint Low(JsonNode? node)
    {
        if (node is JsonValue v && v.TryGetValue<string>(out var s) && s.Length == 16 && uint.TryParse(s.AsSpan(8), System.Globalization.NumberStyles.HexNumber, null, out var low)) return low;
        return MetaJson.U64Of(node) is { } u ? (uint)u : 0;
    }

    private static uint[] List(JsonNode? node) => [.. MetaJson.Items(node).Select(MetaJson.U).OfType<uint>()];

    public static VehicleElement ReadElement(JsonObject e)
    {
        var model = e[K(ElementModel)];
        ulong asset = model is JsonValue v && v.TryGetValue<string>(out var s) && s.Length == 16 && ulong.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var a) ? a : 0;
        return new VehicleElement(MetaJson.U(e[K(Name)]) ?? 0, Low(e[K(ElementBone)]), asset, Low(model), List(e[K(ElementHides)]));
    }

    public static WheelFit? ReadFit(JsonObject f)
    {
        float N(uint h) => MetaJson.F(f[K(h)]) ?? 0f;
        ulong axles = MetaJson.U64Of(f[K(FitAxles)]) ?? 0;
        bool relative = f[K(FitRelative)] is JsonValue r && r.TryGetValue<bool>(out var b) && b;
        uint name = MetaJson.U(f[K(Name)]) ?? 0;
        return name == 0 ? null : new WheelFit(name, (int)(axles >> 32), N(FieldNames.Hash("width")), N(FitOffset), N(FieldNames.Hash("spacing")), relative, N(FitRim));
    }

    public static void Read(MetaJson json, VehiclePartPack into, bool shared)
    {
        var elements = new Dictionary<uint, VehicleElement>();
        foreach (var e in json.All(ElementStruct))
        {
            var el = ReadElement(e);
            if (el.Name != 0) elements.TryAdd(el.Name, el);
        }
        var parts = json.All(PartStruct).ToList();
        foreach (var p in parts)
        {
            uint name = MetaJson.U(p[K(Name)]) ?? 0;
            if (name == 0) continue;
            var list = List(p[K(ModifierList)]);
            if (list.Length > 0) into.Lists.TryAdd(name, list);
            var els = List(p[K(Elements)]).Where(elements.ContainsKey).Select(n => elements[n]).ToList();
            if (els.Count > 0) into.Parts.TryAdd(name, new VehiclePartDef(name, MetaJson.U(p[K(Slot)]) ?? 0, els, list, shared));
        }
        foreach (var k in json.All(KeyStruct))
            if (MetaJson.U(k[K(Name)]) is { } n and not 0 && MetaJson.U(k[K(KeyField)]) is { } key) into.KeyModifiers.TryAdd(n, key);
        foreach (var f in json.All(FitStruct))
            if (ReadFit(f) is { } fit) into.Fits.TryAdd(fit.Name, fit);
        var owners = new Dictionary<uint, List<uint?>>();
        foreach (var p in parts)
        {
            if (MetaJson.U(p[K(Name)]) is not { } part) continue;
            uint? owner = (MetaJson.U(p[K(Slot)]) ?? 0) == ChassisSlot ? null : part;
            foreach (uint s in List(p[K(ModifierList)]))
            {
                if (!owners.TryGetValue(s, out var o)) owners[s] = o = [];
                if (!o.Contains(owner)) o.Add(owner);
            }
        }
        VehicleElement? El(uint n) => elements.GetValueOrDefault(n);
        foreach (var s in json.All(SwitchStruct))
        {
            uint name = MetaJson.U(s[K(Name)]) ?? 0;
            var options = MetaJson.Items(s[K(SwitchOptions)]).OfType<JsonObject>()
                .Select(o => new VehicleSwitchOption(MetaJson.U(o[K(OptionKey)]) ?? 0, MetaJson.U(o[K(OptionAlso)]) ?? 0, El(MetaJson.U(o[K(OptionElement)]) ?? 0))).ToList();
            var fallback = El(MetaJson.U(s[K(SwitchDefault)]) ?? 0);
            foreach (var owner in owners.TryGetValue(name, out var list) ? list : [null])
                into.Switches.Add(new VehicleSwitch(name, owner, fallback, options));
        }
    }

    public static VehicleParts Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var packs = new ConcurrentDictionary<uint, VehiclePartPack>();
        var libraries = new ConcurrentBag<VehiclePartPack>();
        byte[] partMarker = BitConverter.GetBytes(PartStruct), infoMarker = BitConverter.GetBytes(ModelInfoStruct);
        Parallel.ForEach(index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Archive is "packs.rpf" or "data.rpf"), e =>
        {
            try
            {
                var r = e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false);
                if (r.Sys.AsSpan().IndexOf(partMarker) < 0) return;
                var meta = new MetaReader(r);
                if (!meta.Has(PartStruct)) return;
                var json = new MetaJson(meta);
                if (e.Archive == "packs.rpf")
                {
                    if (r.Sys.AsSpan().IndexOf(infoMarker) < 0) return;
                    var infos = json.All(ModelInfoStruct).ToList();
                    if (infos.Count != 1) return;
                    uint handling = MetaJson.U(infos[0][K(HandlingId)]) ?? 0;
                    uint model = handling != 0 ? handling : MetaJson.U(infos[0][K(GameName)]) ?? 0;
                    var pack = new VehiclePartPack();
                    Read(json, pack, false);
                    if (pack.Parts.Count > 0) packs.TryAdd(model, pack);
                }
                else if (!meta.Has(ModelInfoStruct) && meta.Has(ElementStruct))
                {
                    var pack = new VehiclePartPack();
                    Read(json, pack, true);
                    libraries.Add(pack);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or FormatException) { }
        });
        var library = new VehiclePartPack();
        foreach (var l in libraries.OrderByDescending(l => l.Parts.Count))
        {
            foreach (var (k, v) in l.Parts) library.Parts.TryAdd(k, v);
            foreach (var (k, v) in l.Lists) library.Lists.TryAdd(k, v);
            foreach (var (k, v) in l.KeyModifiers) library.KeyModifiers.TryAdd(k, v);
            foreach (var (k, v) in l.Fits) library.Fits.TryAdd(k, v);
            library.Switches.AddRange(l.Switches);
        }
        return new VehicleParts { Packs = new Dictionary<uint, VehiclePartPack>(packs), Library = library };
    }

    public VehiclePartPack? PackOf(uint model) => Packs.GetValueOrDefault(model);

    public VehiclePartDef? Part(uint model, uint part) =>
        PackOf(model)?.Parts.GetValueOrDefault(part) ?? Library.Parts.GetValueOrDefault(part);

    private uint[]? ListOf(VehiclePartPack? own, uint part) => own?.Lists.GetValueOrDefault(part) ?? Library.Lists.GetValueOrDefault(part);

    private IEnumerable<uint> KeysOf(VehiclePartPack? own, uint part)
    {
        foreach (uint m in ListOf(own, part) ?? [])
            if (own?.KeyModifiers.TryGetValue(m, out var k) == true) yield return k;
            else if (Library.KeyModifiers.TryGetValue(m, out var l)) yield return l;
    }

    private static (ulong, uint) KeyOf(VehicleElement e) => (e.Asset != 0 ? e.Asset : e.Model, e.Bone);

    public VehicleFitting Fit(uint model, IEnumerable<uint> configurationParts, IEnumerable<uint>? allParts = null, IEnumerable<uint>? with = null, IEnumerable<uint>? without = null)
    {
        var own = PackOf(model);
        var names = configurationParts.ToList();
        var notes = new List<string>();
        if (with is not null || without is not null)
        {
            var add = with?.ToHashSet() ?? [];
            var remove = without?.ToHashSet() ?? [];
            var slots = add.Select(p => Part(model, p)?.Slot ?? 0).Where(s => s != 0 && s != ChassisSlot).ToHashSet();
            names.RemoveAll(p => remove.Contains(p) || add.Contains(p) || Part(model, p) is { } d && slots.Contains(d.Slot));
            names.AddRange(add);
        }
        var fitted = names.ToHashSet();
        var keys = fitted.SelectMany(p => KeysOf(own, p)).ToHashSet();
        var settable = (allParts ?? names).Concat(own?.Parts.Keys ?? Enumerable.Empty<uint>()).Distinct().SelectMany(p => KeysOf(own, p)).ToHashSet();
        bool Answerable(VehicleSwitch s)
        {
            bool plain = s.Default is null && s.Options.All(o => o.Element is not null) && s.Options.Any(o => settable.Contains(o.Key) && (o.Also == 0 || settable.Contains(o.Also)));
            bool withDefault = s.Default is not null || s.Options.Any(o => o.Element is null) && s.Options.Any(o => o.Element is not null);
            return plain || withDefault;
        }
        var switches = new List<VehicleSwitch>(own?.Switches ?? []);
        switches.AddRange(Library.Switches.Where(s => s.Owner is { } o && fitted.Contains(o) && own?.Parts.ContainsKey(o) != true && Answerable(s)));
        var controlled = new Dictionary<uint, HashSet<(ulong, uint)>>();
        foreach (var s in switches)
        {
            uint owner = s.Owner ?? 0;
            if (!controlled.TryGetValue(owner, out var set)) controlled[owner] = set = [];
            if (s.Default is { } d) set.Add(KeyOf(d));
            foreach (var o in s.Options)
                if (o.Element is { } e) set.Add(KeyOf(e));
        }
        var picked = new List<(VehicleElement, bool, string)>();
        foreach (uint p in names)
        {
            if (Part(model, p) is not { } def) continue;
            if (BrakeSlots.Contains(def.Slot) || RimLightSlots.Contains(def.Slot)) continue;
            uint owner = def.Slot == ChassisSlot ? 0 : p;
            controlled.TryGetValue(owner, out var set);
            foreach (var e in def.Elements)
                if (set is null || !set.Contains(KeyOf(e))) picked.Add((e, def.Slot == BodySlot, $"part {FieldNames.Of(p)}"));
        }
        foreach (var s in switches)
        {
            if (s.Owner is { } o && !fitted.Contains(o)) continue;
            if (s.Pick(keys) is { } e) picked.Add((e, false, $"switch {MetaJson.Hex(s.Name)}"));
        }
        var hidden = picked.SelectMany(x => x.Item1.Hides).ToHashSet();
        var once = new HashSet<(ulong, uint)>();
        var elements = picked.OrderBy(x => x.Item2 ? 0 : 1).Where(x => once.Add(KeyOf(x.Item1))).ToList();
        if (picked.Count != elements.Count) notes.Add($"{picked.Count - elements.Count} repeated elements skipped");
        var fits = new List<WheelFit>();
        float rim = 0;
        foreach (uint p in names)
            foreach (uint m in ListOf(own, p) ?? [])
            {
                var fit = own?.Fits.GetValueOrDefault(m) ?? Library.Fits.GetValueOrDefault(m);
                if (fit is null) continue;
                if (fit is { Relative: false, RimRatio: > 0.2f and < 1f } && rim == 0 && Part(model, p)?.Slot is null or WheelFitSlot) rim = fit.RimRatio;
                if (fit.Width != 0 || fit.Offset != 0 || fit.Spacing != 0) fits.Add(fit);
            }
        return new VehicleFitting(elements, hidden, keys, fits, rim, notes);
    }
}
