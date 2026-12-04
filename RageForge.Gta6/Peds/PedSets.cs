/* RAGEFORGE - Ped Sets */

using RageForge.Core.Hashing;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Peds;

public sealed record PedSetOutfit(uint Id, bool Listed, string Label, int Parts);

public sealed record PedSetVariant(uint Preset, uint Tone, ulong Albedo, ulong Material, uint Category, List<int> Outfits);

public sealed record PedSetPart(string Kind, string Slot, IndexEntry Entry, List<PedSetVariant> Variants)
{
    public string Drawable => Entry.Name;
}

public sealed record PedSet(WardrobeModel Model, List<PedSetOutfit> Outfits, List<PedSetPart> Parts);

public static class PedSets
{
    private static readonly string[] Kinds = ["body", "hair", "clothing", "accessory"];

    private static readonly (string Slot, string[] Words)[] Slots =
    [
        ("eyes", ["_eyes"]),
        ("teeth", ["teeth", "tongue"]),
        ("brows", ["brows"]),
        ("lashes", ["lashes"]),
        ("beard", ["beard", "stubble", "moustache", "mustache"]),
        ("body hair", ["bodyhair", "armpithair", "chesthair", "leghair"]),
        ("hair", ["hair"]),
        ("body upper", ["hand_", "bodynipples"]),
        ("body lower", ["feet_", "bodygenitals"]),
        ("outer", ["jacket", "coat", "hoodie", "blazer", "parka", "cardigan", "poncho", "cape", "vest"]),
        ("full", ["dress", "fullbody", "jumpsuit", "overalls", "romper", "robe", "gown", "boilersuit", "swimsuit", "onesie"]),
        ("top", ["shirt", "tshirt", "tanktop", "sweatshirt", "sweater", "polo", "blouse", "top", "crop", "corset", "bodysuit", "bra"]),
        ("bottom", ["pants", "shorts", "skirt", "jeans", "leggings", "trousers", "joggers", "chinos", "underwear", "panties", "briefs", "boxers"]),
        ("feet", ["shoes", "boots", "sneakers", "sandals", "heels", "slippers", "flipflops", "trainers", "loafers"]),
        ("head wear", ["hat", "cap", "helmet", "beanie", "bandana", "mask"]),
    ];

    private static readonly string[] Jewellery = ["bracelet", "necklace", "earring", "ring", "watch", "piercing", "chain", "glasses", "sunglasses", "nails"];

    public static bool IsFit(string t) => t.Length == 3 && t[0] is 'm' or 'f' && char.IsAsciiLetterLower(t[1]) && char.IsAsciiDigit(t[2]);

    public static string ItemWord(string name)
    {
        var t = name.ToLowerInvariant().Split('_');
        int i = Array.FindIndex(t, IsFit);
        return i > 0 ? t[i - 1] : t[0];
    }

    public static string SlotOf(string name)
    {
        string n = name.ToLowerInvariant();
        if (ModelWardrobes.IsHead(n)) return "head";
        string word = ItemWord(n);
        if (Jewellery.Any(w => word.StartsWith(w, StringComparison.Ordinal))) return "accessory";
        foreach (var (slot, words) in Slots)
            if (slot is "body upper" or "body lower" or "eyes" ? words.Any(w => n.Contains(w, StringComparison.Ordinal)) : words.Any(w => word.StartsWith(w, StringComparison.Ordinal)))
                return slot;
        return "accessory";
    }

    public static string KindOf(string slot) => slot switch
    {
        "head" or "eyes" or "teeth" or "body upper" or "body lower" => "body",
        "hair" or "brows" or "lashes" or "beard" or "body hair" => "hair",
        "top" or "outer" or "bottom" or "feet" or "full" => "clothing",
        _ => "accessory",
    };

