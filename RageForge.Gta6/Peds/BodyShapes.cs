/* RAGEFORGE - Body Shapes */

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RageForge.Core.Hashing;
using RageForge.Gta6.Anim;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Peds;

public sealed record BodyControl(string Name, uint Positive, uint? Negative)
{
    public float Minimum => Name == BodyShapes.HeadScale ? BodyShapes.HeadScaleMinimum : Negative is null ? 0 : -1;
}

public sealed record BodyPreset(string Key, IReadOnlyList<(string Control, float Value)> Controls)
{
    public string Label => string.Join(' ', Key.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));
}

public sealed record PresetItem(IReadOnlyList<(uint Control, float Value)> Controls, IReadOnlyList<(uint Input, float Value)> RigFloats);

public static partial class BodyShapes
{
    public static readonly uint[] PresetItemKeys = [0x36313cc7, 0x02484ea6, 0x6b3fb5a6, 0x179c8d5c, 0x63d3733d];
    public const uint PresetStruct = 0x890b5009;
    public const uint PresetMapStruct = 0x101;
    public const uint PresetMapEntries = 0x93c495af;
    public const uint PresetMapKey = 0x6098a50e;
    public const uint PresetMapItem = 0x063fa3f2;
    public const uint PresetValues = 0x24b9ad8a;
    public const uint PresetRigInputs = 0xf8586c9e;
    public const uint PresetFloatValue = 0x6e384cc5;
    public const uint RigInputType = 0xef3665c9;
    public const uint RigInputFloat = 0x1856a200;
    public const uint FieldName = 0xacec22be;
    public const uint FieldValue = 0xf4e53011;

    public const string HeadScale = "gcheadscale";
    public const float HeadScaleMinimum = -0.5f;
    public const string PresetPrefix = "PED_BODYSHAPE_";
    public const string ProfilePrefix = "BODYSHAPE_";
    public const string BodyTypeRoot = "CPedVariationBodyTypeManager";
    public const uint ProfileTag = 0xc2cfc00a;
    public const string FemaleBodyRig = "anim/rig/generated/source/ped/human/female/body/LOD0_Body_Shapes_Female";
    public const string MaleBodyRig = "anim/rig/generated/source/ped/human/male/body/LOD0_Body_Shapes_Male";
    public const string FemaleGarmentRig = "anim/rig/generated/source/ped/human/female/garment/GarmentSurfaceFemale";
    public const string MaleGarmentRig = "anim/rig/generated/source/ped/human/male/garment/GarmentSurfaceMale";
    public const string MouthRig = "anim/rig/canonical/source/ped/human/male/body/Mouth_Shapes_Male";
    public const string TeethRig = "anim/rig/canonical/source/ped/human/male/body/Teeth_Shapes_Male";
    public const string FemaleFaceRig = "anim/rig/canonical/source/ped/human/female/facial/LOD0_Face_Shapes_Female";
    public const string MaleFaceRig = "anim/rig/canonical/source/ped/human/male/facial/LOD0_Face_Shapes_Male";

    public static IReadOnlyList<BodyControl> Controls { get; } =
    [
        new("gcweightback", 0x722b3991, 0xe79422cf),
        new("gcweightbelly", 0xefc858c0, 0x74a5940e),
        new("gcweightbutt", 0xb65f7951, 0x1d70bfc2),
        new("gcweightcalf", 0x4c92b04a, 0xb3925c52),
        new("gcweightchest", 0xfbc18785, 0x47164eb7),
        new("gcweightforearm", 0x7e5f130b, 0x49c5ac98),
        new("gcweighthip", 0x0978bf99, 0x596b89f1),
        new("gcweightmuffin", 0xb0c81e7f, 0x9ffec641),
        new("gcweightneck", 0x334633c1, 0xefc4dbff),
        new("gcweightshoulder", 0x6d8264ca, 0xfb039566),
        new("gcweightthigh", 0x525a6395, 0x7636ca63),
        new("gcweightupperarm", 0xc8a41369, 0x5a7029e5),
        new("gcmuscleback", 0x083e8443, null),
        new("gcmusclebelly", 0x860a629a, null),
        new("gcmusclebutt", 0x2267feeb, null),
        new("gcmusclecalf", 0x798aa11f, null),
        new("gcmusclechest", 0xf8ca1901, null),
        new("gcmuscleforearm", 0x33c4e1ea, null),
        new("gcmusclehip", 0xfc1aaed3, null),
        new("gcmusclemuffin", 0x3f088cd7, null),
        new("gcmuscleneck", 0x97d111cf, null),
        new("gcmuscleshoulder", 0xab82da7b, null),
        new("gcmusclethigh", 0x9e37dc2e, null),
        new("gcmuscleupperarm", 0x37657a6b, null),
        new("gcbutt", 0x5a502ae2, null),
        new("gcbreasts", 0x377b0101, 0x48f90678),
        new("gcbreastheight", 0xf9bc636e, 0x12b6dd5f),
        new("gcbreastspacing", 0xb3e7142f, 0x36c800c8),
        new("gcchestheight", 0xa064c82b, 0x9b89a2b0),
        new("gcplasticbreasts", 0x8a7d0c78, 0xb2efcb7f),
        new("gccleavage", 0xf9dc7b4c, 0xc7717edf),
        new("gcbellyround", 0xa1aede2a, null),
        new("gchipwidth", 0x6c83d62b, null),
        new("gchipheight", 0xa64a2b22, 0xee16a69c),
        new(HeadScale, 0x9c978205, 0x5ebebbe7),
        new("gcmusclebiceps", 0xc0fd5915, null),
        new("gcmuscletriceps", 0xa981e727, null),
    ];

