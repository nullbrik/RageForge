/* RAGEFORGE - World Environment */

using System.Globalization;
using System.Numerics;
using System.Xml;
using RageForge.Gta6.Index;
using static RageForge.Gta6.World.EnvironmentDocuments;

namespace RageForge.Gta6.World;

public sealed record FogVolume(string Name, string Uuid, bool IsBox, bool WorldSpaceFalloff, Vector3 Position, Vector3 PositionOffset, Vector3 Scale, Vector3 Rotation, Vector3 Shear, Vector4 Wedge,
    float Falloff, float FalloffCurve, Vector3 Scattering, float Density, float Anisotropy, float DropletDensity, float AmbientIntensity, float GlobalEmissive, int BlendMode, int InteriorExteriorMode,
    int Profile, int SecondaryProfile, float ProfileBlend, float[] RotationMatrix, float[] TransformMatrix)
{
    public string? ProfileName { get; init; }
    public Vector3 Centre => Position + PositionOffset;
}

[Flags]
public enum CloudLayers
{
    None = 0,
    Nimbus0 = 1,
    Nimbus1 = 2,
    Cumulus = 4,
    Stratus = 8,
    CirroStratus = 16,
}

public sealed record CustomCloud(string Name, Vector2 Position, Vector2 Coverage, float Density, float Rain, float Fog, float FogHeight, float StrikeChance, float BurstChance, CloudLayers Layers)
{
    public bool Removes => Density < 0;
}

public sealed record CustomCloudGroup(string Name, Vector2 Position, IReadOnlyList<CustomCloud> Clouds);

public sealed record TrainCarriage(string Model, string ModelSet, int MaxPeds, bool FlipModel, bool InteriorLights);

public sealed record TrainConfig(string Name, float PopulateDistance, float StopNormal, float StopPlayer, float StopPlayerGang, float CarriageGap, bool AnnounceStations, bool DoorsBeep,
    bool CarriagesHang, bool CarriagesSwing, bool EvenTrackSpacing, bool LinkAdjacentStations, bool NoRandomSpawn, bool NoDriver, IReadOnlyList<TrainCarriage> Carriages);

public sealed record TrainGroup(string Name, IReadOnlyList<string> Configs);

public sealed record ProceduralTag(string Name, string? ObjectTag, string? PlantTag);

public sealed record RegionTintGrid(string Type, string Filename, Vector2 Min, Vector2 Max, int TilesX, int TilesY, Vector2 TileSize);

public sealed record ScenicPrimitive(string Type, Vector3 Position, Vector3 Orientation, Vector3 Scale);

public sealed record ScenicVolume(string Name, bool AttachToCamera, IReadOnlyList<ScenicPrimitive> Primitives);

public sealed record ScenicView(string Name, string PlayerVolume, string SpawnVolume, bool Disabled);

public sealed record ParkingSpline(int Index, IReadOnlyList<Vector3> Offsets, IReadOnlyList<string> Flags);

public sealed record SprinklerType(string Key, string Category, float? MinRange, float? MaxRange, float? DefaultRange, float? Arc, float WetnessLifetime, float WetnessTarget, float WetnessSpeed,
    float WetnessFalloff, IReadOnlyList<string> Effects);

public sealed record DiffractionProfile(string Name, int Index, Vector2 SlitWidth, Vector2 SpaceWidth, float N, bool OnClearCoat);

public sealed record GlintProfile(string Name, int Index, int WetnessBehaviour, float PeakBrightnessScale, float[] Densities, float[] Randomizations);

public sealed class WorldEnv
{
    public static readonly IReadOnlyList<string> Roots =
    [
        "FogVolumeProfileList", "CScatteringTransmittance__FogVolumeListData", "CustomClouds", "CTrainConfigs", "CProceduralInfo", "RegionTintMap", "CScenicViewManager", "CParkingSplines",
        "Sprinklers__RootData", "DiffractionProfiles", "GlintsProfiles",
    ];

