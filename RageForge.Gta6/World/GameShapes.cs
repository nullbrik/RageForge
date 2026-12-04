/* RAGEFORGE - Game Shapes */

using System.Numerics;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using static RageForge.Gta6.World.EnvironmentDocuments;

namespace RageForge.Gta6.World;

public enum GameShapeKind
{
    Box,
    AxisBox,
    Sphere,
    Ellipsoid,
    Capsule,
    Cylinder,
    Prism,
    Compound,
}

public sealed record GameShape(GameShapeKind Kind, Vector3 Centre, Vector3 Extents, Vector3 Rotation, Vector3 Start, Vector3 End, float Radius, IReadOnlyList<Vector2> Outline, float BaseZ, float Height,
    IReadOnlyList<GameShape> Children)
{
    public Matrix4x4 RotationMatrix => Matrix4x4.CreateRotationX(Rotation.X) * Matrix4x4.CreateRotationY(Rotation.Y) * Matrix4x4.CreateRotationZ(Rotation.Z);

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        switch (Kind)
        {
            case GameShapeKind.AxisBox:
                {
                    var e = Vector3.Abs(Extents);
                    return (Centre - e, Centre + e);
                }
            case GameShapeKind.Sphere:
                return (Centre - new Vector3(MathF.Abs(Radius)), Centre + new Vector3(MathF.Abs(Radius)));
            case GameShapeKind.Box or GameShapeKind.Ellipsoid:
                {
                    var m = RotationMatrix;
                    var e = Vector3.Abs(Extents);
                    var h = new Vector3(
                        MathF.Abs(m.M11) * e.X + MathF.Abs(m.M21) * e.Y + MathF.Abs(m.M31) * e.Z,
                        MathF.Abs(m.M12) * e.X + MathF.Abs(m.M22) * e.Y + MathF.Abs(m.M32) * e.Z,
                        MathF.Abs(m.M13) * e.X + MathF.Abs(m.M23) * e.Y + MathF.Abs(m.M33) * e.Z);
                    return (Centre - h, Centre + h);
                }
            case GameShapeKind.Capsule or GameShapeKind.Cylinder:
                {
                    var r = new Vector3(MathF.Abs(Radius));
                    return (Vector3.Min(Start, End) - r, Vector3.Max(Start, End) + r);
                }
            case GameShapeKind.Prism:
                {
                    if (Outline.Count == 0) return default;
                    var lo = new Vector2(Outline.Min(v => v.X), Outline.Min(v => v.Y));
                    var hi = new Vector2(Outline.Max(v => v.X), Outline.Max(v => v.Y));
                    return (new Vector3(lo, MathF.Min(BaseZ, BaseZ + Height)), new Vector3(hi, MathF.Max(BaseZ, BaseZ + Height)));
                }
            default:
                {
                    if (Children.Count == 0) return default;
                    var b = Children.Select(c => c.Bounds()).ToList();
                    return (b.Select(x => x.Min).Aggregate(Vector3.Min), b.Select(x => x.Max).Aggregate(Vector3.Max));
                }
        }
    }
}

public sealed record GameShapeFog(uint Profile, string? ProfileName, float Density, float Falloff, float Anisotropy, Vector3 NoiseOffset, float NoiseScale, uint Scattering, uint Colour,
    Vector3 FadeMin, Vector3 FadeMax, bool ActiveByDefault);

public sealed record GameShapeModifier(uint Modifier, string? Name, float Alpha);

public sealed record GameShapeComponent(uint Struct, JsonObject? Fields)
{
    public GameShapeFog? Fog { get; init; }
    public IReadOnlyList<GameShapeModifier> Modifiers { get; init; } = [];
    public uint Location { get; init; }
    public (string Key, string Label)? LocationName { get; init; }

    public string? Name => GameShapes.StructName(Struct);
}

public sealed record GameShapeNode(uint Id, uint Name, uint Comment, GameShape? Shape, IReadOnlyList<GameShapeComponent> Components);

public sealed record GameShapeLayerDef(string Source, string Filename, uint NameHash, uint Layer, uint Flags, Vector3 Min, Vector3 Max, float StreamDistance);

public sealed record GameShapeFile(string Source, uint Name, uint Layer, IReadOnlyList<GameShapeNode> Nodes)
{
    public string? Filename { get; set; }
}

public sealed record FogProfile(uint Id, string Name, float Anisotropy, float DropletDensity, float DropletVariance, float DiffusionIntensity, float ScatteringBlend, float AbsorptionBlend,
    Vector3 Scattering, Vector3 Absorption, int InteriorExteriorMode);

