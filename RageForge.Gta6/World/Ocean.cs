/* RAGEFORGE - Ocean And Shore Waves */

using System.Numerics;
using System.Xml;
using RageForge.Gta6.Index;
using static RageForge.Gta6.World.EnvironmentDocuments;

namespace RageForge.Gta6.World;

public sealed record OceanPreset(string Name, float Id, Vector3 Location, Vector3 Direction, IReadOnlyList<Vector2[]> Octaves)
{
    public float Octave(int octave, float t) => octave < Octaves.Count ? Curve(Octaves[octave], t) : 0f;
}

public sealed record WaveBreakPoint(float RelativePosition, float Height, float Intensity, float Velocity);

public sealed record WaveBreakProfile(string Name, float PatchSize, float BreakFrame, float CurlFrame, float CrashFrame, float WashFrame, float BackwashFrame, IReadOnlyList<WaveBreakPoint> BreakPoints);

public sealed record ShoreType(int Index, float MinDistanceBetweenWaves, float MaxDistanceBetweenWaves, uint SupportedProfiles, IReadOnlyList<string> ProfileNames, float FoamMinBeaufort, float FoamMaxBeaufort);

public enum ShoreWaveState : uint
{
    BeforeCrest = 1,
    Crest = 2,
    Slump = 4,
    Wash = 8,
}

public sealed record ShoreWaveEffect(string Name, uint StateMask, float EmissionRate, float StateFuzziness, float Direction, float DirectionVariance, float Height, float Velocity, float VelocityVariance)
{
    public string StateName => Enum.IsDefined(typeof(ShoreWaveState), StateMask) ? ((ShoreWaveState)StateMask).ToString() : "Custom";
}

public sealed record ShoreWaveConstants(Vector4 ScaleOffset, float PeriodSeconds, float NoWashDistanceOffset, float ParticleDensity, float ParticleThreshold, float ParticleMaxDistance,
    IReadOnlyList<WaveBreakProfile> Profiles, IReadOnlyList<ShoreType> ShoreTypes, IReadOnlyList<ShoreWaveEffect> Effects);

public readonly record struct ShoreWavePoint(Vector2 Position, Vector2 Direction, float LateralCoord, float MaxDistance, float Amplitude)
{
    public Vector2 Reach => Position + (Direction.LengthSquared() > 1e-12f ? Vector2.Normalize(Direction) : Vector2.Zero) * MaxDistance;
}

public sealed record ShoreWavePatch(int Index, bool Loop, uint WaveType, IReadOnlyList<ShoreWavePoint> Points)
{
    public float Length
    {
        get
        {
            float sum = 0;
            for (int i = 1; i < Points.Count; i++) sum += Vector2.Distance(Points[i - 1].Position, Points[i].Position);
            if (Loop && Points.Count >= 3) sum += Vector2.Distance(Points[^1].Position, Points[0].Position);
            return sum;
        }
    }

    public float MeanMaxDistance => Points.Count == 0 ? 0 : Points.Average(p => p.MaxDistance);

    public float MeanAmplitude => Points.Count == 0 ? 0 : Points.Average(p => p.Amplitude);

    public Vector2[] RunUp()
    {
        if (Points.Count < 2) return [];
        var ring = new List<Vector2>(Points.Count * 2 + 1);
        ring.AddRange(Points.Select(p => p.Position));
        ring.AddRange(Points.Reverse().Select(p => p.Reach));
        ring.Add(ring[0]);
        return [.. ring];
    }
}

public sealed record WaveSpectrum(string Source, IReadOnlyList<IReadOnlyDictionary<string, float>> Params);

public sealed class Ocean
{
    public static readonly IReadOnlyList<string> Roots =
        ["OceanSimPresets", "OceanWaveCalmingCurves", "PatchConstants", "ShoreWavePlacementData", "EnvironmentalWaterDisturbManager", "MainWaterTune", "WaveData", "WaterTessellationSettings__AllAllowancesAndThresholds"];

