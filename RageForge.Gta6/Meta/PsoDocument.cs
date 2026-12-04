/* RAGEFORGE - PSO Document */

using System.Globalization;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Names;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Meta;

public static class PsoDocument
{
    public static string Field(uint hash) =>
        FieldNames.IsKnown(hash) ? FieldNames.Of(hash) : NameDictionary.Current.Lookup(hash, NameContext.Field) is { Length: > 0 } n ? n : MetaJson.Hex(hash);

    public static string? EnumName(IReadOnlyDictionary<uint, PsoEnum> enums, uint enumHash, long value)
    {
        if (!enums.TryGetValue(enumHash, out var e)) return null;
        foreach (var v in e.Values)
            if (v.Value == value) return NameDictionary.Current.Lookup(v.Name, NameContext.Field) ?? MetaJson.Hex(v.Name);
        return null;
    }

    public static JsonObject EnumsJson(IEnumerable<PsoEnum> enums, bool wide)
    {
        var map = new JsonObject();
        foreach (var e in enums.OrderBy(e => e.Hash64))
        {
            var list = new JsonArray();
            foreach (var v in e.Values)
            {
                var item = new JsonObject { ["value"] = v.Value, ["hash"] = MetaJson.Hex(v.Name) };
                if (NameDictionary.Current.Lookup(v.Name, NameContext.Field) is { } n) item["name"] = n;
                list.Add(item);
            }
            map[wide ? e.Hash64.ToString("x16", CultureInfo.InvariantCulture) : MetaJson.Hex(e.Hash)] = list;
        }
        return map;
    }

    public static JsonObject? ToJson(byte[] data)
    {
        if (PsoFile.Parse(data) is { } pso) return ToJson(pso);
        return LegacyPso.Parse(data)?.ToJson() is { } legacy ? Named(legacy) : null;
    }

    public static JsonObject ToJson(PsoFile pso)
    {
        var json = new MetaJson(pso);
        string Key(uint h) => pso.StructHashes64.TryGetValue(h, out var w) ? w.ToString("x16", CultureInfo.InvariantCulture) : MetaJson.Hex(h);
        var objects = new JsonObject();
        foreach (uint h in pso.Blocks.Select(b => b.Hash).Where(pso.Structs.ContainsKey).Distinct().Order())
        {
            var list = new JsonArray();
            foreach (var o in json.All(h)) list.Add(o);
            if (list.Count > 0) objects[Key(h)] = list;
        }
        JsonObject? root = null;
        if (pso.RootBlock is { } r && pso.Blocks[r - 1] is { Offset: >= 0 } b && json.Object(b.Hash, b.Offset) is { } node)
        {
            node["_struct"] = Key(b.Hash);
            root = node;
        }
        var doc = new JsonObject { ["format"] = "little-endian", ["root"] = root, ["objects"] = objects };
        if (pso.Enums.Count > 0) doc["enums"] = EnumsJson(pso.Enums.Values, true);
        return Named(doc);
    }

    public static JsonObject MetaSchema(MetaReader meta)
    {
        var schema = new JsonObject();
        foreach (var s in meta.Structs.OrderBy(s => s.Name))
        {
            var item = new JsonObject
            {
                ["size"] = s.Size,
                ["count"] = meta.Count(s.Name),
                ["members"] = new JsonArray([.. s.Members.Select(m => (JsonNode)$"{m.Name:x8}:{m.Type & 0xff:x2}:{m.Reference:x8}")]),
            };
            if (NameDictionary.Current.Lookup(s.Name, NameContext.Field) is { } n) item["name"] = n;
            schema[MetaJson.Hex(s.Name)] = item;
        }
        return schema;
    }

    public static JsonObject MetaDump(MetaReader meta, bool instances, int cap = 100_000)
    {
        var json = new MetaJson(meta);
        var roots = new JsonArray();
        if (meta.RootBlock() is var (h, at) && json.Object(h, at) is { } root) roots.Add(root);
        var doc = new JsonObject { ["schema"] = MetaSchema(meta), ["roots"] = roots };
        var enums = PlacementSchema.Enums(meta.Resource);
        if (enums.Count > 0)
        {
            var e = new JsonObject();
            foreach (var en in enums.OrderBy(x => x.Name))
            {
                var values = new JsonObject();
                foreach (var (name, value) in en.Values.OrderBy(v => v.Value))
                    values[NameDictionary.Current.Lookup(name, NameContext.Field) ?? MetaJson.Hex(name)] = value;
                e[MetaJson.Hex(en.Name)] = values;
            }
            doc["enums"] = e;
        }
        if (instances)
        {
            var all = new JsonObject();
            foreach (var s in meta.Structs.Where(s => s.Name >= 0x100).OrderBy(s => s.Name))
            {
                var list = new JsonArray();
                foreach (var o in json.Objects(s.Name).Take(cap))
                    if (json.Object(s.Name, o) is { } node) list.Add(node);
                if (list.Count > 0) all[MetaJson.Hex(s.Name)] = list;
            }
            doc["instances"] = all;
        }
        return Named(doc);
    }

    public static bool IsMeta(RageResource r) => r.Sys.Length > 0x15 && r.Sys.AsSpan(0x10, 5).SequenceEqual("0DRPz"u8);

    public static JsonObject Named(JsonObject doc)
    {
        Rename(doc);
        return doc;
    }

    private static void Rename(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                bool instance = o.ContainsKey("_struct");
                foreach (var key in o.Select(p => p.Key).ToList())
                {
                    var child = o[key];
                    Rename(child);
                    if (instance && key.Length == 8 && uint.TryParse(key, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint h)
                        && NameDictionary.Current.Lookup(h, NameContext.Field) is { Length: > 0 } name && !o.ContainsKey(name))
                    {
                        o.Remove(key);
                        o[name] = child;
                    }
                }
                if (o["_struct"] is JsonValue sv && sv.TryGetValue<string>(out var sh) && sh.Length >= 8
                    && uint.TryParse(sh[^8..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint s)
                    && NameDictionary.Current.Lookup(s, NameContext.Field) is { Length: > 0 } sn)
                    o["_struct_name"] = sn;
                break;
            case JsonArray a:
                foreach (var item in a) Rename(item);
                break;
        }
    }
}