public sealed class GameShapes
{
    public const uint LayerDefEntry = 0x78ba5fa7;
    public const uint FileRoot = 0xd52b2d2f;
    public const uint NodeStruct = 0xb55501c9;
    public const uint Box = 0x101f5ed6;
    public const uint AxisBox = 0x6e2015c9;
    public const uint Sphere = 0x02913244;
    public const uint Ellipsoid = 0x136a6035;
    public const uint Capsule = 0x249a5c08;
    public const uint Cylinder = 0xff9b7a19;
    public const uint Prism = 0xfc24fa58;
    public const uint Compound = 0xc0fe39fd;
    public const uint FogComponent = 0x9af9c1ec;
    public const uint TimecycleComponent = 0xcfa02b8a;
    public const uint RegionComponent = 0xb9a10baf;
    public const uint LocationComponent = 0x0ae8664a;

    private const uint NameMember = 0xacec22be, LayerMember = 0x19579573, NodesMember = 0x2feea5d2, IdMember = 0xe30a73b2, ShapeMember = 0xab0b13d9, ComponentsMember = 0x183b01c0,
        CommentMember = 0xa786abd5, CentreMember = 0x82dcc546, RotationMember = 0x8d559faf, ExtentsMember = 0xd51b48db, RadiusMember = 0xbb6af9a2, RadiiMember = 0x7c884847,
        EndMember = 0x1a68c028, VertsMember = 0x6120cade, BaseZMember = 0x01b43d17, HeightMember = 0xf187b0d3, ChildrenMember = 0xc5a04dc4,
        FogProfileMember = 0xc216579a, FogScatteringMember = 0x3fef0e09, FogColourMember = 0x4e036667, FogAnisotropyMember = 0x9166a01b, FogFadeMinMember = 0x743ca3a4,
        FogFadeMaxMember = 0xd87a2c7a, FogActiveMember = 0x7a4c66f2, RegionLocationMember = 0x9feae987, RegionSubLocationMember = 0x1ee7be1e,
        LayerFileMember = 0x05809264, LayerHashMember = 0xaebe582a, LayerNameMember = 0x827ad7fc, LayerFlagsMember = 0x87d5ff24, LayerMinMember = 0x458aed78,
        LayerMaxMember = 0x48a60f7b, LayerDistanceMember = 0x4aff5da3;

    public static uint Exact(string text)
    {
        uint h = 0;
        foreach (char c in text)
        {
            h += c;
            h += h << 10;
            h ^= h >> 6;
        }
        h += h << 3;
        h ^= h >> 11;
        h += h << 15;
        return h;
    }

    public static string? StructName(uint hash) => hash switch
    {
        NodeStruct => "GameShape__Node",
        Box => "GameShape__OBB",
        AxisBox => "GameShape__AABB",
        Sphere => "GameShape__Sphere",
        Ellipsoid => "GameShape__Ellipsoid",
        Capsule => "GameShape__Capsule",
        Cylinder => "GameShape__Cylinder",
        Prism => "GameShape__Poly",
        FogComponent => "GameShape__Data__Fog",
        0x512c53e8 => "GameShape__Data__ContentTags",
        0x2f402c50 => "GameShape__Data__Dispatch",
        0x8a42cc1b => "GameShape__Data__Property",
        TimecycleComponent => "timecycle_modifiers",
        RegionComponent => "map_region",
        LocationComponent => "location",
        0xb24b154c => "dirt_humidity",
        0x8b25d24b => "minimap_floor",
        0xfdc2142e => "ped_cluster",
        _ => null,
    };

    public IReadOnlyList<GameShapeLayerDef> Layers { get; init; } = [];
    public IReadOnlyList<GameShapeFile> Files { get; init; } = [];
    public IReadOnlyList<FogProfile> FogProfiles { get; init; } = [];
    public IReadOnlyDictionary<uint, (string Key, string Label)> Locations { get; init; } = new Dictionary<uint, (string, string)>();

    public IEnumerable<(GameShapeFile File, GameShapeNode Node, GameShapeComponent Component)> Components(uint structHash) =>
        Files.SelectMany(f => f.Nodes.SelectMany(n => n.Components.Where(c => c.Struct == structHash).Select(c => (f, n, c))));

    public static List<FogProfile> ReadFogProfiles(System.Xml.XmlElement root) =>
        [.. Items(Child(root, "ProfileList")).Select(i => new FogProfile((uint)Math.Max(0, Int(i, "UUID")), Str(i, "Name"), Float(i, "Anisotropy"), Float(i, "WaterDropletDensity"),
            Float(i, "WaterDropletVariance"), Float(i, "DiffusionIntensity"), Float(i, "ScatteringColorBlend"), Float(i, "AbsorptionColorBlend"),
            Child(i, "Scattering") is null ? Vector3.One : Vec3(i, "Scattering"), Vec3(i, "Absorption"), Int(i, "IntExtMode")))];