    public IReadOnlyDictionary<string, string> Sources { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<FogProfile> FogProfiles { get; init; } = [];
    public IReadOnlyList<FogVolume> FogVolumes { get; init; } = [];
    public IReadOnlyList<CustomCloudGroup> CloudGroups { get; init; } = [];
    public IReadOnlyList<TrainConfig> Trains { get; init; } = [];
    public IReadOnlyList<TrainGroup> TrainGroups { get; init; } = [];
    public IReadOnlyList<ProceduralTag> ProceduralTags { get; init; } = [];
    public int ProceduralObjects { get; init; }
    public int ProceduralPlants { get; init; }
    public IReadOnlyList<RegionTintGrid> RegionTints { get; init; } = [];
    public IReadOnlyList<ScenicVolume> ScenicVolumes { get; init; } = [];
    public IReadOnlyList<ScenicView> ScenicViews { get; init; } = [];
    public IReadOnlyList<ParkingSpline> ParkingSplines { get; init; } = [];
    public IReadOnlyList<SprinklerType> Sprinklers { get; init; } = [];
    public IReadOnlyList<string> SprinklerModels { get; init; } = [];
    public IReadOnlyList<DiffractionProfile> Diffraction { get; init; } = [];
    public IReadOnlyList<GlintProfile> Glints { get; init; } = [];
    public IReadOnlyDictionary<string, string[]> VisualSettings { get; init; } = new Dictionary<string, string[]>();

    private static float[] Matrix(XmlNode n, string name) => Numbers(Child(n, name)?.InnerText ?? "");

    private static int IntOr(XmlNode n, string name, int fallback) => Child(n, name) is null ? fallback : Int(n, name);

    private static float FloatOr(XmlNode n, string name, float fallback) => FloatOrNull(n, name) ?? fallback;

    public static List<FogVolume> ReadFogVolumes(XmlElement root) =>
        [.. Children(Child(root, "FogVolumeList")).Select(i => new FogVolume(Str(i, "Name"), Child(i, "uuid")?.GetAttribute("value") ?? "", Child(i, "IsBox") is null || Bool(i, "IsBox"),
            Bool(i, "UseWorldSpaceFalloff"), Vec3(i, "Position"), Vec3(i, "PositionOffset"), Vec3(i, "Scale"), Vec3(i, "Rotation"), Vec3(i, "Shear"), Vec4(i, "Wedge"), Float(i, "Falloff"),
            FloatOr(i, "FalloffCurve", 1f), Vec3(i, "Scattering"), Float(i, "Density"), Float(i, "Anisotropy"), Float(i, "WaterDropletDensity"), Float(i, "AmbientIntensity"), Float(i, "GlobalEmissive"),
            Int(i, "BlendMode"), Int(i, "IntExtMode"), IntOr(i, "ProfileIndex", -1), IntOr(i, "SecondaryProfileIndex", -1), Float(i, "ProfileInterpolation"),
            Matrix(i, "RotationMtx"), Matrix(i, "TransformMtx")))];

    public static List<CustomCloudGroup> ReadClouds(XmlElement root) =>
        [.. Children(Child(root, "CustomCloudGroupList")).Select(g => new CustomCloudGroup(Str(g, "Name"), Vec2(g, "Position"),
            [.. Children(Child(g, "CustomCloudList")).Select(c => new CustomCloud(Str(c, "Name"), Vec2(c, "Position"), Vec2(c, "CoverageMinMax"), Float(c, "Density"), Float(c, "Rain"), Float(c, "Fog"),
                Float(c, "FogHeight"), Float(c, "StrikeChance"), Float(c, "BurstChance"),
                (Bool(c, "Nimbus0") ? CloudLayers.Nimbus0 : 0) | (Bool(c, "Nimbus1") ? CloudLayers.Nimbus1 : 0) | (Bool(c, "Cumulus") ? CloudLayers.Cumulus : 0)
                | (Bool(c, "Stratus") ? CloudLayers.Stratus : 0) | (Bool(c, "CirroStratus") ? CloudLayers.CirroStratus : 0)))]))];

    public static (List<TrainConfig>, List<TrainGroup>) ReadTrains(XmlElement root) =>
        ([.. Children(Child(root, "trainConfigs")).Select(t => new TrainConfig(Str(t, "name"), Float(t, "populateTrainDist"), Float(t, "stopAtStationDurationNormal"),
            Float(t, "stopAtStationDurationPlayer"), Float(t, "stopAtStationDurationPlayerWithGang"), Float(t, "carriageGap"), Bool(t, "announceStations"), Bool(t, "doorsBeep"),
            Bool(t, "carriagesHang"), Bool(t, "carriagesSwing"), Bool(t, "carriagesUseEvenTrackSpacing"), Bool(t, "bLinkTracksWithAdjacentStations"), Bool(t, "noRandomSpawn"), Bool(t, "noDriver"),
            [.. Children(Child(t, "carriages")).Select(c => new TrainCarriage(Str(c, "modelName"), Str(c, "modelSetName"), Int(c, "maxPedsPerCarriage"), Bool(c, "flipModelDir"), Bool(c, "doInteriorLights")))]))],
        [.. Children(Child(root, "trainGroups")).Select(g => new TrainGroup(Str(g, "name"), [.. Children(Child(g, "trainConfigRefs")).Select(c => c.InnerText.Trim()).Where(s => s.Length > 0)]))]);

    public static List<RegionTintGrid> ReadRegionTints(XmlElement root) =>
        [.. Children(Child(root, "RegionTintMaps")).Select(i => new RegionTintGrid(Str(i, "TintMapType"), Str(i, "RegionTintMapFilename"), Vec2(i, "WorldAABBMin"), Vec2(i, "WorldAABBMax"),
            Int(Child(i, "StreamingDesc"), "NumberOfTilesX"), Int(Child(i, "StreamingDesc"), "NumberOfTilesY"), Vec2(Child(i, "StreamingDesc"), "TileSize")))];

    public static (List<ScenicVolume>, List<ScenicView>) ReadScenic(XmlElement root) =>
        ([.. Children(Child(root, "Volumes")).Select(v => new ScenicVolume(Str(v, "Name"), Bool(v, "AttachToCamera"),
            [.. Children(Child(v, "PrimitiveVolumes")).Select(p => new ScenicPrimitive(Str(p, "VolumeType"), Vec3(p, "Position"), Vec3(p, "Orientation"), Vec3(p, "Scale")))]))],
        [.. Children(Child(root, "ScenicViews")).Select(v => new ScenicView(Str(v, "Name"), Str(v, "PlayerVolume"), Str(v, "SpawnVolume"), Bool(v, "Disabled")))]);

    public static List<ParkingSpline> ReadParking(XmlElement root) =>
        [.. Children(Child(root, "ParkingSplineVector")).Select((s, i) => new ParkingSpline(i,
            [.. Children(Child(s, "vOffsets")).Select(p => new Vector3(Attr(p, "x"), Attr(p, "y"), Attr(p, "z")))],
            Str(s, "SplineFlags").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))];

    public static (List<SprinklerType>, List<string>) ReadSprinklers(XmlElement root) =>
        ([.. Children(Child(root, "Types")).Select(t => new SprinklerType(t.GetAttribute("key"), Str(t, "Type"), FloatOrNull(Child(t, "Range"), "MinRequestRange"),
            FloatOrNull(Child(t, "Range"), "MaxRequestRange"), FloatOrNull(Child(t, "Range"), "DefaultRange"), FloatOrNull(Child(t, "Arc"), "Arc"), Float(t, "WetnessLifetime"),
            Float(t, "WetnessTarget"), Float(t, "WetnessSpeed"), Float(t, "WetnessFalloff"), [.. Children(Child(t, "VFXOptions")).Select(v => Str(v, "VFXName")).Where(s => s.Length > 0)]))],
        [.. Children(Child(root, "ModelMappings")).Select(m => m.GetAttribute("key")).Where(s => s.Length > 0)]);

    public static List<DiffractionProfile> ReadDiffraction(XmlElement root) =>
        [.. Children(Child(root, "ProfileList")).Select(p => new DiffractionProfile(Str(p, "ProfileName"), Int(p, "ProfileIndex"), Vec2(p, "GratingSlitWidth"), Vec2(p, "GratingSpaceWidth"),
            Float(p, "GratingN"), Bool(p, "GratingIsOnClearCoat")))];

    public static List<GlintProfile> ReadGlints(XmlElement root) =>
        [.. Children(Child(root, "ProfileList")).Select(p => new GlintProfile(Str(p, "ProfileName"), Int(p, "ProfileIndex"), Int(p, "WetnessBehaviour"), FloatOr(p, "PeakBrightnessScale", 1f),
            [.. Enumerable.Range(0, 4).Select(k => Float(p, $"SubProfile{k}_MicrofacetDensity"))], [.. Enumerable.Range(0, 4).Select(k => Float(p, $"SubProfile{k}_DensityRandomization"))]))];

    public static Dictionary<string, string[]> ReadVisualSettings(string text)
    {
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            string line = raw;
            int cut = line.IndexOf('#');
            if (cut >= 0) line = line[..cut];
            cut = line.IndexOf("//", StringComparison.Ordinal);
            if (cut >= 0) line = line[..cut];
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !(char.IsAsciiLetter(parts[0][0]) || parts[0][0] == '_')) continue;
            result.TryAdd(parts[0], parts[1..]);
        }
        return result;
    }

    public float? Visual(string key) =>
        VisualSettings.TryGetValue(key, out var v) && v.Length > 0 && float.TryParse(v[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : null;

    public static WorldEnv Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var docs = EnvironmentDocuments.Load(index, gameRoot, keep: Roots.Contains);
        var sources = new Dictionary<string, string>();
        List<FogProfile> profiles = [];
        List<FogVolume> volumes = [];
        List<CustomCloudGroup> clouds = [];
        List<TrainConfig> trains = [];
        List<TrainGroup> groups = [];
        List<ProceduralTag> tags = [];
        int objects = 0, plants = 0;
        List<RegionTintGrid> tints = [];
        List<ScenicVolume> scenicVolumes = [];
        List<ScenicView> scenicViews = [];
        List<ParkingSpline> parking = [];
        List<SprinklerType> sprinklers = [];
        List<string> sprinklerModels = [];
        List<DiffractionProfile> diffraction = [];
        List<GlintProfile> glints = [];
        foreach (var d in docs)
        {
            var root = d.Document.DocumentElement!;
            sources.TryAdd(d.Root, d.Source);
            switch (d.Root)
            {
                case "FogVolumeProfileList": profiles = GameShapes.ReadFogProfiles(root); break;
                case "CScatteringTransmittance__FogVolumeListData": volumes = ReadFogVolumes(root); break;
                case "CustomClouds": clouds = ReadClouds(root); break;
                case "CTrainConfigs": (trains, groups) = ReadTrains(root); break;
                case "CProceduralInfo":
                    tags = [.. Children(Child(root, "procTagTable")).Select(t => new ProceduralTag(Str(t, "name"), Str(t, "procObjTag") is { Length: > 0 } o ? o : null, Str(t, "plantTag") is { Length: > 0 } p ? p : null))];
                    objects = Children(Child(root, "procObjInfos")).Count();
                    plants = Children(Child(root, "plantInfos")).Count();
                    break;
                case "RegionTintMap": tints = ReadRegionTints(root); break;
                case "CScenicViewManager": (scenicVolumes, scenicViews) = ReadScenic(root); break;
                case "CParkingSplines": parking = ReadParking(root); break;
                case "Sprinklers__RootData": (sprinklers, sprinklerModels) = ReadSprinklers(root); break;
                case "DiffractionProfiles": diffraction = ReadDiffraction(root); break;
                case "GlintsProfiles": glints = ReadGlints(root); break;
            }
        }
        volumes = [.. volumes.Select(v => v.Profile >= 0 && v.Profile < profiles.Count ? v with { ProfileName = profiles[v.Profile].Name } : v)];
        var visual = new Dictionary<string, string[]>();
        foreach (var e in index.Where(e => e.Kind == Carve.ResourceKind.Text && e.Archive.Equals(Timecycles.CommonArchive, StringComparison.OrdinalIgnoreCase)))
        {
            string text;
            try { text = System.Text.Encoding.UTF8.GetString(e.ReadAll(Path.Combine(gameRoot, e.Archive))); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { continue; }
            if (!text.Contains("Visual Configuration Table", StringComparison.Ordinal) && !text.Contains("heightReflect.width", StringComparison.Ordinal)) continue;
            visual = ReadVisualSettings(text);
            sources.TryAdd("visualsettings", e.Display);
            break;
        }
        return new WorldEnv
        {
            Sources = sources, FogProfiles = profiles, FogVolumes = volumes, CloudGroups = clouds, Trains = trains, TrainGroups = groups, ProceduralTags = tags, ProceduralObjects = objects,
            ProceduralPlants = plants, RegionTints = tints, ScenicVolumes = scenicVolumes, ScenicViews = scenicViews, ParkingSplines = parking, Sprinklers = sprinklers, SprinklerModels = sprinklerModels,
            Diffraction = diffraction, Glints = glints, VisualSettings = visual,
        };
    }
}
