/* RAGEFORGE - Dispatch Speech Grammars */

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RageForge.Core.Hashing;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Audio;

public sealed record GrammarSlot(string Key, string Name, bool Flag, int Param, string? Extra);

public sealed record GrammarPart(string Kind, string? Text, string? Slot, string? SlotName);

public sealed record GrammarLine(string Template, List<GrammarPart> Parts, List<string> RequiredSlots);

public sealed record GrammarLookup(string Key, string? KeyName, uint Line);

public sealed record GrammarRule(string Key, string Name, bool IsLookup, List<GrammarLine> Lines, List<GrammarLookup> Lookup);

public sealed record DispatchGrammar(string Entry, ulong Offset, List<GrammarSlot> Slots, List<string> RootEvents, List<GrammarRule> Rules, List<GrammarLine> GlobalLines)
{
    public int Templates => Rules.Sum(r => r.Lines.Count) + GlobalLines.Count;
    public int Parts => Rules.SelectMany(r => r.Lines).Concat(GlobalLines).Sum(l => l.Parts.Count);
    public int LookupEntries => Rules.Sum(r => r.Lookup.Count);
    public int LookupResolved => Rules.Sum(r => r.Lookup.Count(x => x.KeyName is not null));
}

public static class DispatchGrammars
{
    public const uint Root = 0x32fe_61ed;
    private const uint FieldSlots = 0x37b7_cb6e;
    private const uint FieldRules = 0x36df_050a;
    private const uint FieldRootEvents = 0x0d82_6399;
    private const uint FieldGlobalLines = 0xdb2e_7e0d;
    private const uint SlotName = 0x5aa5_9cd2;
    private const uint SlotFlag = 0xefeb_7523;
    private const uint SlotParam = 0x5390_4484;
    private const uint SlotExtra = 0xd754_4b5e;
    private const uint RuleIsLookup = 0x62a5_1887;
    private const uint RuleName = 0xacec_22be;
    private const uint RuleLines = 0x40b6_e5b9;
    private const uint RuleLookupMap = 0xb8e8_3cac;
    private const uint LineParts = 0x7eaf_720a;
    private const uint LineRequired = 0xf084_b8be;
    private const uint PartText = 0x2e02_6272;
    private const uint PartSlot = 0x7ebe_7eb6;

    private static JsonNode? Get(JsonNode? o, uint h) => o is JsonObject j ? j[FieldNames.Of(h)] : null;
    private static string Str(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : "";
    private static bool Bool(JsonNode? n) => n is JsonValue v && (v.GetValueKind() == JsonValueKind.True || (MetaJson.Integer(v) ?? 0) != 0);
    private static string H(uint v) => v.ToString("x8");

    private static GrammarLine Line(JsonNode? v, Dictionary<uint, string> slotNames)
    {
        var parts = new List<GrammarPart>();
        var sb = new StringBuilder();
        foreach (var pv in MetaJson.Items(Get(v, LineParts)))
        {
            string text = Str(Get(pv, PartText));
            uint sh = MetaJson.U(Get(pv, PartSlot)) ?? 0;
            if (sh != 0)
            {
                string? name = slotNames.GetValueOrDefault(sh);
                sb.Append('{').Append(name ?? H(sh)).Append('}');
                parts.Add(new GrammarPart("slot", null, H(sh), name));
            }
            if (text.Length > 0)
            {
                sb.Append(text);
                parts.Add(new GrammarPart("literal", text, null, null));
            }
        }
        var required = MetaJson.Items(Get(v, LineRequired)).Select(MetaJson.U).Where(x => x is not null).Select(x => slotNames.GetValueOrDefault(x!.Value) ?? H(x!.Value)).ToList();
        return new GrammarLine(sb.ToString(), parts, required);
    }

    public static DispatchGrammar? Decode(PsoFile pso, string entry, ulong offset)
    {
        if (!pso.Structs.ContainsKey(Root)) return null;
        var root = new MetaJson(pso).All(Root).FirstOrDefault();
        if (root is null) return null;
        var slots = new List<GrammarSlot>();
        var slotNames = new Dictionary<uint, string>();
        var dict = new Dictionary<uint, string>();
        foreach (var e in MetaJson.Items(root[FieldNames.Of(FieldSlots)]))
        {
            uint key = MetaJson.U(e?["key"]) ?? 0;
            var val = e?["value"];
            if (val is null) continue;
            string name = Str(Get(val, SlotName));
            uint extra = MetaJson.U(Get(val, SlotExtra)) ?? 0;
            if (name.Length > 0)
            {
                slotNames[key] = name;
                dict.TryAdd(Joaat.Hash(name), name);
            }
            slots.Add(new GrammarSlot(H(key), name, Bool(Get(val, SlotFlag)), (int)(MetaJson.Integer(Get(val, SlotParam)) ?? -1), extra != 0 ? H(extra) : null));
        }
        slots = [.. slots.OrderBy(s => s.Name, StringComparer.Ordinal).ThenBy(s => s.Key, StringComparer.Ordinal)];
        var events = MetaJson.Items(root[FieldNames.Of(FieldRootEvents)]).Select(Str).Where(s => s.Length > 0).ToList();
        foreach (var ev in events) dict.TryAdd(Joaat.Hash(ev), ev);
        var raw = MetaJson.Items(root[FieldNames.Of(FieldRules)]).ToList();
        foreach (var e in raw)
        {
            uint key = MetaJson.U(e?["key"]) ?? 0;
            string name = Str(Get(e?["value"], RuleName));
            if (name.Length == 0) continue;
            slotNames.TryAdd(key, name);
            dict.TryAdd(Joaat.Hash(name), name);
        }
        var rules = new List<GrammarRule>();
        foreach (var e in raw)
        {
            uint key = MetaJson.U(e?["key"]) ?? 0;
            var val = e?["value"];
            if (val is null) continue;
            var lines = MetaJson.Items(Get(val, RuleLines)).Select(l => Line(l, slotNames)).ToList();
            foreach (var l in lines)
            {
                string t = l.Template.Trim();
                if (t.Length > 0 && !t.Contains('{')) dict.TryAdd(Joaat.Hash(t), t);
            }
            var lookup = MetaJson.Items(Get(val, RuleLookupMap))
                .Select(m => (Key: MetaJson.U(Get(m, MetaJson.MapKey)) ?? 0, Line: MetaJson.U(Get(m, MetaJson.MapValue)) ?? 0))
                .OrderBy(x => x.Line).ThenBy(x => x.Key)
                .Select(x => new GrammarLookup(H(x.Key), null, x.Line)).ToList();
            rules.Add(new GrammarRule(H(key), Str(Get(val, RuleName)), Bool(Get(val, RuleIsLookup)), lines, lookup));
        }
        rules = [.. rules.Select(r => r with { Lookup = [.. r.Lookup.Select(x => x with { KeyName = dict.GetValueOrDefault(AudioWorkspace.ParseHex(x.Key)) })] })
            .OrderBy(r => r.IsLookup).ThenBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.Key, StringComparer.Ordinal)];
        var global = MetaJson.Items(root[FieldNames.Of(FieldGlobalLines)]).Select(l => Line(l, slotNames)).ToList();
        return new DispatchGrammar(entry, offset, slots, events, rules, global);
    }
}
