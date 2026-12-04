/* RAGEFORGE - Weapon Catalog */

using System.Text.Json.Nodes;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Weapons;

public abstract record WeaponCondition
{
    public sealed record Always : WeaponCondition;
    public sealed record HasMod(uint Mod) : WeaponCondition;
    public sealed record All(IReadOnlyList<WeaponCondition> Items) : WeaponCondition;
    public sealed record Any(IReadOnlyList<WeaponCondition> Items) : WeaponCondition;
    public sealed record Not(WeaponCondition Item) : WeaponCondition;
    public sealed record Named(uint Expression) : WeaponCondition;

    public const uint HasModStruct = 0x38d9ad3a;
    public const uint AllStruct = 0xe6b9cf20;
    public const uint AnyStruct = 0xfed5f24b;
    public const uint NotStruct = 0x53eb52d6;
    public const uint NamedStruct = 0xf91df340;

    public static WeaponCondition From(JsonNode? node)
    {
        if (node is not JsonObject o || o["_struct"]?.ToString() is not { } tag || !uint.TryParse(tag, System.Globalization.NumberStyles.HexNumber, null, out uint kind)) return new Always();
        IReadOnlyList<WeaponCondition> Children() => [.. MetaJson.Items(o[FieldNames.Of(FieldNames.Hash("Entries"))]).Select(From)];
        return kind switch
        {
            HasModStruct => new HasMod(MetaJson.U(o[FieldNames.Of(FieldNames.Hash("Mod"))]) ?? 0),
            AllStruct => new All(Children()),
            AnyStruct => new Any(Children()),
            NotStruct => new Not(From(o[FieldNames.Of(FieldNames.Hash("Condition"))])),
            NamedStruct => new Named(MetaJson.U(o[FieldNames.Of(FieldNames.Hash("Expression"))]) ?? 0),
            _ => new Always(),
        };
    }

    public bool Evaluate(IReadOnlySet<uint> fitted, IReadOnlyDictionary<uint, WeaponCondition> expressions, int depth = 0) => depth <= 16 && this switch
    {
        Always => true,
        HasMod m => fitted.Contains(m.Mod),
        All a => a.Items.All(c => c.Evaluate(fitted, expressions, depth + 1)),
        Any a => a.Items.Any(c => c.Evaluate(fitted, expressions, depth + 1)),
        Not n => !n.Item.Evaluate(fitted, expressions, depth + 1),
        Named e => expressions.TryGetValue(e.Expression, out var c) && c.Evaluate(fitted, expressions, depth + 1),
        _ => false,
    };
}

public sealed record WeaponPartSet(uint Name, IReadOnlyDictionary<uint, WeaponCondition> Expressions, IReadOnlyList<(uint Slot, IReadOnlyList<(uint Component, WeaponCondition Condition)> Options)> Entries);

public sealed record WeaponPart(uint Slot, uint Model, uint Finish);

public sealed record WeaponBuild(uint Preset, uint Spec, int Weathering, IReadOnlyList<WeaponPart> Parts);

public sealed class WeaponFamily
{
    public required uint Model { get; init; }
    public List<(uint Slot, List<uint> Models)> Slots { get; } = [];
    public List<WeaponBuild> Builds { get; } = [];
}

public sealed class WeaponCatalog
{
    public const uint ComponentStruct = 0x85492dc3;
    public const uint PartSetStruct = 0x5ad6772f;
    public const uint TypeStruct = 0x454c2e3b;
    public const uint SpecStruct = 0xbc92474a;
    public const uint ModStruct = 0xa5791c62;
    public const uint BundleStruct = 0x349a32ad;
    public const uint VariantStruct = 0x6724161c;
    public const uint PresetStruct = 0x8d690ccf;
    public const uint RootSlot = 0xc090afad;
    public const uint ComponentModel = 0x873ef899;
    public const uint ComponentFinish = 0x72f5e33e;
    public const uint OwnSet = 0x20fa4150;
    public const uint OptionElement = 0xcac8083d;
    public const uint EntrySlot = 0x5cceffc2;
    public const uint VariantSlot = 0xc763edb4;
    public const uint VariantFinish = 0x14b064c2;
    public const uint ModFeatures = 0xc897af02;
    public const uint PresetSpec = 0xba466b50;
    public const uint PresetLook = 0x8dcda3b5;

