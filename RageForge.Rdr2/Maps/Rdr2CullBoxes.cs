/* RAGEFORGE - RDR2 Map Data Cull Boxes */

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace RageForge.Rdr2.Maps;

public sealed record Rdr2CullBox(string Name, Vector3 Min, Vector3 Max, IReadOnlyList<uint> Containers, bool Enabled)
{
    public bool Contains(Vector3 p) =>
        p.X >= Min.X && p.X <= Max.X && p.Y >= Min.Y && p.Y <= Max.Y && p.Z >= Min.Z && p.Z <= Max.Z;
}

public static class Rdr2CullBoxes
{
    public const string FileName = @"data\mapdatacullboxes_new.meta";

    public static List<Rdr2CullBox> Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        var boxes = new List<Rdr2CullBox>();
        foreach (var item in doc.Root?.Element("entries")?.Elements("Item") ?? [])
        {
            var aabb = item.Element("aabb");
            var containers = new List<uint>();
            foreach (var word in ((string?)item.Element("culledContainerHashes") ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                if (uint.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint hash))
                    containers.Add(hash);
            boxes.Add(new Rdr2CullBox(
                (string?)item.Element("name") ?? string.Empty,
                Corner(aabb?.Element("min")),
                Corner(aabb?.Element("max")),
                containers,
                string.Equals(item.Element("bEnabled")?.Attribute("value")?.Value, "true", StringComparison.OrdinalIgnoreCase)));
        }
        return boxes;
    }

    private static Vector3 Corner(XElement? e) => new(Axis(e, "x"), Axis(e, "y"), Axis(e, "z"));

    private static float Axis(XElement? e, string name) =>
        float.TryParse(e?.Attribute(name)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;

    public static List<Rdr2CullBox> Load(IReadOnlyDictionary<string, Rdr2File> dataFiles)
    {
        if (!dataFiles.TryGetValue(FileName, out var file)) return [];
        try
        {
            return Parse(Encoding.UTF8.GetString(file.Read()).TrimStart('﻿'));
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException or NotSupportedException)
        {
            return [];
        }
    }

    public static HashSet<uint> Culled(IEnumerable<Rdr2CullBox> boxes, Vector3 eye)
    {
        var culled = new HashSet<uint>();
        foreach (var box in boxes)
            if (box.Enabled && box.Contains(eye))
                culled.UnionWith(box.Containers);
        return culled;
    }
}
