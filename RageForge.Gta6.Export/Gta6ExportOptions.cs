/* RAGEFORGE - GTA VI Export Options */

using System.Globalization;

namespace RageForge.Gta6.Export;

public sealed record Gta6ExportOptions
{
    public static Gta6ExportOptions Default { get; } = new();

    public bool Obj { get; init; }

    public bool ObjOnly { get; init; }

    public IReadOnlyList<int>? Lods { get; init; }

    public bool AllLods { get; init; }

    public string? BodyShape { get; init; }

    public string? BodyPreset { get; init; }

    public string? Pose { get; init; }

    public IReadOnlyDictionary<string, float> Expressions { get; init; } = new Dictionary<string, float>();

    public bool Morphs { get; init; } = true;

    public IReadOnlyList<string> Clips { get; init; } = [];

    public bool AnimOnly { get; init; }

    public bool InPlace { get; init; }

    public int TintRow { get; init; }

    public int HeadSkin { get; init; }

    public bool Layers { get; init; } = true;

    public bool Shaped => BodyShape is not null || BodyPreset is not null || Pose is not null || Expressions.Count > 0 || Clips.Count > 0 || HeadSkin != 0;

    public static Dictionary<string, float> Weights(string text)
    {
        var result = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) throw new InvalidOperationException($"expected name=value, got '{part}'");
            if (!float.TryParse(part[(eq + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                throw new InvalidOperationException($"bad value in '{part}'");
            result[part[..eq].Trim()] = value;
        }
        return result;
    }

    public static (List<int>? Lods, bool All) ParseLods(string text)
    {
        if (text.Equals("all", StringComparison.OrdinalIgnoreCase)) return (null, true);
        var lods = new List<int>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lod) || lod is < 0 or > 3)
                throw new InvalidOperationException($"LOD must be 0 to 3 or all, got '{part}'");
            if (!lods.Contains(lod)) lods.Add(lod);
        }
        return (lods, false);
    }
}