    public static string[] HairStatesUnder(string word)
    {
        if (word.StartsWith("helmet", StringComparison.Ordinal)) return ["helmethairalt", "hairhidden"];
        if (word.Contains("beanie", StringComparison.Ordinal)) return ["beaniehairalt", "hathairalt"];
        if (word.Contains("bandana", StringComparison.Ordinal)) return ["bandanahairalt"];
        if (word.StartsWith("hat", StringComparison.Ordinal)) return ["hathairalt"];
        if (word.StartsWith("mask", StringComparison.Ordinal)) return ["maskhairalt"];
        return [];
    }

    public static List<uint> HairStatesWorn(string word, uint state)
    {
        var result = new List<uint>();
        if (state == Joaat.Hash("hatcapbackwards")) result.Add(Joaat.Hash("capbackwardshairalt"));
        result.AddRange(HairStatesUnder(word).Select(Joaat.Hash));
        return result;
    }

    public static PedSet? Of(ModelWardrobes wardrobes, WardrobeModel model)
    {
        var listed = wardrobes.Outfits(model.Id);
        var all = listed.Select(v => (Id: v, Listed: true)).Concat(wardrobes.Variations(model.Id).Where(v => !listed.Contains(v)).Select(v => (Id: v, Listed: false))).ToList();
        if (all.Count == 0) return null;
        var outfits = new List<PedSetOutfit>();
        var parts = new List<PedSetPart>();
        foreach (var (id, isListed) in all)
        {
            var worn = wardrobes.Wear(model.Id, id);
            int oi = outfits.Count;
            var main = worn.Select(p => SlotOf(p.Entry.Name) is "full" or "outer" or "top" or "bottom" ? ItemWord(p.Entry.Name) : null).OfType<string>().Distinct().ToList();
            outfits.Add(new PedSetOutfit(id, isListed, main.Count > 0 ? string.Join(", ", main) : $"variation {id:x8}", worn.Count));
            foreach (var w in worn)
            {
                var part = parts.Find(p => ReferenceEquals(p.Entry, w.Entry));
                if (part is null)
                {
                    string slot = SlotOf(w.Entry.Name);
                    parts.Add(part = new PedSetPart(KindOf(slot), slot, w.Entry, []));
                }
                var variant = part.Variants.Find(v => v.Preset == w.Preset && v.Tone == w.Tone && v.Albedo == w.Albedo && v.Material == w.Material);
                if (variant is null) part.Variants.Add(variant = new PedSetVariant(w.Preset, w.Tone, w.Albedo, w.Material, w.Category, []));
                if (!variant.Outfits.Contains(oi)) variant.Outfits.Add(oi);
            }
        }
        parts.Sort((a, b) =>
        {
            int c = Array.IndexOf(Kinds, a.Kind).CompareTo(Array.IndexOf(Kinds, b.Kind));
            if (c == 0) c = string.CompareOrdinal(a.Slot, b.Slot);
            return c != 0 ? c : string.CompareOrdinal(a.Drawable, b.Drawable);
        });
        return new PedSet(model, outfits, parts);
    }

    public static Dictionary<string, List<(WardrobeModel Model, uint Outfit)>> Users(ModelWardrobes wardrobes, Func<string, bool> wanted)
    {
        var result = new Dictionary<string, List<(WardrobeModel, uint)>>(StringComparer.OrdinalIgnoreCase);
        var found = new System.Collections.Concurrent.ConcurrentBag<(string, WardrobeModel, uint)>();
        Parallel.ForEach(wardrobes.Models, model =>
        {
            foreach (uint id in wardrobes.Outfits(model.Id).Concat(wardrobes.Variations(model.Id)).Distinct())
                foreach (var p in wardrobes.Wear(model.Id, id))
                    if (wanted(p.Entry.Name)) found.Add((p.Entry.Name, model, id));
        });
        foreach (var (name, model, id) in found.OrderBy(f => f.Item2.Label, StringComparer.Ordinal).ThenBy(f => f.Item3))
        {
            if (!result.TryGetValue(name, out var list)) result[name] = list = [];
            if (!list.Exists(x => x.Item1.Id == model.Id && x.Item2 == id)) list.Add((model, id));
        }
        return result;
    }
}
