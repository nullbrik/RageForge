/* RAGEFORGE - GTA VI Timecycles */

using System.Globalization;
using System.Text;
using System.Xml;
using RageForge.Core.Lighting;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public sealed record TimecycleAxis(float[] Times, IReadOnlyDictionary<string, float[]> Values);

public sealed record TimecycleModifier(string Name, IReadOnlyDictionary<string, float> Values, IReadOnlyList<string> Submodifiers, IReadOnlyList<TimecycleAxis> Axes, float? CloudCover);

public sealed record WeatherType(string Name, string? DataName, IReadOnlyList<string> Modifiers);

public sealed class Timecycles
{
    public const string CommonArchive = "common.rpf";
    public const string Reference = "Sunny";

    public static readonly IReadOnlyList<string> ModifierFields =
        ["ModAtmosphere", "ModFetch", "ModHumidity", "ModMisc", "ModNiceness", "ModPrecipitation", "ModTemperature", "ModWind"];

    private static readonly string[] Roots =
        ["time_data", "timecycle_keyframe_data", "timecycle_modifier_data", "CContentsOfWeatherXmlFile"];

    public required IReadOnlyDictionary<string, Timecycle> Cycles { get; init; }
    public IReadOnlyDictionary<string, TimecycleModifier> Modifiers { get; init; } = new Dictionary<string, TimecycleModifier>();
    public IReadOnlyList<WeatherType> WeatherTypes { get; init; } = [];
    public IReadOnlyDictionary<string, string> Indirection { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<(float Hour, string Easing)> Samples { get; init; } = [];

    public Timecycle? Sunny => Cycles.GetValueOrDefault(Reference);

    public static IEnumerable<byte[]> Documents(byte[] data)
    {
        var text = Encoding.UTF8.GetString(data).TrimStart('﻿');
        int at = text.IndexOf("<?xml", StringComparison.Ordinal);
        if (at < 0)
        {
            yield return Encoding.UTF8.GetBytes(text);
            yield break;
        }
        if (text[..at].Trim().Length > 0) yield return Encoding.UTF8.GetBytes(text[..at]);
        while (at >= 0)
        {
            int next = text.IndexOf("<?xml", at + 5, StringComparison.Ordinal);
            yield return Encoding.UTF8.GetBytes(next < 0 ? text[at..] : text[at..next]);
            at = next;
        }
    }

    private static string Text(XmlElement e) => e.GetAttribute("value") is { Length: > 0 } v ? v : e.InnerText.Trim();

    private static float[]? Numbers(string text)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var result = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!float.TryParse(parts[i].TrimEnd('f'), NumberStyles.Float, CultureInfo.InvariantCulture, out result[i])) return null;
        return result;
    }

    private static IEnumerable<XmlElement> Children(XmlNode n) => n.ChildNodes.OfType<XmlElement>();

    private static bool IsLeaf(XmlElement e) => !Children(e).Any();

    public static List<TimecycleModifier> ReadModifiers(XmlDocument doc)
    {
        var result = new List<TimecycleModifier>();
        if (doc.DocumentElement is not { } root) return result;
        foreach (var m in Children(root).Where(c => c.Name == "modifier"))
        {
            var values = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            var subs = new List<string>();
            var axes = new List<TimecycleAxis>();
            float? cloud = null;
            foreach (var c in Children(m))
            {
                if (c.Name == "submodifiers")
                    subs.AddRange(Children(c).Select(Text).Where(t => t.Length > 0));
                else if (c.Name == "axis")
                {
                    var vars = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
                    float[]? times = null;
                    foreach (var v in Children(c))
                        if (Numbers(Text(v)) is { } n)
                        {
                            if (v.Name == "keyframe_t_value") times = n;
                            else if (v.Name != "keyframe_alpha_value") vars[v.Name] = n;
                        }
                    if (times is not null) axes.Add(new TimecycleAxis(times, vars));
                }
                else if (IsLeaf(c))
                {
                    if (Numbers(Text(c)) is { Length: > 0 } n) values[c.Name] = n[0];
                }
                else if (c.Name.Equals("cloud_cover", StringComparison.OrdinalIgnoreCase))
                {
                    float? Get(string name) => Children(c).FirstOrDefault(x => x.Name == name) is { } x && Numbers(Text(x)) is { Length: > 0 } n ? n[0] : null;
                    cloud = Get("output_max") ?? Get("input_max");
                }
            }
            result.Add(new TimecycleModifier(m.GetAttribute("name"), values, subs, axes, cloud));
        }
        return result;
    }

    public static (List<WeatherType> Types, Dictionary<string, string> Indirection) ReadWeathers(XmlDocument doc)
    {
        var types = new List<WeatherType>();
        var indirection = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (doc.DocumentElement is not { } root) return (types, indirection);
        string? Field(XmlElement item, string name) => Children(item).FirstOrDefault(x => x.Name == name) is { } x && Text(x) is { Length: > 0 } t ? t : null;
        foreach (var list in Children(root).Where(c => c.Name == "WeatherTypeIndirectionList"))
            foreach (var item in Children(list))
                if (Field(item, "From") is { } from && Field(item, "To") is { } to) indirection.TryAdd(from, to);
        foreach (var list in Children(root).Where(c => c.Name == "WeatherTypes"))
            foreach (var item in Children(list))
                if (Field(item, "Name") is { } name)
                    types.Add(new WeatherType(name, Field(item, "DataName"), [.. ModifierFields.Select(f => Field(item, f)).OfType<string>()]));
        return (types, indirection);
    }

    public Timecycle? Resolve(string weather)
    {
        var type = WeatherTypes.FirstOrDefault(t => t.Name.Equals(Indirection.GetValueOrDefault(weather) ?? weather, StringComparison.OrdinalIgnoreCase));
        string baseName = type?.DataName ?? weather;
        if (Cycles.GetValueOrDefault(baseName) is not { } cycle) return null;
        if (type is null) return cycle;
        var overrides = new Dictionary<string, (float[], float[])>(StringComparer.OrdinalIgnoreCase);
        float? cloud = cycle.HighLevel("cloud_cover");
        var queue = new Queue<string>(type.Modifiers);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (queue.Count > 0)
        {
            string name = queue.Dequeue();
            if (!seen.Add(name) || !Modifiers.TryGetValue(name, out var m)) continue;
            foreach (var s in m.Submodifiers) queue.Enqueue(s);
            foreach (var (k, v) in m.Values) overrides[k] = ([0f], [v]);
            foreach (var axis in m.Axes)
                foreach (var (k, v) in axis.Values)
                    if (v.Length == axis.Times.Length) overrides[k] = (axis.Times, v);
            if (m.CloudCover is { } c) cloud = c;
        }
        return cycle.With(type.Name, overrides, cloud is { } cc ? new Dictionary<string, float> { ["cloud_cover"] = cc } : null);
    }

    public IReadOnlyDictionary<string, Timecycle> Weathers()
    {
        var result = new Dictionary<string, Timecycle>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in WeatherTypes)
            if (Resolve(t.Name) is { } cycle) result.TryAdd(t.Name, cycle);
        return result;
    }

    public static Timecycles Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var documents = new List<(string Root, XmlDocument Doc, byte[] Data)>();
        foreach (var e in index)
        {
            if (e.Kind != ResourceKind.Xml || !e.Archive.Equals(CommonArchive, StringComparison.OrdinalIgnoreCase)) continue;
            byte[] data;
            try { data = e.ReadAll(Path.Combine(gameRoot, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { continue; }
            string head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 512));
            if (!Roots.Any(r => head.Contains('<' + r, StringComparison.Ordinal)) && !Encoding.UTF8.GetString(data).Contains("<timecycle_modifier_data", StringComparison.Ordinal)) continue;
            foreach (var part in Documents(data))
            {
                var doc = new XmlDocument();
                try
                {
                    using var stream = new MemoryStream(part);
                    doc.Load(stream);
                }
                catch (XmlException) { continue; }
                if (doc.DocumentElement is { } root && Roots.Contains(root.Name)) documents.Add((root.Name, doc, part));
            }
        }
        var samples = documents.Where(d => d.Root == "time_data").Select(d => Timecycle.ReadSamples(d.Data)).FirstOrDefault(s => s.Count >= 2) ?? [];
        IReadOnlyList<float>? hours = samples.Count >= 2 ? [.. samples.Select(s => s.Hour)] : null;
        var cycles = new Dictionary<string, Timecycle>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, _, data) in documents)
        {
            if (root != "timecycle_keyframe_data") continue;
            try
            {
                var cycle = Timecycle.Read(data, hours);
                if (samples.Count >= 2) cycle = cycle.WithEasing([.. samples.Select(s => s.Easing)]);
                cycles.TryAdd(cycle.Name, cycle);
            }
            catch (Exception ex) when (ex is InvalidDataException or XmlException) { }
        }
        var modifiers = new Dictionary<string, TimecycleModifier>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, doc, _) in documents.Where(d => d.Root == "timecycle_modifier_data"))
            foreach (var m in ReadModifiers(doc)) modifiers[m.Name] = m;
        var types = new List<WeatherType>();
        var indirection = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, doc, _) in documents.Where(d => d.Root == "CContentsOfWeatherXmlFile"))
        {
            var (t, i) = ReadWeathers(doc);
            types.AddRange(t);
            foreach (var (k, v) in i) indirection.TryAdd(k, v);
        }
        return new Timecycles { Cycles = cycles, Modifiers = modifiers, WeatherTypes = types, Indirection = indirection, Samples = samples };
    }
}
