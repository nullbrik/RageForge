/* RAGEFORGE - Timecycle Regions */

using System.Numerics;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public enum TimecycleRegionShape
{
    Unknown,
    Box,
    Cylinder,
    Ellipsoid,
}

public sealed record TimecycleRegion(string Source, uint Modifier, Vector3 Centre, Vector3 Orientation, Vector3 Scale, uint ShapeHash, float Percentage, float Range, int StartHour, int EndHour,
    uint LightGroup, Quaternion Rotation)
{
    public string? Name { get; init; }

    public TimecycleRegionShape Shape => ShapeHash switch
    {
        TimecycleRegions.BoxShape => TimecycleRegionShape.Box,
        TimecycleRegions.CylinderShape => TimecycleRegionShape.Cylinder,
        TimecycleRegions.EllipsoidShape => TimecycleRegionShape.Ellipsoid,
        _ => TimecycleRegionShape.Unknown,
    };

    public Vector3 HalfExtents => Shape == TimecycleRegionShape.Box ? Scale / 2 : Scale;

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        var h = Vector3.Abs(HalfExtents);
        var q = Rotation.LengthSquared() > 1e-8f ? Quaternion.Normalize(Rotation) : Quaternion.Identity;
        Vector3 min = Centre, max = Centre;
        for (int k = 0; k < 8; k++)
        {
            var corner = Vector3.Transform(new Vector3((k & 1) != 0 ? h.X : -h.X, (k & 2) != 0 ? h.Y : -h.Y, (k & 4) != 0 ? h.Z : -h.Z), q) + Centre;
            min = Vector3.Min(min, corner);
            max = Vector3.Max(max, corner);
        }
        return (min, max);
    }
}

public sealed record TimecycleModifierFile(string Source, string? Filename, double Fit, int Count);

public static class TimecycleRegions
{
    public const uint RegionStruct = 0x3bc4ac19;
    public const uint RegionsMember = 0x8471928b;
    public const uint ShapeMember = 0xfe27ffde;
    public const uint LightGroupMember = 0x854db4c2;
    public const uint BoxShape = 0x9fde1ac6;
    public const uint CylinderShape = 0x27acc35b;
    public const uint EllipsoidShape = 0xe63a0d71;
    public const string ModifierFileType = "TIMECYCLEMOD_FILE";

    private static JsonNode? Field(JsonObject o, string name) => o[FieldNames.Of(GameShapes.Exact(name))];

    private static float[] Floats(JsonNode? n)
    {
        if (n is JsonArray a) return [.. a.Select(x => MetaJson.F(x) ?? 0f)];
        if (n is JsonObject o)
            return [.. new[] { LodLights.XMember, LodLights.YMember, LodLights.ZMember, GameShapes.Exact("w") }.Select(h => o[FieldNames.Of(h)]).TakeWhile(x => x is not null).Select(x => MetaJson.F(x) ?? 0f)];
        return [];
    }

    private static Vector3 V3(JsonNode? n) => Floats(n) is { Length: >= 3 } f ? new(f[0], f[1], f[2]) : default;

    public static List<TimecycleRegion> Parse(string source, RageResource r)
    {
        var meta = new MetaReader(r);
        var result = new List<TimecycleRegion>();
        if (meta.Struct(RegionStruct) is null || !meta.Has(RegionStruct)) return result;
        var json = new MetaJson(meta);
        foreach (int o in meta.Objects(RegionStruct))
        {
            if (json.Object(RegionStruct, o, 1) is not { } obj) continue;
            var rot = Floats(Field(obj, "rotation"));
            result.Add(new TimecycleRegion(source, MetaJson.U(Field(obj, "name")) ?? 0, V3(Field(obj, "center")), V3(Field(obj, "orientation")), V3(Field(obj, "scale")),
                MetaJson.U(obj[FieldNames.Of(ShapeMember)]) ?? 0, MetaJson.F(Field(obj, "percentage")) ?? 0, MetaJson.F(Field(obj, "range")) ?? 0,
                (int)(MetaJson.Integer(Field(obj, "startHour")) ?? 0), (int)(MetaJson.Integer(Field(obj, "endHour")) ?? 0), MetaJson.U(obj[FieldNames.Of(LightGroupMember)]) ?? 0,
                rot.Length >= 4 ? new Quaternion(rot[0], rot[1], rot[2], rot[3]) : Quaternion.Identity));
        }
        return result;
    }

    public static List<TimecycleRegion> Load(IReadOnlyList<IndexEntry> index, string gameRoot, IReadOnlyDictionary<uint, string>? names = null)
    {
        var key = BitConverter.GetBytes(RegionStruct);
        var found = new System.Collections.Concurrent.ConcurrentBag<(ulong, List<TimecycleRegion>)>();
        string path = Path.Combine(gameRoot, "levels.rpf");
        var metas = index.Where(e => e.Kind == ResourceKind.Resource && e.Sub == "7a" && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)).ToList();
        Parallel.ForEach(metas, () => RageResource.OpenShared(path), (e, _, f) =>
        {
            try
            {
                var r = e.Load(f, false);
                if (r.Sys.AsSpan().IndexOf(key) >= 0 && Parse(e.Display, r) is { Count: > 0 } list) found.Add((e.Offset, list));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
            return f;
        }, f => f.Dispose());
        var result = found.OrderBy(x => x.Item1).SelectMany(x => x.Item2).ToList();
        if (names is not null) result = [.. result.Select(t => t with { Name = names.GetValueOrDefault(t.Modifier) })];
        return result;
    }