    public static Dictionary<uint, (string, string)> ReadLocations(System.Xml.XmlElement root)
    {
        var result = new Dictionary<uint, (string, string)>();
        foreach (var i in Items(Child(root, "LocationNames")))
        {
            string key = i.GetAttribute("key"), label = Str(i, "Name");
            if (key.Length == 0 || label.Length == 0) continue;
            result.TryAdd(Exact(key), (key, label));
            result.TryAdd(RageForge.Core.Hashing.Joaat.Hash(key), (key, label));
            result.TryAdd(RageForge.Core.Hashing.Joaat.Hash(label), (key, label));
        }
        return result;
    }

    private sealed class Reader(PsoFile pso)
    {
        public readonly PsoFile Pso = pso;
        public readonly MetaJson Json = new(pso);

        public int? Off(uint structHash, uint member) => Pso.Structs.GetValueOrDefault(structHash)?.OffsetOf(member);

        public int At(uint structHash, uint member, int fallback) => Off(structHash, member) ?? fallback;

        public Vector3 V3(int o) => new(Pso.F32(o), Pso.F32(o + 4), Pso.F32(o + 8));

        public Vector3 V3(int o, uint structHash, uint member) => Off(structHash, member) is { } m ? V3(o + m) : default;

        public float F(int o, uint structHash, uint member) => Off(structHash, member) is { } m ? Pso.F32(o + m) : 0f;
    }

    private static GameShape? ReadShape(Reader r, uint hash, int o, int depth)
    {
        if (depth > 4) return null;
        var p = r.Pso;
        GameShape Make(GameShapeKind kind, Vector3 centre = default, Vector3 extents = default, Vector3 rotation = default, Vector3 start = default, Vector3 end = default, float radius = 0,
            IReadOnlyList<Vector2>? outline = null, float baseZ = 0, float height = 0, IReadOnlyList<GameShape>? children = null) =>
            new(kind, centre, extents, rotation, start, end, radius, outline ?? [], baseZ, height, children ?? []);
        switch (hash)
        {
            case Box:
                return Make(GameShapeKind.Box, r.V3(o, hash, CentreMember), r.V3(o + r.At(hash, ExtentsMember, 0x30)), r.V3(o, hash, RotationMember));
            case AxisBox:
                return Make(GameShapeKind.AxisBox, r.V3(o + r.At(hash, CentreMember, 0x10)), r.V3(o + r.At(hash, ExtentsMember, 0x20)));
            case Sphere:
                return Make(GameShapeKind.Sphere, r.V3(o, hash, CentreMember), radius: r.F(o, hash, RadiusMember));
            case Ellipsoid:
                return Make(GameShapeKind.Ellipsoid, r.V3(o, hash, CentreMember), r.V3(o, hash, RadiiMember), r.V3(o, hash, RotationMember));
            case Capsule or Cylinder:
                return Make(hash == Capsule ? GameShapeKind.Capsule : GameShapeKind.Cylinder, start: r.V3(o + r.At(hash, Exact("Start"), 0x10)), end: r.V3(o + r.At(hash, EndMember, 0x20)),
                    radius: p.F32(o + r.At(hash, RadiusMember, 0x30)));
            case Prism:
                {
                    int v = r.At(hash, VertsMember, 0x08);
                    var outline = new List<Vector2>();
                    if (p.Resolve(p.U64(o + v)) is { } at)
                    {
                        int n = Math.Min((int)p.U16(o + v + 8), 65536);
                        for (int i = 0; i < n && at + 16 * i + 8 <= p.Data.Length; i++) outline.Add(new Vector2(p.F32(at + 16 * i), p.F32(at + 16 * i + 4)));
                    }
                    return Make(GameShapeKind.Prism, outline: outline, baseZ: r.F(o, hash, BaseZMember), height: r.F(o, hash, HeightMember));
                }
            case Compound:
                {
                    int c = r.At(hash, ChildrenMember, 0x08);
                    var children = new List<GameShape>();
                    if (p.Resolve(p.U64(o + c)) is { } at)
                    {
                        int n = Math.Min((int)p.U16(o + c + 8), 1024);
                        for (int i = 0; i < n; i++)
                            if (p.Locate(p.U64(at + 8 * i)) is { } child && ReadShape(r, child.Struct, child.Offset, depth + 1) is { } s) children.Add(s);
                    }
                    return Make(GameShapeKind.Compound, children: children);
                }
            default:
                return null;
        }
    }

