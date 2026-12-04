/* RAGEFORGE - Hair Strand Tables */

using System.Buffers.Binary;
using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Text;

namespace RageForge.Gta6.Peds;

public static class StrandCurve
{
    public const int Floats = 20;

    public static float[] Flat(float y)
    {
        var c = new float[Floats];
        for (int i = 0; i < 10; i++)
        {
            c[2 * i] = i == 0 ? 0 : 1;
            c[2 * i + 1] = y;
        }
        return c;
    }

    public static float[]? Read(byte[]? text)
    {
        if (text is null || text.Length != 4 * Floats) return null;
        var c = new float[Floats];
        for (int i = 0; i < Floats; i++) c[i] = BinaryPrimitives.ReadSingleLittleEndian(text.AsSpan(4 * i));
        return c;
    }

    private static float Bezier(float a, float b, float c, float d, float t)
    {
        float u = 1 - t;
        return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
    }

    public static float At(float[] c, float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        for (int s = 0; s < 3; s++)
        {
            int i = 6 * s;
            float x0 = c[i], y0 = c[i + 1], x1 = c[i + 2], y1 = c[i + 3], x2 = c[i + 4], y2 = c[i + 5], x3 = c[i + 6], y3 = c[i + 7];
            if (x > x3 && s < 2 && c[i + 12] > x3) continue;
            float lo = 0, hi = 1;
            for (int k = 0; k < 24; k++)
            {
                float m = 0.5f * (lo + hi);
                if (Bezier(x0, x1, x2, x3, m) < x) lo = m;
                else hi = m;
            }
            return Bezier(y0, y1, y2, y3, 0.5f * (lo + hi));
        }
        return c[Floats - 1];
    }
}

public sealed record StrandColourRamp(Vector3[] Stops, float[] Curve)
{
    public Vector3 At(float t)
    {
        float v = Math.Clamp(StrandCurve.At(Curve, t), 0f, 1f);
        float w0 = Math.Clamp(3 * v, 0f, 1f), w1 = Math.Clamp(3 * v - 1, 0f, 1f), w2 = Math.Clamp(3 * v - 2, 0f, 1f);
        float Channel(Func<Vector3, float> pick)
        {
            float G(int i) => MathF.Pow(MathF.Max(pick(Stops[i]), 0f), 2.4f);
            float x = G(0) + (G(1) - G(0)) * w0;
            x += (G(2) - x) * w1;
            x += (G(3) - x) * w2;
            return MathF.Pow(x, 1 / 2.4f);
        }
        return new Vector3(Channel(s => s.X), Channel(s => s.Y), Channel(s => s.Z));
    }
}

public readonly record struct StrandParameters(float G0, float Fill, float Profile, float Coverage);

public sealed record StrandParameterRamp(float Thickness, float Roughness, float Translucency, float BinormalRoughness, float[] ThicknessCurve, float[] RoughnessCurve, float[] TranslucencyCurve, float[] BinormalRoughnessCurve)
{
    public StrandParameters At(float t) => new(
        Roughness * StrandCurve.At(RoughnessCurve, t),
        Translucency * StrandCurve.At(TranslucencyCurve, t),
        BinormalRoughness * StrandCurve.At(BinormalRoughnessCurve, t),
        StrandCurve.At(ThicknessCurve, t));

    public float Width(float t) => Thickness * MathF.Max(StrandCurve.At(ThicknessCurve, t), 0.05f);

    public float MeanWidth()
    {
        float sum = 0;
        for (int i = 0; i < 16; i++) sum += MathF.Max(Thickness * StrandCurve.At(ThicknessCurve, i / 15f), 1e-6f);
        return MathF.Min(sum / 16, 0.0255f);
    }
}

public sealed record StrandParameterSet(string Name, StrandParameterRamp[] Ramps, bool StandardBsdf, float FresnelScale);

public sealed record StrandColourSet(string Name, StrandColourRamp[] Ramps);

public sealed record HairLodPreset(string Name, float TargetThickness, float DistanceScale, float MinDistance, float UseThicknessCurve, float DistanceCutoff, int ThicknessCurveVersion, float ShadowLodScale, float GiLodScale, float GiDistanceCutoff);

