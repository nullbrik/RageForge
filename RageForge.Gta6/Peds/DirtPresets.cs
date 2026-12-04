/* RAGEFORGE - Dirt Presets */

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Peds;

public sealed record DirtChannel(int Channel, float Probability);

public sealed record DirtPreset(string Name, IReadOnlyDictionary<string, string> Settings, IReadOnlyDictionary<string, IReadOnlyDictionary<string, float>> Modifiers,
    string? ColourName, (float R, float G, float B)? Colour, string? MaskName, IReadOnlyList<DirtChannel> Mask)
{
    public bool IsBlood => Name.Contains("blood", StringComparison.OrdinalIgnoreCase) || (ColourName?.Contains("blood", StringComparison.OrdinalIgnoreCase) ?? false);

    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (ColourName is not null) parts.Add(Colour is { } c ? $"colour {ColourName} ({c.R:0}, {c.G:0}, {c.B:0})" : $"colour {ColourName}");
            if (MaskName is not null) parts.Add($"mask {MaskName} [{string.Join(", ", Mask.Select(m => $"ch{m.Channel} {m.Probability:0}%"))}]");
            foreach (var (block, values) in Modifiers) parts.Add($"{block}: {string.Join(", ", values.Select(v => $"{v.Key}={v.Value:0.###}"))}");
            foreach (var (k, v) in Settings) parts.Add($"{k}={v}");
            return string.Join("; ", parts);
        }
    }
}

public static partial class DirtPresets
{
    public const string Root = "CGraphicsDefinitionsData";

    [GeneratedRegex("<Item\\s+key=\"([^\"]+)\"\\s+w=\"([^\"]+)\"\\s+x=\"([^\"]+)\"\\s+y=\"([^\"]+)\"\\s+z=\"([^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex CannedColour();

    [GeneratedRegex("<Item key=\"([^\"]+)\">(.*?)\\n    </Item>", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Item();

    [GeneratedRegex("<Probability value=\"([^\"]+)\"\\s*/>\\s*<Channel value=\"([^\"]+)\"\\s*/>", RegexOptions.CultureInvariant)]
    private static partial Regex ChannelEntry();

    [GeneratedRegex("<(\\w+) value=\"([^\"]+)\"\\s*/>", RegexOptions.CultureInvariant)]
    private static partial Regex Value();

    [GeneratedRegex("<(\\w+DirtModifiers)>(.*?)</\\w+DirtModifiers>", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ModifierBlock();

    [GeneratedRegex("<(AlphaMasksLookup|ColorLookup)>([^<]*)</", RegexOptions.CultureInvariant)]
    private static partial Regex Lookup();

    private static string Section(string xml, string name)
    {
        int a = xml.IndexOf($"<{name}>", StringComparison.Ordinal);
        if (a < 0) return string.Empty;
        a += name.Length + 2;
        int b = xml.IndexOf($"</{name}>", a, StringComparison.Ordinal);
        return b < 0 ? string.Empty : xml[a..b];
    }

    private static float Num(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : float.NaN;

    public static List<DirtPreset> Parse(string xml)
    {
        var colours = new Dictionary<string, (float, float, float)>(StringComparer.Ordinal);
        foreach (Match m in CannedColour().Matches(Section(xml, "CannedColors")))
            colours.TryAdd(m.Groups[1].Value, (Num(m.Groups[3].Value), Num(m.Groups[4].Value), Num(m.Groups[5].Value)));
        var masks = new Dictionary<string, List<DirtChannel>>(StringComparer.Ordinal);
        foreach (Match m in Item().Matches(Section(xml, "AlphaChannels")))
            masks.TryAdd(m.Groups[1].Value, [.. ChannelEntry().Matches(m.Groups[2].Value).Select(c => new DirtChannel((int)Num(c.Groups[2].Value), Num(c.Groups[1].Value)))]);
        var result = new List<DirtPreset>();
        foreach (Match m in Item().Matches(Section(xml, "DirtDefinitions")))
        {
            string body = m.Groups[2].Value, rest = body;
            var modifiers = new Dictionary<string, IReadOnlyDictionary<string, float>>(StringComparer.Ordinal);
            foreach (Match b in ModifierBlock().Matches(body))
            {
                modifiers[b.Groups[1].Value] = Value().Matches(b.Groups[2].Value).ToDictionary(x => x.Groups[1].Value, x => Num(x.Groups[2].Value));
                rest = rest.Replace(b.Value, string.Empty, StringComparison.Ordinal);
            }
            var settings = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match v in Value().Matches(rest)) settings[v.Groups[1].Value] = v.Groups[2].Value;
            string? colour = null, mask = null;
            foreach (Match l in Lookup().Matches(body))
                if (l.Groups[1].Value == "ColorLookup") colour = l.Groups[2].Value;
                else mask = l.Groups[2].Value;
            result.Add(new DirtPreset(m.Groups[1].Value, settings, modifiers, colour, colour is not null && colours.TryGetValue(colour, out var c) ? c : null,
                mask, mask is not null && masks.TryGetValue(mask, out var ch) ? ch : []));
        }
        return result;
    }

    public static string? Xml(string root, IReadOnlyList<IndexEntry> index)
    {
        foreach (var e in index.Where(e => e.Kind == ResourceKind.Xml && e.Archive.EndsWith("common.rpf", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var text = Encoding.UTF8.GetString(e.ReadAll(Path.Combine(root, e.Archive)));
                if (text.Contains("<" + Root, StringComparison.Ordinal) && text.Contains("<DirtDefinitions>", StringComparison.Ordinal)) return text;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            {
            }
        }
        return null;
    }
}