    private static GameShapeFog ReadFog(Reader r, int o, IReadOnlyDictionary<uint, string> profiles)
    {
        var p = r.Pso;
        int F(uint member, int fallback) => o + r.At(FogComponent, member, fallback);
        uint profile = p.U32(F(FogProfileMember, 0xd8));
        return new GameShapeFog(profile, profiles.GetValueOrDefault(profile), p.F32(F(Exact("Density"), 0xb8)), p.F32(F(Exact("Falloff"), 0xbc)), p.F32(F(FogAnisotropyMember, 0xb0)),
            r.V3(F(Exact("NoiseOffset"), 0x40)), p.F32(F(Exact("NoiseScale"), 0xcc)), p.U32(F(FogScatteringMember, 0xa0)), p.U32(F(FogColourMember, 0xa4)),
            r.V3(F(FogFadeMinMember, 0x20)), r.V3(F(FogFadeMaxMember, 0x30)), F(FogActiveMember, 0xd6) < p.Data.Length && p.Data[F(FogActiveMember, 0xd6)] != 0);
    }

    public static List<GameShapeLayerDef> ReadLayers(string source, PsoFile pso)
    {
        var r = new Reader(pso);
        var result = new List<GameShapeLayerDef>();
        foreach (int o in pso.Objects(LayerDefEntry))
        {
            int file = o + r.At(LayerDefEntry, LayerFileMember, 0);
            int end = file;
            while (end < pso.Data.Length && end < file + 256 && pso.Data[end] != 0) end++;
            result.Add(new GameShapeLayerDef(source, System.Text.Encoding.ASCII.GetString(pso.Data, file, end - file), pso.U32(o + r.At(LayerDefEntry, LayerNameMember, 0x104)),
                pso.U32(o + r.At(LayerDefEntry, LayerHashMember, 0x100)), pso.U32(o + r.At(LayerDefEntry, LayerFlagsMember, 0x108)), r.V3(o + r.At(LayerDefEntry, LayerMinMember, 0x110)),
                r.V3(o + r.At(LayerDefEntry, LayerMaxMember, 0x120)), pso.F32(o + r.At(LayerDefEntry, LayerDistanceMember, 0x130))));
        }
        return result;
    }

    public static GameShapeFile? ReadFile(string source, PsoFile pso, IReadOnlyDictionary<uint, string> profiles, IReadOnlyDictionary<uint, string> modifiers,
        IReadOnlyDictionary<uint, (string, string)> locations)
    {
        if (pso.Objects(FileRoot).FirstOrDefault(-1) is not (>= 0 and var root)) return null;
        var r = new Reader(pso);
        int nodes = r.At(FileRoot, NodesMember, 0x10);
        int nodeSize = pso.Structs.GetValueOrDefault(NodeStruct)?.Size ?? 0;
        var list = new List<GameShapeNode>();
        if (nodeSize > 0 && pso.Resolve(pso.U64(root + nodes + 8)) is { } baseAt)
        {
            int count = (int)Math.Min(pso.U32(root + nodes), 100_000);
            int nName = r.At(NodeStruct, NameMember, 0x10), nId = r.At(NodeStruct, IdMember, 0x14), nShape = r.At(NodeStruct, ShapeMember, 0x18),
                nComps = r.At(NodeStruct, ComponentsMember, 0x20), nComment = r.At(NodeStruct, CommentMember, 0x30);
            int? locationName = r.Off(LocationComponent, Exact("locationName"));
            for (int i = 0; i < count; i++)
            {
                int n = baseAt + i * nodeSize;
                if (n + nodeSize > pso.Data.Length) break;
                var shape = pso.Locate(pso.U64(n + nShape)) is { } s ? ReadShape(r, s.Struct, s.Offset, 0) : null;
                var comps = new List<GameShapeComponent>();
                if (pso.Resolve(pso.U64(n + nComps + 8)) is { } cAt)
                {
                    int cc = (int)Math.Min(pso.U32(n + nComps), 1024);
                    for (int k = 0; k < cc; k++)
                    {
                        if (pso.Locate(pso.U64(cAt + 8 * k)) is not { } c) continue;
                        var fields = r.Json.Object(c.Struct, c.Offset, 2);
                        var comp = new GameShapeComponent(c.Struct, fields);
                        if (c.Struct == FogComponent) comp = comp with { Fog = ReadFog(r, c.Offset, profiles) };
                        else if (c.Struct == TimecycleComponent)
                            comp = comp with
                            {
                                Modifiers = [.. MetaJson.Items(fields?[FieldNames.Of(Exact("Modifiers"))]).Select(m => MetaJson.U(m?[FieldNames.Of(Exact("Modifier"))]) ?? 0).Zip(MetaJson.Items(fields?[FieldNames.Of(Exact("Modifiers"))]).Select(m => MetaJson.F(m?[FieldNames.Of(Exact("Alpha"))]) ?? 1f))
                                    .Select(x => new GameShapeModifier(x.First, modifiers.GetValueOrDefault(x.First), x.Second))],
                            };
                        else if (c.Struct == RegionComponent)
                        {
                            uint loc = MetaJson.U(fields?[FieldNames.Of(RegionLocationMember)]) ?? 0, sub = MetaJson.U(fields?[FieldNames.Of(RegionSubLocationMember)]) ?? 0;
                            comp = comp with { Location = loc, LocationName = locations.TryGetValue(loc, out var a) ? a : locations.TryGetValue(sub, out var b) ? b : null };
                        }
                        else if (c.Struct == LocationComponent && locationName is { } ln)
                        {
                            uint loc = pso.U32(c.Offset + ln);
                            comp = comp with { Location = loc, LocationName = locations.TryGetValue(loc, out var a) ? a : null };
                        }
                        comps.Add(comp);
                    }
                }
                list.Add(new GameShapeNode(pso.U32(n + nId), pso.U32(n + nName), pso.U32(n + nComment), shape, comps));
            }
        }
        return new GameShapeFile(source, pso.U32(root + r.At(FileRoot, NameMember, 0)), pso.U32(root + r.At(FileRoot, LayerMember, 0)), list);
    }