    public IReadOnlyList<OceanPreset> Presets { get; init; } = [];
    public IReadOnlyDictionary<string, Vector2[]> WavefrontShapes { get; init; } = new Dictionary<string, Vector2[]>();
    public IReadOnlyList<Vector2[]> CalmingCurves { get; init; } = [];
    public ShoreWaveConstants? ShoreConstants { get; init; }
    public IReadOnlyList<ShoreWavePatch> ShoreWaves { get; init; } = [];
    public IReadOnlyList<XmlElement> Disturbers { get; init; } = [];
    public IReadOnlyDictionary<string, string> MainTune { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<WaveSpectrum> Spectra { get; init; } = [];
    public XmlElement? Tessellation { get; init; }
    public IReadOnlyList<EnvironmentDocument> Documents { get; init; } = [];

    public Vector2? FogMin => Vec(MainTune, "FogMin");
    public Vector2? FogMax => Vec(MainTune, "FogMax");

    private static Vector2? Vec(IReadOnlyDictionary<string, string> tune, string key)
    {
        if (!tune.TryGetValue(key, out var v)) return null;
        var n = Numbers(v);
        return n.Length >= 2 ? new Vector2(n[0], n[1]) : null;
    }

    public static List<OceanPreset> ReadPresets(XmlElement root, out Dictionary<string, Vector2[]> shapes)
    {
        var presets = new List<OceanPreset>();
        foreach (var item in Items(Child(root, "Presets")))
            presets.Add(new OceanPreset(Str(item, "Name"), Float(item, "Id"), Vec3(item, "Location"), Vec3(item, "Direction"),
                [.. Items(Child(item, "Octaves")).Select(o => Pairs(Str(o, "ControlPoints")))]));
        shapes = [];
        foreach (var c in "RGBA")
            if (Child(root, "WavefrontShape" + c) is { } node)
            {
                var points = Items(node).FirstOrDefault() is { } first ? Child(first, "ControlPoints") : Child(node, "ControlPoints");
                if (points is not null) shapes[c.ToString()] = Pairs(points.InnerText);
            }
        return presets;
    }

    public static List<Vector2[]> ReadCurves(XmlElement root) => [.. Items(Child(root, "Curves")).Select(i => Pairs(Str(i, "ControlPoints")))];

    public static ShoreWaveConstants ReadConstants(XmlElement root)
    {
        var profiles = Items(Child(root, "Profiles")).Select(p => new WaveBreakProfile(Str(p, "Name"), Float(p, "PatchSize"), Float(p, "BreakFrame"), Float(p, "CurlFrame"),
            Float(p, "CrashFrame"), Float(p, "WashFrame"), Float(p, "BackwashFrame"),
            [.. Items(Child(p, "BreakPoint")).Select(b => new WaveBreakPoint(Float(b, "RelativePosition"), Float(b, "Height"), Float(b, "Intensity"), Float(b, "Velocity")))])).ToList();
        var types = Items(Child(root, "ShoreTypes")).Select((t, i) =>
        {
            uint mask = UInt(t, "SupportedProfiles");
            return new ShoreType(i, Float(t, "MinDistanceBetweenWaves"), Float(t, "MaxDistanceBetweenWaves"), mask,
                [.. profiles.Where((_, k) => k < 32 && (mask >> k & 1) != 0).Select(p => p.Name)], Float(t, "PersistentFoamMinBeaufort"), Float(t, "PersistentFoamMaxBeaufort"));
        }).ToList();
        var effects = Items(Child(root, "VisualEffects")).Select(v => new ShoreWaveEffect(Str(v, "Name"), UInt(v, "State"), Float(v, "EmissionRate"), Float(v, "StateFuzziness"),
            Float(v, "Direction"), Float(v, "DirectionVariance"), Float(v, "Height"), Float(v, "Velocity"), Float(v, "VelocityVariance"))).ToList();
        return new ShoreWaveConstants(Vec4(root, "ScaleOffset"), Float(root, "PeriodInSeconds"), Float(root, "NoWashDistanceOffset"), Float(root, "ParticleDensity"),
            Float(root, "ParticleThreshold"), Float(root, "ParticleMaxDistance"), profiles, types, effects);
    }

    public static List<ShoreWavePatch> ReadShoreWaves(XmlElement root) =>
        [.. Items(Child(root, "Patches")).Select((p, i) => new ShoreWavePatch(i, Bool(p, "loop"), UInt(p, "waveType"),
            [.. Items(Child(p, "ControlPoints")).Select(c => new ShoreWavePoint(Vec2(c, "position"), Vec2(c, "direction"), Float(c, "lateralCoord"), Float(c, "maxDistance"), Float(c, "amplitude")))]))];

    public static Dictionary<string, string> ReadTune(XmlElement root)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Children(root))
        {
            if (c.GetAttribute("value") is { Length: > 0 } v) result[c.Name] = v;
            else if (c.HasAttribute("x")) result[c.Name] = string.Join(' ', new[] { "x", "y", "z", "w" }.Where(c.HasAttribute).Select(c.GetAttribute));
            else result[c.Name] = c.InnerText.Trim();
        }
        return result;
    }

    public static WaveSpectrum ReadSpectrum(string source, XmlElement root) =>
        new(source, [.. Items(Child(root, "Params")).Select(i => (IReadOnlyDictionary<string, float>)Children(i).Where(c => FloatOrNull(i, c.Name) is not null).ToDictionary(c => c.Name, c => Float(i, c.Name)))]);

    public static Ocean From(IReadOnlyList<EnvironmentDocument> docs)
    {
        List<OceanPreset> presets = [];
        Dictionary<string, Vector2[]> shapes = [];
        List<Vector2[]> curves = [];
        ShoreWaveConstants? constants = null;
        List<ShoreWavePatch> waves = [];
        List<XmlElement> disturbers = [];
        Dictionary<string, string> tune = [];
        List<WaveSpectrum> spectra = [];
        XmlElement? tessellation = null;
        foreach (var d in docs)
        {
            var root = d.Document.DocumentElement!;
            switch (d.Root)
            {
                case "OceanSimPresets": presets = ReadPresets(root, out shapes); break;
                case "OceanWaveCalmingCurves": curves = ReadCurves(root); break;
                case "PatchConstants": constants = ReadConstants(root); break;
                case "ShoreWavePlacementData": waves = ReadShoreWaves(root); break;
                case "EnvironmentalWaterDisturbManager": disturbers.AddRange(Children(Child(root, "Disturbers"))); break;
                case "MainWaterTune": tune = ReadTune(root); break;
                case "WaveData": spectra.Add(ReadSpectrum(d.Source, root)); break;
                case "WaterTessellationSettings__AllAllowancesAndThresholds": tessellation = root; break;
            }
        }
        return new Ocean
        {
            Presets = presets, WavefrontShapes = shapes, CalmingCurves = curves, ShoreConstants = constants, ShoreWaves = waves, Disturbers = disturbers,
            MainTune = tune, Spectra = spectra, Tessellation = tessellation, Documents = [.. docs.Where(d => Roots.Contains(d.Root))],
        };
    }

    public static Ocean Load(IReadOnlyList<IndexEntry> index, string gameRoot) =>
        From(EnvironmentDocuments.Load(index, gameRoot, keep: Roots.Contains));
}