    public static BodyControl? Control(string name) => Controls.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static Dictionary<uint, float> Inputs(IEnumerable<(string Control, float Value)> values)
    {
        var inputs = new Dictionary<uint, float>();
        foreach (var (name, v) in values)
        {
            if (Control(name) is not { } c || v == 0) continue;
            float value = Math.Clamp(v, c.Minimum, 1f);
            if (value > 0) inputs[c.Positive] = inputs.GetValueOrDefault(c.Positive) + value;
            else if (c.Negative is { } n) inputs[n] = inputs.GetValueOrDefault(n) - value;
        }
        return inputs;
    }

    [GeneratedRegex("<Item key=\"([^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex ItemKey();

    [GeneratedRegex("<Id>\\s*([^<\\s]+)\\s*</Id>\\s*<[^>]*>\\s*([-+0-9.eE]+)", RegexOptions.CultureInvariant)]
    private static partial Regex IdValue();

    [GeneratedRegex("<BodyShapePreset>\\s*([^<\\s]+)\\s*</BodyShapePreset>", RegexOptions.CultureInvariant)]
    private static partial Regex ProfilePreset();

    private static IEnumerable<(string Key, string Body)> Items(string xml, string prefix)
    {
        var matches = ItemKey().Matches(xml).Where(m => m.Groups[1].Value.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        for (int i = 0; i < matches.Count; i++)
        {
            int start = matches[i].Index + matches[i].Length;
            int end = i + 1 < matches.Count ? matches[i + 1].Index : xml.Length;
            string body = xml[start..end];
            int close = body.IndexOf("</Expressions>", StringComparison.Ordinal);
            yield return (matches[i].Groups[1].Value, close >= 0 ? body[..close] : body);
        }
    }

    public static List<BodyPreset> Presets(string xml)
    {
        var result = new List<BodyPreset>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, body) in Items(xml, PresetPrefix))
        {
            if (!seen.Add(key)) continue;
            var values = new List<(string, float)>();
            foreach (Match m in IdValue().Matches(body))
            {
                string id = m.Groups[1].Value.ToLowerInvariant();
                if (Control(id) is not null && float.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) && values.All(x => x.Item1 != id))
                    values.Add((id, v));
            }
            result.Add(new BodyPreset(key[PresetPrefix.Length..], values));
        }
        return result;
    }