public sealed record HairContextSetup(string Name, IReadOnlyDictionary<string, (float Multiply, float Add)> Modifiers, IReadOnlyDictionary<string, float> Values)
{
    public (float Multiply, float Add) Modifier(string name) => Modifiers.TryGetValue(name, out var m) ? m : (1f, 0f);

    public float Value(string name, float fallback) => Values.TryGetValue(name, out var v) ? v : fallback;
}

public sealed class HairStrandTables
{
    public const string Archive = "packs.rpf";
    public const string ColourRampRoot = "rage__crsmHairStrandColorDatabase";
    public const string ColourSetRoot = "rage__crsmHairStrandColorPresetDatabase";
    public const string ParameterRampRoot = "rage__crsmHairStrandMaterialDatabase";
    public const string ParameterSetRoot = "rage__crsmHairStrandMaterialPresetDatabase";
    public const string LodPresetRoot = "rage__crsmHairLodPresetDatabase";
    public const string ContextSetupRoot = "rage__crsmHairContextSetupDatabase";
    public const string ContextPresetRoot = "rage__crsmHairContextSetupPresetDatabase";
    public const string MaterialMapRoot = "rage__crsmHairMaterialMapPresetDatabase";
    public static readonly string[] Roots = [ColourRampRoot, ColourSetRoot, ParameterRampRoot, ParameterSetRoot, LodPresetRoot, ContextSetupRoot, ContextPresetRoot, MaterialMapRoot];

    private readonly Dictionary<uint, StrandColourSet> _colourSets = [];
    private readonly Dictionary<uint, StrandParameterSet> _parameterSets = [];
    private readonly Dictionary<uint, HairLodPreset> _lodPresets = [];
    private readonly Dictionary<uint, HairContextSetup> _contextSetups = [];
    private readonly Dictionary<uint, string[]> _contextPresets = [];
    private readonly Dictionary<uint, string> _materialMaps = [];

    public int ColourSets => _colourSets.Count;
    public int ParameterSets => _parameterSets.Count;
    public int LodPresets => _lodPresets.Count;
    public int ContextPresets => _contextPresets.Count;

    public static uint NameHash(string name) => Joaat.Hash(name.ToLowerInvariant());

    public StrandColourSet? ColourSet(uint name) => _colourSets.GetValueOrDefault(name);

    public StrandParameterSet? ParameterSet(uint name) => _parameterSets.GetValueOrDefault(name);

    public HairLodPreset? LodPreset(uint name) => _lodPresets.GetValueOrDefault(name);

    public HairLodPreset? LodPreset(string name) => LodPreset(NameHash(name));

    public string? MaterialMapTexture(uint preset) => _materialMaps.GetValueOrDefault(preset);

    public HairContextSetup? Context(uint preset, int slot)
    {
        if (preset == 0) return null;
        if (_contextPresets.TryGetValue(preset, out var names))
            return slot >= 0 && slot < names.Length ? _contextSetups.GetValueOrDefault(NameHash(names[slot])) : null;
        return _contextSetups.GetValueOrDefault(preset);
    }

    public static HairStrandTables Load(string root, IReadOnlyList<IndexEntry> index)
    {
        var found = new Dictionary<string, RbfElement>();
        foreach (var e in index.Where(e => e.Archive == Archive && e.Kind == ResourceKind.Rbf && e.Size < 1 << 20))
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(root, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            if (!RbfDocument.Is(data)) continue;
            try
            {
                var doc = RbfDocument.Parse(data);
                if (Roots.Contains(doc.Name)) found.TryAdd(doc.Name, doc);
            }
            catch (RbfException)
            {
            }
            if (found.Count == Roots.Length) break;
        }
        return From(found.Values);
    }