    private static readonly uint[] Tags = [ComponentStruct, PartSetStruct, TypeStruct, SpecStruct, ModStruct, BundleStruct, VariantStruct, PresetStruct];

    public required IReadOnlyDictionary<uint, WeaponFamily> Families { get; init; }
    public required IReadOnlyDictionary<uint, (uint Model, uint Finish)> Components { get; init; }

    private static string K(string name) => FieldNames.Of(FieldNames.Hash(name));
    private static string K(uint hash) => FieldNames.Of(hash);

    private static uint Either(JsonObject o, string name, uint fallback) => MetaJson.U(o[K(name)]) ?? MetaJson.U(o[K(fallback)]) ?? 0;

    private static List<uint> List(JsonObject o, string name, uint fallback = 0) =>
        [.. MetaJson.Items(o[K(name)] ?? (fallback != 0 ? o[K(fallback)] : null)).Select(MetaJson.U).OfType<uint>()];

    public static WeaponCatalog Build(IEnumerable<MetaJson> files)
    {
        var components = new Dictionary<uint, (uint Model, uint Finish)>();
        var sets = new Dictionary<uint, WeaponPartSet>();
        var typeSet = new Dictionary<uint, uint>();
        var specs = new Dictionary<uint, (uint Set, uint Type)>();
        var features = new Dictionary<uint, List<uint>>();
        var bundles = new Dictionary<uint, List<uint>>();
        var variants = new Dictionary<uint, (uint Slot, uint Finish)>();
        var presets = new List<(uint Name, uint Spec, List<uint> Mods, int Weathering)>();
        foreach (var file in files)
            foreach (uint tag in Tags)
                foreach (var o in file.All(tag))
                {
                    if (MetaJson.U(o[K("Name")]) is not { } name) continue;
                    switch (tag)
                    {
                        case ComponentStruct:
                            if (MetaJson.U(o[K(ComponentModel)]) is { } model and not 0) components.TryAdd(name, (model, MetaJson.U(o[K(ComponentFinish)]) ?? 0));
                            break;
                        case PartSetStruct:
                            var expressions = new Dictionary<uint, WeaponCondition>();
                            foreach (var e in MetaJson.Items(o[K("Expressions")]).OfType<JsonObject>())
                                if (MetaJson.U(e["key"]) is { } key and not 0) expressions[key] = WeaponCondition.From(e["value"]);
                            var entries = MetaJson.Items(o[K("Entries")]).OfType<JsonObject>()
                                .Select(e => (Either(e, "Slot", EntrySlot), (IReadOnlyList<(uint, WeaponCondition)>)[.. MetaJson.Items(e[K("Options")]).OfType<JsonObject>()
                                    .Select(x => (Either(x, "Element", OptionElement), WeaponCondition.From(x[K("Condition")])))]))
                                .ToList();
                            sets.TryAdd(name, new WeaponPartSet(name, expressions, entries));
                            break;
                        case TypeStruct:
                            typeSet.TryAdd(name, MetaJson.U(o[K(OwnSet)]) ?? 0);
                            break;
                        case SpecStruct:
                            specs.TryAdd(name, (MetaJson.U(o[K(OwnSet)]) ?? 0, MetaJson.U(o[K("WeaponType")]) ?? 0));
                            break;
                        case ModStruct:
                            features.TryAdd(name, List(o, "Features", ModFeatures));
                            break;
                        case BundleStruct:
                            bundles.TryAdd(name, List(o, "Mods"));
                            break;
                        case VariantStruct:
                            uint finish = Either(o, "Surface", VariantFinish);
                            if (finish != 0) variants.TryAdd(name, (Either(o, "ElementSlot", VariantSlot), finish));
                            break;
                        case PresetStruct:
                            int weathering = (int)Math.Clamp(MetaJson.Integer((o[K(PresetLook)] as JsonObject)?[K("WeatheringLevel")]) ?? 0, 0, 255);
                            presets.Add((name, Either(o, "Spec", PresetSpec), List(o, "Mods"), weathering));
                            break;
                    }
                }

        var families = new Dictionary<uint, WeaponFamily>();
        uint? RootOf(WeaponPartSet set) => set.Entries.Where(e => e.Slot == RootSlot).SelectMany(e => e.Options)
            .Select(x => components.TryGetValue(x.Component, out var c) ? c.Model : (uint?)null).FirstOrDefault(m => m is not null);
        WeaponFamily Family(uint model) => families.TryGetValue(model, out var f) ? f : families[model] = new WeaponFamily { Model = model };
        foreach (var set in sets.Values)
        {
            if (RootOf(set) is not { } root) continue;
            var family = Family(root);
            foreach (var (slot, options) in set.Entries)
            {
                if (slot == RootSlot) continue;
                var models = options.Select(x => components.TryGetValue(x.Component, out var c) ? c.Model : 0).Where(m => m != 0).Distinct().ToList();
                if (models.Count == 0) continue;
                int at = family.Slots.FindIndex(s => s.Slot == slot);
                if (at < 0) family.Slots.Add((slot, models));
                else family.Slots[at].Models.AddRange(models.Where(m => !family.Slots[at].Models.Contains(m)));
            }
        }
        foreach (var (presetName, spec, mods, weathering) in presets)
        {
            if (!specs.TryGetValue(spec, out var s)) continue;
            uint setName = s.Set != 0 ? s.Set : typeSet.GetValueOrDefault(s.Type);
            if (!sets.TryGetValue(setName, out var set)) continue;
            var fitted = new HashSet<uint>();
            var stack = new Stack<uint>(mods);
            while (stack.Count > 0)
            {
                uint m = stack.Pop();
                if (!fitted.Add(m) || !features.TryGetValue(m, out var fs)) continue;
                foreach (uint f in fs)
                    if (bundles.TryGetValue(f, out var more))
                        foreach (uint x in more) stack.Push(x);
            }
            var finishes = new Dictionary<uint, uint>();
            foreach (uint m in fitted)
                if (features.TryGetValue(m, out var fs))
                    foreach (uint f in fs)
                        if (variants.TryGetValue(f, out var v)) finishes[v.Slot] = v.Finish;
            uint? root = null;
            var parts = new List<WeaponPart>();
            foreach (var (slot, options) in set.Entries)
            {
                foreach (var (component, condition) in options)
                {
                    if (!condition.Evaluate(fitted, set.Expressions)) continue;
                    if (components.TryGetValue(component, out var c))
                    {
                        if (slot == RootSlot) root = c.Model;
                        else parts.Add(new WeaponPart(slot, c.Model, finishes.TryGetValue(slot, out var own) ? own : c.Finish));
                    }
                    break;
                }
            }
            if (root is not { } r) continue;
            var family = Family(r);
            if (!family.Builds.Exists(b => b.Preset == presetName)) family.Builds.Add(new WeaponBuild(presetName, spec, weathering, parts));
        }
        foreach (var f in families.Values) f.Builds.Sort((a, b) => a.Preset.CompareTo(b.Preset));
        return new WeaponCatalog { Families = families, Components = components };
    }

    public static WeaponCatalog Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var markers = Tags.Select(BitConverter.GetBytes).ToArray();
        var files = new List<MetaJson>();
        foreach (var e in index.Where(e => e.Kind == ResourceKind.Pso && e.Archive == "packs.rpf"))
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(gameRoot, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            if (!markers.Any(m => data.AsSpan().IndexOf(m) >= 0) || PsoFile.Parse(data) is not { } pso) continue;
            files.Add(new MetaJson(pso));
        }
        return Build(files);
    }

    public static string Stem(string name)
    {
        string lower = name.ToLowerInvariant();
        foreach (string suffix in (string[])["_hi", "_mid", "_lo"])
            if (lower.EndsWith(suffix, StringComparison.Ordinal)) return lower[..^suffix.Length];
        return lower;
    }

    public WeaponFamily? FamilyOf(string modelName) => Families.GetValueOrDefault(Joaat.Hash(Stem(modelName)));
}
