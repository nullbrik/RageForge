/* RAGEFORGE - Environment Documents */

using System.Globalization;
using System.Text;
using System.Xml;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public sealed record EnvironmentDocument(string Source, string Root, XmlDocument Document, byte[] Data, ulong Offset, int Part);

public static class EnvironmentDocuments
{
    public static List<EnvironmentDocument> Load(IReadOnlyList<IndexEntry> index, string gameRoot, string archive = Timecycles.CommonArchive, Func<string, bool>? keep = null)
    {
        var result = new List<EnvironmentDocument>();
        var gate = new Lock();
        var entries = index.Where(e => e.Kind == Carve.ResourceKind.Xml && e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase)).ToList();
        Parallel.ForEach(entries, e =>
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(gameRoot, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return; }
            int n = 0;
            foreach (var part in Timecycles.Documents(data))
            {
                var doc = new XmlDocument();
                try
                {
                    using var stream = new MemoryStream(part);
                    doc.Load(stream);
                }
                catch (XmlException) { continue; }
                if (doc.DocumentElement is not { } root || keep is not null && !keep(root.Name)) { n++; continue; }
                var item = new EnvironmentDocument(n == 0 ? e.Display : $"{e.Display}#{n}", root.Name, doc, part, e.Offset, n);
                n++;
                lock (gate) result.Add(item);
            }
        });
        result.Sort((a, b) => a.Offset != b.Offset ? a.Offset.CompareTo(b.Offset) : a.Part.CompareTo(b.Part));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return [.. result.Where(d => seen.Add(d.Root + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(d.Data).Trim())))))];
    }

    public static IEnumerable<XmlElement> Children(XmlNode? n) => n is null ? [] : n.ChildNodes.OfType<XmlElement>();

    public static IEnumerable<XmlElement> Items(XmlNode? n) => Children(n).Where(c => c.Name.Equals("Item", StringComparison.OrdinalIgnoreCase));

    public static XmlElement? Child(XmlNode? n, string name) =>
        Children(n).FirstOrDefault(c => c.Name == name) ?? Children(n).FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static string Str(XmlNode? n, string name) => Child(n, name) is { } c ? (c.GetAttribute("value") is { Length: > 0 } v ? v : c.InnerText.Trim()) : "";

    public static float Float(XmlNode? n, string name, float fallback = 0f) =>
        float.TryParse(Str(n, name).TrimEnd('f'), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

    public static float? FloatOrNull(XmlNode? n, string name) =>
        float.TryParse(Str(n, name).TrimEnd('f'), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : null;

    public static uint UInt(XmlNode? n, string name)
    {
        string t = Str(n, name);
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(t.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint h)) return h;
        if (uint.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v)) return v;
        return float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && f >= 0 ? (uint)f : 0;
    }

    public static int Int(XmlNode? n, string name) =>
        int.TryParse(Str(n, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : (int)Float(n, name);

    public static bool Bool(XmlNode? n, string name) => Str(n, name) is var t && (t.Equals("true", StringComparison.OrdinalIgnoreCase) || t == "1");

    public static float Attr(XmlElement? e, string name, float fallback = 0f) =>
        e is not null && float.TryParse(e.GetAttribute(name).TrimEnd('f'), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

    public static System.Numerics.Vector2 Vec2(XmlNode? n, string name) => Child(n, name) is { } c ? new(Attr(c, "x"), Attr(c, "y")) : default;

    public static System.Numerics.Vector3 Vec3(XmlNode? n, string name) => Child(n, name) is { } c ? new(Attr(c, "x"), Attr(c, "y"), Attr(c, "z")) : default;

    public static System.Numerics.Vector4 Vec4(XmlNode? n, string name) => Child(n, name) is { } c ? new(Attr(c, "x"), Attr(c, "y"), Attr(c, "z"), Attr(c, "w")) : default;

    public static float[] Numbers(string text)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var list = new List<float>(parts.Length);
        foreach (var p in parts)
            if (float.TryParse(p.TrimEnd('f', ','), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) list.Add(v);
        return [.. list];
    }

    public static System.Numerics.Vector2[] Pairs(string text)
    {
        var n = Numbers(text);
        var result = new System.Numerics.Vector2[n.Length / 2];
        for (int i = 0; i < result.Length; i++) result[i] = new(n[2 * i], n[2 * i + 1]);
        return result;
    }

    public static float Curve(IReadOnlyList<System.Numerics.Vector2> points, float t)
    {
        if (points.Count == 0) return 0f;
        if (points.Count == 1 || t <= points[0].X) return points[0].Y;
        if (t >= points[^1].X) return points[^1].Y;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            var (a, b) = (points[i], points[i + 1]);
            if (t < a.X || t > b.X) continue;
            float span = b.X - a.X;
            return span < 1e-9f ? a.Y : a.Y + (b.Y - a.Y) * (t - a.X) / span;
        }
        return points[^1].Y;
    }

    public static void WriteJson(System.Text.Json.Utf8JsonWriter w, XmlElement e)
    {
        var kids = Children(e).ToList();
        var attrs = e.Attributes.Cast<XmlAttribute>().ToList();
        string text = kids.Count == 0 ? e.InnerText.Trim() : "";
        if (kids.Count == 0 && attrs.Count == 0)
        {
            w.WriteStringValue(text);
            return;
        }
        if (kids.Count == 0 && attrs.Count == 1 && attrs[0].Name == "value")
        {
            if (double.TryParse(attrs[0].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d)) w.WriteNumberValue(d);
            else w.WriteStringValue(attrs[0].Value);
            return;
        }
        bool list = kids.Count > 0 && kids.All(k => k.Name.Equals("Item", StringComparison.OrdinalIgnoreCase)) && attrs.All(a => a.Name == "type");
        if (list)
        {
            w.WriteStartArray();
            foreach (var k in kids) WriteJson(w, k);
            w.WriteEndArray();
            return;
        }
        w.WriteStartObject();
        foreach (var a in attrs)
        {
            if (double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d)) w.WriteNumber(a.Name, d);
            else w.WriteString(a.Name, a.Value);
        }
        if (text.Length > 0) w.WriteString("_text", text);
        foreach (var g in kids.GroupBy(k => k.Name))
        {
            w.WritePropertyName(g.Key);
            if (g.Count() == 1) WriteJson(w, g.First());
            else
            {
                w.WriteStartArray();
                foreach (var k in g) WriteJson(w, k);
                w.WriteEndArray();
            }
        }
        w.WriteEndObject();
    }

    public static string ToJson(XmlElement e)
    {
        using var ms = new MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(ms, new System.Text.Json.JsonWriterOptions { Indented = true }))
            WriteJson(w, e);
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
