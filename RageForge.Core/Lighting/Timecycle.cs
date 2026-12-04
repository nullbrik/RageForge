/* RAGEFORGE - Timecycle */

using System.Globalization;
using System.Numerics;
using System.Xml;

namespace RageForge.Core.Lighting;

public sealed class Timecycle
{
    public static readonly IReadOnlyList<float> DefaultHours = [0, 5, 6, 7, 10, 12, 16, 17, 18, 19, 20, 21, 22];

    private readonly Dictionary<string, float[]> _values;
    private readonly IReadOnlyList<float> _hours;
    private Dictionary<string, float> _highLevel = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, (float[] Times, float[] Values)> _overrides = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<bool> _quartic = [];

    public float? HighLevel(string name) => _highLevel.TryGetValue(name, out float v) ? v : null;

    private Timecycle(string name, Dictionary<string, float[]> values, IReadOnlyList<float> hours)
    {
        Name = name;
        _values = values;
        _hours = hours;
    }

    public string Name { get; private init; }

    public IReadOnlyList<float> Hours => _hours;

    public IEnumerable<string> Variables => _values.Keys.Union(_overrides.Keys, StringComparer.OrdinalIgnoreCase);

    public Timecycle With(string name, IReadOnlyDictionary<string, (float[] Times, float[] Values)> overrides, IReadOnlyDictionary<string, float>? highLevel = null)
    {
        var merged = new Dictionary<string, (float[], float[])>(_overrides, StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in overrides) merged[k] = v;
        var levels = new Dictionary<string, float>(_highLevel, StringComparer.OrdinalIgnoreCase);
        if (highLevel is not null)
            foreach (var (k, v) in highLevel) levels[k] = v;
        return new Timecycle(name, _values, _hours) { _highLevel = levels, _overrides = merged, _quartic = _quartic };
    }

    public Timecycle WithEasing(IReadOnlyList<string> easing) =>
        new(Name, _values, _hours) { _highLevel = _highLevel, _overrides = _overrides, _quartic = [.. easing.Select(e => e.Contains("QUARTIC", StringComparison.OrdinalIgnoreCase) && e.Contains("INOUT", StringComparison.OrdinalIgnoreCase))] };

    public static IReadOnlyList<(float Hour, string Easing)> ReadSamples(byte[] timeXml)
    {
        var doc = Load(timeXml);
        var samples = new List<(float, string)>();
        foreach (var sample in doc.GetElementsByTagName("sample").OfType<XmlElement>())
            if (float.TryParse(sample.GetAttribute("hour"), NumberStyles.Float, CultureInfo.InvariantCulture, out float h))
                samples.Add((h, sample.GetAttribute("interpolation_type") is { Length: > 0 } e ? e : "EASE_LINEAR_IN"));
        return samples;
    }

    public static float Ease(float t, bool quartic) => !quartic ? t : t < 0.5f ? 8 * t * t * t * t : 1 - 8 * MathF.Pow(1 - t, 4);

    private static float Curve(float[] times, float[] values, double hour)
    {
        if (values.Length == 0) return 0f;
        if (values.Length == 1 || times.Length < values.Length) return values[0];
        float x = (float)((((hour % 24) + 24) % 24) / 24);
        if (x <= times[0]) return values[0];
        for (int k = 0; k + 1 < values.Length; k++)
            if (x <= times[k + 1])
            {
                float span = times[k + 1] - times[k];
                float t = span > 0 ? (x - times[k]) / span : 0;
                return values[k] + (values[k + 1] - values[k]) * t;
            }
        return values[^1];
    }

    public static IReadOnlyList<float> ReadHours(byte[] timeXml)
    {
        var doc = Load(timeXml);
        var hours = new List<float>();
        foreach (var sample in doc.GetElementsByTagName("sample").OfType<XmlElement>())
            if (float.TryParse(sample.GetAttribute("hour"), NumberStyles.Float, CultureInfo.InvariantCulture, out float h))
                hours.Add(h);
        return hours.Count > 0 ? hours : DefaultHours;
    }

    public static Timecycle Read(byte[] xml, IReadOnlyList<float>? hours = null)
    {
        var doc = Load(xml);
        var cycle = doc.DocumentElement?.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.Name == "cycle")
            ?? throw new InvalidDataException("no timecycle cycle.");
        var region = cycle.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.Name == "region" && e.GetAttribute("name") == "GLOBAL")
            ?? cycle.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.Name == "region")
            ?? throw new InvalidDataException("no timecycle region.");
        var values = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in region.ChildNodes.OfType<XmlElement>())
        {
            var parts = e.InnerText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var numbers = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]);
            values[e.Name] = numbers;
        }
        var highLevel = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        if (doc.GetElementsByTagName("High_Level_Vars").OfType<XmlElement>().FirstOrDefault() is { } high)
            foreach (var e in high.ChildNodes.OfType<XmlElement>())
                if (float.TryParse(e.InnerText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                    highLevel[e.Name] = v;
        return new Timecycle(cycle.GetAttribute("name"), values, hours ?? DefaultHours) { _highLevel = highLevel };
    }

    public float Value(string name, double hour)
    {
        if (_overrides.TryGetValue(name, out var curve)) return Curve(curve.Times, curve.Values, hour);
        if (!_values.TryGetValue(name, out var samples) || samples.Length == 0) return 0f;
        int count = Math.Min(samples.Length, _hours.Count);
        if (count < 2) return samples[0];
        double h = ((hour % 24) + 24) % 24;
        int at = count - 1;
        for (int k = 0; k < count - 1; k++)
            if (h >= _hours[k] && h < _hours[k + 1])
            {
                at = k;
                break;
            }
        int next = (at + 1) % count;
        double start = _hours[at], end = next == 0 ? _hours[0] + 24 : _hours[next];
        double x = h < start ? h + 24 : h;
        float t = end > start ? (float)Math.Clamp((x - start) / (end - start), 0, 1) : 0f;
        t = Ease(t, at < _quartic.Count && _quartic[at]);
        return samples[at] + (samples[next] - samples[at]) * t;
    }

    public Vector3 Colour(string prefix, double hour) => Colour(prefix + "_r", prefix + "_g", prefix + "_b", hour);

    public Vector3 Colour(string r, string g, string b, double hour) => new(Value(r, hour), Value(g, hour), Value(b, hour));

    public bool Has(string name) => _values.ContainsKey(name) || _overrides.ContainsKey(name);

    private static XmlDocument Load(byte[] xml)
    {
        var doc = new XmlDocument();
        using var stream = new MemoryStream(xml);
        doc.Load(stream);
        return doc;
    }
}