    public static GameShapes Load(IReadOnlyList<IndexEntry> index, string gameRoot, string archive = "levels.rpf")
    {
        var docs = EnvironmentDocuments.Load(index, gameRoot, keep: r => r is "FogVolumeProfileList" or "GameShape__Data__LocationNameLoopkup" or "timecycle_modifier_data");
        var profiles = docs.Where(d => d.Root == "FogVolumeProfileList").SelectMany(d => ReadFogProfiles(d.Document.DocumentElement!)).ToList();
        var locations = new Dictionary<uint, (string, string)>();
        foreach (var d in docs.Where(d => d.Root == "GameShape__Data__LocationNameLoopkup"))
            foreach (var (k, v) in ReadLocations(d.Document.DocumentElement!)) locations.TryAdd(k, v);
        var modifiers = new Dictionary<uint, string>();
        foreach (var d in docs.Where(d => d.Root == "timecycle_modifier_data"))
            foreach (var m in Timecycles.ReadModifiers(d.Document))
            {
                modifiers.TryAdd(Exact(m.Name), m.Name);
                modifiers.TryAdd(RageForge.Core.Hashing.Joaat.Hash(m.Name), m.Name);
            }
        var profileNames = profiles.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().Name);
        var layerKey = BitConverter.GetBytes(LayerDefEntry);
        var fileKey = BitConverter.GetBytes(FileRoot);
        var layers = new System.Collections.Concurrent.ConcurrentBag<(ulong, List<GameShapeLayerDef>)>();
        var files = new System.Collections.Concurrent.ConcurrentBag<(ulong, GameShapeFile)>();
        string path = Path.Combine(gameRoot, archive);
        Parallel.ForEach(index.Where(e => e.Kind == ResourceKind.Pso && e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase)), e =>
        {
            try
            {
                var data = e.ReadAll(path);
                var span = data.AsSpan();
                bool layer = span.IndexOf(layerKey) >= 0, file = span.IndexOf(fileKey) >= 0;
                if (!layer && !file || PsoFile.Parse(data) is not { } pso) return;
                if (layer && ReadLayers(e.Display, pso) is { Count: > 0 } l) layers.Add((e.Offset, l));
                if (file && ReadFile(e.Display, pso, profileNames, modifiers, locations) is { } f) files.Add((e.Offset, f));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        var layerList = layers.OrderBy(x => x.Item1).SelectMany(x => x.Item2).ToList();
        var fileList = files.OrderBy(x => x.Item1).Select(x => x.Item2).ToList();
        var names = new Dictionary<uint, string>();
        foreach (var l in layerList) names.TryAdd(l.NameHash, l.Filename);
        foreach (var f in fileList) f.Filename = names.GetValueOrDefault(f.Name);
        return new GameShapes { Layers = layerList, Files = fileList, FogProfiles = profiles, Locations = locations };
    }
}