    public static Dictionary<string, string> Profiles(string xml)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, body) in Items(xml, ProfilePrefix))
            if (ProfilePreset().Match(body) is { Success: true } m) result.TryAdd(key[ProfilePrefix.Length..], m.Groups[1].Value);
        return result;
    }

    private static JsonNode? Field(JsonNode? o, uint hash, string? name = null) =>
        o is not JsonObject j ? null : name is not null && j[name] is { } n ? n : j[hash.ToString("x8")] ?? j[World.FieldNames.Of(hash)];

    private static uint? AsU32(JsonNode? n) => n is JsonValue v && v.TryGetValue<long>(out long x) ? (uint)x : n is JsonValue u && u.TryGetValue<uint>(out uint y) ? y : null;

    private static float? AsFloat(JsonNode? n) => n switch
    {
        JsonValue v when v.TryGetValue<double>(out double d) => (float)d,
        JsonValue v when v.TryGetValue<float>(out float f) => f,
        JsonArray { Count: > 0 } a => AsFloat(a[0]),
        _ => null,
    };

    public static void ReadPresetItems(World.PsoFile pso, Dictionary<uint, PresetItem> into)
    {
        if (!pso.Structs.ContainsKey(PresetStruct)) return;
        var json = new World.MetaJson(pso);
        foreach (var map in json.All(PresetMapStruct))
            if (Field(map, PresetMapEntries) is JsonArray entries)
                foreach (var e in entries)
                {
                    if (AsU32(Field(e, PresetMapKey)) is not { } key || Field(e, PresetMapItem) is not JsonObject item) continue;
                    var controls = new List<(uint, float)>();
                    if (Field(item, PresetValues) is JsonArray values)
                        foreach (var v in values)
                            if (v is JsonObject o && o["_struct"]?.GetValue<string>() == PresetFloatValue.ToString("x8")
                                && AsU32(Field(o, FieldName, "Name")) is { } n && AsFloat(Field(o, FieldValue, "Value")) is { } f)
                                controls.Add((n, f));
                    var floats = new List<(uint, float)>();
                    if (Field(item, PresetRigInputs) is JsonArray inputs)
                        foreach (var v in inputs)
                            if (AsU32(Field(v, RigInputType, "Type")) == RigInputFloat && AsU32(Field(v, FieldName, "Name")) is { } n && AsFloat(Field(v, FieldValue, "Value")) is { } f && float.IsFinite(f))
                                floats.Add((n, f));
                    into.TryAdd(key, new PresetItem(controls, floats));
                }
    }

    public static Dictionary<uint, PresetItem> PresetItems(string root, IReadOnlyList<IndexEntry> index)
    {
        var table = new Dictionary<uint, PresetItem>();
        var marker = BitConverter.GetBytes(PresetStruct);
        foreach (var e in index.Where(e => e.Kind == ResourceKind.Pso && e.Archive.EndsWith("anim.rpf", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var data = e.ReadAll(Path.Combine(root, e.Archive));
                if (data.AsSpan().IndexOf(marker) >= 0 && World.PsoFile.Parse(data) is { } pso) ReadPresetItems(pso, table);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            {
            }
        }
        return table;
    }

    public static bool SetsBody(PresetItem item) => item.Controls.Any(c => Controls.Any(k => Joaat.Hash(k.Name) == c.Control));

    public static BodyPreset? FromItems(IReadOnlyDictionary<uint, PresetItem> table, IEnumerable<uint> items, string key = "wardrobe")
    {
        var values = new List<(string Control, float Value)>();
        bool found = false;
        foreach (uint it in items)
        {
            if (!table.TryGetValue(it, out var item)) continue;
            found = true;
            foreach (var (n, v) in item.Controls)
                if (Controls.FirstOrDefault(c => Joaat.Hash(c.Name) == n) is { } c)
                {
                    values.RemoveAll(x => x.Control == c.Name);
                    values.Add((c.Name, v));
                }
        }
        return found ? new BodyPreset(key, values) : null;
    }

    public static Dictionary<uint, float> RigFloats(IReadOnlyDictionary<uint, PresetItem> table, IEnumerable<uint> items)
    {
        var result = new Dictionary<uint, float>();
        foreach (uint it in items)
            if (table.TryGetValue(it, out var item))
                foreach (var (n, v) in item.RigFloats) result[n] = v;
        return result;
    }

    public static BodyPreset? ForProfile(string xml, uint profileHash)
    {
        foreach (var (word, preset) in Profiles(xml))
            if (Joaat.Hash(word) == profileHash || Joaat.Hash(ProfilePrefix + word) == profileHash)
                return Presets(xml).FirstOrDefault(p => (PresetPrefix + p.Key).Equals(preset, StringComparison.OrdinalIgnoreCase));
        return null;
    }

    public static string? BodyTypeXml(string root, IReadOnlyList<IndexEntry> index)
    {
        foreach (var e in index.Where(e => e.Kind == ResourceKind.Xml && e.Archive.EndsWith("common.rpf", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var text = Encoding.UTF8.GetString(e.ReadAll(Path.Combine(root, e.Archive)));
                if (text.Contains("<" + BodyTypeRoot, StringComparison.Ordinal)) return text;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            {
            }
        }
        return null;
    }

    public static byte[]? DictionaryRig(RageResource r, string path)
    {
        uint target = Joaat.Hash(path);
        if (r.SysOff(r.U64(0x48)) is not { } buckets) return null;
        int n = (int)r.U32(0x50);
        if (n is <= 0 or > 1 << 20 || buckets + 8L * n > r.Sys.Length) return null;
        for (int i = 0; i < n; i++)
        {
            ulong e = r.U64(buckets + 8 * i);
            for (int guard = 0; e != 0 && guard < 4096; guard++)
            {
                if (r.SysOff(e) is not { } o || o + 24 > r.Sys.Length) break;
                if (r.U32(o) == target)
                {
                    if (r.SysOff(r.U64(o + 8)) is not { } w || r.SysOff(r.U64(w + 0x20)) is not { } rig || rig + 0x100 > r.Sys.Length) return null;
                    if (r.Sys[rig] != 'R' || r.Sys[rig + 1] != 'I' || r.Sys[rig + 2] != 'G') return null;
                    int size = (int)r.U32(rig + 4);
                    return r.Sys.AsSpan(rig + 0x100, Math.Min(size, r.Sys.Length - rig - 0x100)).ToArray();
                }
                e = r.U64(o + 16);
            }
        }
        return null;
    }

    public static RageResource? RigDictionary(string root, IReadOnlyList<IndexEntry> index, string cacheDir) =>
        RigDictionary(root, index, cacheDir, FemaleBodyRig, "rigdictionary.txt", 1 << 20);

    public static RageResource? FaceRigDictionary(string root, IReadOnlyList<IndexEntry> index, string cacheDir) =>
        RigDictionary(root, index, cacheDir, MouthRig, "facerigdictionary.txt", 512 << 10);

    private static RageResource? RigDictionary(string root, IReadOnlyList<IndexEntry> index, string cacheDir, string probe, string cacheName, ulong minSize)
    {
        string cache = Path.Combine(cacheDir, cacheName);
        var candidates = index.Where(e => e.Archive.EndsWith("anim.rpf", StringComparison.OrdinalIgnoreCase) && e.Size >= minSize && e.Kind is ResourceKind.RageObj or ResourceKind.Resource)
            .OrderByDescending(e => e.Size).ToList();
        if (File.Exists(cache) && ulong.TryParse(File.ReadAllText(cache).Trim(), out ulong known) && candidates.FirstOrDefault(e => e.Offset == known) is { } cached)
            candidates.Insert(0, cached);
        foreach (var e in candidates)
        {
            try
            {
                var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                if (DictionaryRig(r, probe) is null) continue;
                Directory.CreateDirectory(cacheDir);
                File.WriteAllText(cache, e.Offset.ToString());
                return r;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        }
        return null;
    }

    public static uint BoneHash(Bone b) => string.IsNullOrEmpty(b.Name) ? b.NameHash : Joaat.Hash(b.Name);

    public static Dictionary<int, BoneLocal> Shape(Skeleton skeleton, IEnumerable<RigProgram> rigs, IReadOnlyDictionary<uint, float> inputs) =>
        Shape(skeleton, rigs, inputs, null, null);

    public static Dictionary<int, BoneLocal> Shape(Skeleton skeleton, IEnumerable<RigProgram> rigs, IReadOnlyDictionary<uint, float> inputs,
        IReadOnlyDictionary<uint, Vector2>? controls, IReadOnlyDictionary<uint, BoneLocal>? start)
    {
        var byHash = new Dictionary<uint, int>();
        for (int i = 0; i < skeleton.Bones.Count; i++) byHash.TryAdd(BoneHash(skeleton.Bones[i]), i);
        var locals = new Dictionary<uint, BoneLocal>();
        foreach (var (h, i) in byHash)
        {
            var b = skeleton.Bones[i];
            locals[h] = start is not null && start.TryGetValue(h, out var s) ? s : new BoneLocal(b.Translation, b.Rotation, b.Scale);
        }
        var changed = new Dictionary<int, BoneLocal>();
        foreach (var rig in rigs)
            foreach (var (c, v) in rig.Run(locals, inputs, controls))
            {
                var cur = locals.TryGetValue(c.Hash, out var l) ? l : new BoneLocal(Vector3.Zero, Quaternion.Identity, Vector3.One);
                var next = c.Kind switch
                {
                    0 => cur with { Translation = new Vector3(v.X, v.Y, v.Z) },
                    1 => cur with { Rotation = Quaternion.Normalize(new Quaternion(v.X, v.Y, v.Z, v.W)) },
                    2 => cur with { Scale = new Vector3(v.X, v.Y, v.Z) },
                    _ => cur,
                };
                locals[c.Hash] = next;
                if (byHash.TryGetValue(c.Hash, out int bi) && (start is not null && start.TryGetValue(c.Hash, out var was) ? !Same(next, was) : !Same(next, skeleton.Bones[bi]))) changed[bi] = next;
            }
        return changed;
    }

    private static bool Same(BoneLocal l, BoneLocal b) =>
        Vector3.DistanceSquared(l.Translation, b.Translation) < 1e-12f && Vector3.DistanceSquared(l.Scale, b.Scale) < 1e-12f
        && MathF.Abs(MathF.Abs(Quaternion.Dot(l.Rotation, b.Rotation)) - 1) < 1e-6f;

    private static bool Same(BoneLocal l, Bone b) =>
        Vector3.DistanceSquared(l.Translation, b.Translation) < 1e-12f && Vector3.DistanceSquared(l.Scale, b.Scale) < 1e-12f
        && MathF.Abs(MathF.Abs(Quaternion.Dot(l.Rotation, b.Rotation)) - 1) < 1e-6f;
}
