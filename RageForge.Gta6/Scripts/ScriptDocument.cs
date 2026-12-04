/* RAGEFORGE - Script Document */

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using RageForge.Gta6.Names;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Scripts;

public sealed record ScriptDocumentStats(string Root, int Elements, int Attributes, int NamesResolved, int NamesTotal, int StringsResolved, int StringsTotal);

public static class ScriptDocument
{
    public const uint Document = 0xde396fe2;
    public const uint ElementList = 0x2260b8be;
    public const uint AttributeStruct = 0x85b4c631;
    public const uint VectorList = 0xd54b8545;
    public static readonly uint ElementName = FieldNames.Hash("name");
    public const uint FirstChild = 0x01296aed;
    public const uint NextSibling = 0x881bf649;
    public const uint Parent = 0xd89231bd;
    public const uint FirstAttribute = 0x03341d59;
    public const uint AttributeCount = 0x79661755;
    public const uint AttributeType = 0x2a8e416f;
    public const uint AttributeValue = 0x93bab68e;
    public const uint AttributeText = 0x817ed7a4;
    public const uint VectorX = 0x80950108;
    public const uint VectorY = 0x9303a5e5;
    public const uint VectorZ = 0xb6606c9e;
    private const ulong None = 0xffff;

    private static JsonNode? F(JsonNode? node, uint hash) => node?[FieldNames.Of(hash)];

    private static ulong? N(JsonNode? node, uint hash) => MetaJson.Integer(F(node, hash)) is { } v ? (ulong)v : null;

    private static bool IsXmlName(string n) =>
        n.Length > 0 && (char.IsAsciiLetter(n[0]) || n[0] == '_') && n.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    private static string Float(ulong bits)
    {
        float f = BitConverter.UInt32BitsToSingle((uint)bits);
        return f == MathF.Floor(f) && MathF.Abs(f) < 1e7f ? f.ToString("0.0", CultureInfo.InvariantCulture) : f.ToString("R", CultureInfo.InvariantCulture);
    }

    public static (string Xml, ScriptDocumentStats Stats)? ToXml(PsoFile pso)
    {
        var json = new MetaJson(pso);
        var doc = json.All(Document).FirstOrDefault();
        return doc is null ? null : ToXml(doc);
    }

    public static (string Xml, ScriptDocumentStats Stats)? ToXml(JsonObject doc)
    {
        if (F(doc, ElementList) is not JsonArray elements) return null;
        var attributes = doc.Select(p => p.Value).OfType<JsonArray>().FirstOrDefault(a => a.Count > 0 && a[0]?["_struct"]?.GetValue<string>() == MetaJson.Hex(AttributeStruct)) ?? [];
        var vectors = F(doc, VectorList) as JsonArray ?? [];
        int namesResolved = 0, namesTotal = 0, stringsResolved = 0, stringsTotal = 0;
        string root = "";
        string Tag(uint h)
        {
            namesTotal++;
            if (NameDictionary.Current.Lookup(h, NameContext.Field) is { } n && IsXmlName(n)) { namesResolved++; return n; }
            return $"_{h:x8}";
        }
        string Value(JsonNode? a)
        {
            ulong v = N(a, AttributeValue) ?? 0;
            uint text = (uint)(N(a, AttributeText) ?? 0);
            switch (N(a, AttributeType) ?? 0)
            {
                case 1:
                    return v < (ulong)vectors.Count && vectors[(int)v] is { } vec
                        ? string.Join(", ", new[] { VectorX, VectorY, VectorZ }.Select(k => Float((uint)(N(vec, k) ?? 0))))
                        : $"#{text:x8}";
                case 2: return Float(v);
                case 3: return ((int)(uint)v).ToString(CultureInfo.InvariantCulture);
                case 4: return v != 0 ? "true" : "false";
                case 5:
                    stringsTotal++;
                    if (text == 0) return "";
                    if (NameDictionary.Current.Lookup(text) is { } s) { stringsResolved++; return s; }
                    return $"#{text:x8}";
                case var t: return $"#{text:x8} (type {t})";
            }
        }
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        int start = 0;
        for (int i = 0; i < elements.Count; i++)
            if (N(elements[i], Parent) == None) { start = i; break; }
        var stack = new Stack<(int Index, int Depth, string? Closing)>();
        stack.Push((start, 0, null));
        int guard = 0;
        while (stack.Count > 0 && guard++ <= 4 * elements.Count + 8)
        {
            var (i, depth, closing) = stack.Pop();
            string pad = new(' ', 2 * depth);
            if (closing is not null) { sb.Append(pad).Append("</").Append(closing).Append(">\n"); continue; }
            if (i < 0 || i >= elements.Count) continue;
            var e = elements[i];
            string name = Tag((uint)(N(e, ElementName) ?? 0));
            if (depth == 0) root = name;
            sb.Append(pad).Append('<').Append(name);
            ulong first = N(e, FirstAttribute) ?? None, count = N(e, AttributeCount) ?? 0;
            if (first != None)
                for (ulong k = 0; k < count && first + k < (ulong)attributes.Count; k++)
                {
                    var a = attributes[(int)(first + k)];
                    sb.Append(' ').Append(Tag((uint)(N(a, ElementName) ?? 0))).Append("=\"").Append(Text.RbfDocument.Escape(Value(a))).Append('"');
                }
            ulong child = N(e, FirstChild) ?? None, next = N(e, NextSibling) ?? None;
            if (depth > 0 && next != None) stack.Push(((int)next, depth, null));
            if (child == None) sb.Append("/>\n");
            else
            {
                sb.Append(">\n");
                stack.Push((i, depth, name));
                stack.Push(((int)child, depth + 1, null));
            }
        }
        return (sb.ToString(), new ScriptDocumentStats(root, elements.Count, attributes.Count, namesResolved, namesTotal, stringsResolved, stringsTotal));
    }
}