    public static Dictionary<uint, string> ModifierNames(IEnumerable<string> names)
    {
        var result = new Dictionary<uint, string>();
        foreach (var n in names)
        {
            result.TryAdd(GameShapes.Exact(n), n);
            result.TryAdd(RageForge.Core.Hashing.Joaat.Hash(n), n);
        }
        return result;
    }

    public static List<string> ListedModifierFiles(IEnumerable<EnvironmentDocument> docs) =>
        [.. docs.Where(d => d.Root == "CDataFileMgr__ContentChangeSetDef")
            .SelectMany(d => EnvironmentDocuments.Items(EnvironmentDocuments.Child(d.Document.DocumentElement, "fileList")))
            .Where(i => EnvironmentDocuments.Str(i, "fileType") == ModifierFileType)
            .Select(i => EnvironmentDocuments.Str(i, "filename")).Where(s => s.Length > 0)];

    private static string BaseName(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    public static double Fit(string file, IReadOnlyList<string> names)
    {
        if (names.Count == 0) return 0;
        string stem = BaseName(file);
        if (stem.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) stem = stem[..^4];
        string lower = stem.ToLowerInvariant();
        string? code = lower.StartsWith("tc_mods_area_", StringComparison.Ordinal) ? lower["tc_mods_area_".Length..] : null;
        string rest = lower.StartsWith("tc_mods_", StringComparison.Ordinal) ? lower["tc_mods_".Length..] : lower.StartsWith("timecycle_mods", StringComparison.Ordinal) ? "" : lower;
        var words = code is null ? rest.Split('_').Where(t => t.Length >= 4).ToArray() : [];
        int hits = names.Count(n =>
        {
            string l = n.ToLowerInvariant();
            return code is not null
                ? l.StartsWith(code, StringComparison.Ordinal) && l.Length > code.Length && (char.IsAsciiDigit(l[code.Length]) || l[code.Length] == '_')
                : words.Any(w => l.Contains(w, StringComparison.Ordinal));
        });
        if (hits == 0 && code is not null) return -0.5;
        return (double)hits / names.Count;
    }

    public static List<(string Name, double Fit)?> NameFiles(IEnumerable<string> listed, IReadOnlyList<IReadOnlyList<string>> files)
    {
        var l = listed.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s.ToLowerInvariant(), StringComparer.Ordinal).ToList();
        int n = files.Count, m = l.Count;
        var result = new List<(string, double)?>(Enumerable.Repeat<(string, double)?>(null, n));
        if (n == 0 || n > m) return result;
        var score = new double[n, m];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++) score[i, j] = Fit(l[j], files[i]);
        var best = new double[n + 1, m + 1];
        for (int i = 0; i < n; i++) best[i, m] = double.NegativeInfinity;
        for (int i = n - 1; i >= 0; i--)
            for (int j = m - 1; j >= 0; j--) best[i, j] = Math.Max(score[i, j] + best[i + 1, j + 1], best[i, j + 1]);
        for (int i = 0, j = 0; i < n && j < m; j++)
        {
            double take = score[i, j] + best[i + 1, j + 1];
            if (take >= best[i, j + 1] && double.IsFinite(best[i + 1, j + 1]))
            {
                result[i] = (l[j], score[i, j]);
                i++;
            }
        }
        return result;
    }

    public static List<TimecycleModifierFile> ModifierFiles(IReadOnlyList<EnvironmentDocument> docs)
    {
        var cycleNames = docs.Where(d => d.Root == "timecycle_keyframe_data")
            .Select(d => EnvironmentDocuments.Child(d.Document.DocumentElement, "cycle")?.GetAttribute("name") ?? "").Where(s => s.Length > 0)
            .Select(s => s.ToLowerInvariant() + ".xml").ToHashSet();
        var listed = ListedModifierFiles(docs).Where(f => !cycleNames.Contains(BaseName(f).ToLowerInvariant())).ToList();
        var files = docs.Where(d => d.Root == "timecycle_modifier_data").ToList();
        var names = files.Select(d => (IReadOnlyList<string>)[.. Timecycles.ReadModifiers(d.Document).Select(m => m.Name)]).ToList();
        var assigned = NameFiles(listed, names);
        return [.. files.Select((d, i) => new TimecycleModifierFile(d.Source, assigned[i] is { } a ? BaseName(a.Name) : null, assigned[i]?.Fit ?? 0, names[i].Count))];
    }
}