    public static HairStrandTables From(IEnumerable<RbfElement> documents)
    {
        var t = new HairStrandTables();
        var docs = documents.ToDictionary(d => d.Name);
        IEnumerable<(string Key, RbfElement Item)> Items(string rootName)
        {
            if (!docs.TryGetValue(rootName, out var doc) || doc.Children.Count == 0) yield break;
            foreach (var item in doc.Children[0].Children)
                if (item.Attribute("key") is string key) yield return (key, item);
        }
        static float F(RbfElement item, string name, float fallback) => item.Number(name) is { } v ? (float)v : fallback;
        static string[] Names(RbfElement item, string list) => [.. item.Child(list)?.Children.Select(c => c.TextString ?? "") ?? []];

        var colourRamps = new Dictionary<string, StrandColourRamp>();
        foreach (var (key, item) in Items(ColourRampRoot))
        {
            var stops = new Vector3[4];
            for (int i = 0; i < 4; i++) stops[i] = item.Field($"Color{i}") is Vector3 v ? v : Vector3.Zero;
            colourRamps[key] = new StrandColourRamp(stops, StrandCurve.Read(item.Child("ColorBezierPoints")?.Text) ?? StrandCurve.Flat(1));
        }
        foreach (var (key, item) in Items(ColourSetRoot))
        {
            var ramps = Names(item, "Colors").Select(n => colourRamps.GetValueOrDefault(n)).ToArray();
            if (ramps.Length == 4 && ramps.All(r => r is not null)) t._colourSets[NameHash(key)] = new StrandColourSet(key, ramps!);
        }
        var parameterRamps = new Dictionary<string, StrandParameterRamp>();
        foreach (var (key, item) in Items(ParameterRampRoot))
        {
            if (item.Number("Thickness") is not { } thickness) continue;
            float[] C(string name) => StrandCurve.Read(item.Child(name + "BezierPoints")?.Text) ?? StrandCurve.Flat(1);
            parameterRamps[key] = new StrandParameterRamp((float)thickness, F(item, "Roughness", 0), F(item, "Translucency", 0), F(item, "BinormalRoughness", 0),
                C("Thickness"), C("Roughness"), C("Translucency"), C("BinormalRoughness"));
        }
        foreach (var (key, item) in Items(ParameterSetRoot))
        {
            var ramps = Names(item, "Materials").Select(n => parameterRamps.GetValueOrDefault(n)).ToArray();
            if (ramps.Length != 4 || ramps.Any(r => r is null)) continue;
            bool standard = item.Field("UseStandardBsdf") is true;
            float fresnel = Math.Clamp(F(item, "FresnelScale", 255) / 255f, 0f, 1f);
            t._parameterSets[NameHash(key)] = new StrandParameterSet(key, ramps!, standard, fresnel);
        }
        foreach (var (key, item) in Items(LodPresetRoot))
            t._lodPresets[NameHash(key)] = new HairLodPreset(key, F(item, "TargetThickness", 1.5f), F(item, "DistanceScale", 1), F(item, "MinDistance", 0.1f), F(item, "UseThicknessCurve", 0),
                F(item, "DistanceCutoff", float.MaxValue), (int)F(item, "ThicknessCurveVersion", 0), F(item, "ShadowLodScale", 1), F(item, "GILodScale", 0), F(item, "GIDistanceCutoff", float.MaxValue));
        foreach (var (key, item) in Items(ContextSetupRoot))
        {
            var modifiers = new Dictionary<string, (float, float)>();
            var values = new Dictionary<string, float>();
            foreach (var c in item.Children)
            {
                if (c.Attribute("x") is double x && c.Attribute("y") is double y) modifiers[c.Name] = ((float)x, (float)y);
                else if (c.Value is double d) values[c.Name] = (float)d;
                else if (c.Value is long l) values[c.Name] = l;
            }
            t._contextSetups[NameHash(key)] = new HairContextSetup(key, modifiers, values);
        }
        foreach (var (key, item) in Items(ContextPresetRoot))
            t._contextPresets[NameHash(key)] = Names(item, "ContextSetups");
        foreach (var (key, item) in Items(MaterialMapRoot))
            if (item.Child("TextureName")?.TextString is { Length: > 0 } texture) t._materialMaps[NameHash(key)] = texture;
        return t;
    }
}
