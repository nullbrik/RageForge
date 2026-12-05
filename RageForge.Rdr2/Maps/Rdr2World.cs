/* RAGEFORGE - RDR2 World */

using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Rage.World;

namespace RageForge.Rdr2.Maps;

public readonly record struct Rdr2ModelSource(Rdr2File File, uint Piece);

public sealed class Rdr2World
{
    private static readonly string[] Indexed = [".ydr", ".ydd", ".yft", ".ytd"];

    private readonly Dictionary<(uint Hash, string Extension), Rdr2File> _files;
    private readonly Dictionary<uint, Archetype> _archetypes;
    private readonly Rdr2File[] _maps;
    private readonly Dictionary<uint, uint> _textureParents;
    private readonly Dictionary<uint, Rdr2Interior> _interiors;

    private Rdr2World(Dictionary<(uint, string), Rdr2File> files, Dictionary<uint, Archetype> archetypes, Rdr2File[] maps, MapLodIndex index,
        int unreadableTypes, int unreadableMaps, int skippedEntities, Dictionary<uint, uint> textureParents,
        Dictionary<uint, Rdr2Interior> interiors, IReadOnlyList<Rdr2CullBox> cullBoxes, int interiorInstances)
    {
        _interiors = interiors;
        CullBoxes = cullBoxes;
        InteriorInstances = interiorInstances;
        _files = files;
        _textureParents = textureParents;
        _archetypes = archetypes;
        _maps = maps;
        Index = index;
        UnreadableTypes = unreadableTypes;
        UnreadableMaps = unreadableMaps;
        SkippedEntities = skippedEntities;
    }

    public MapLodIndex Index { get; }
    public Rdr2Weathers Weathers { get; private init; } = Rdr2Weathers.None;
    public IReadOnlyList<Rdr2DistantLight> DistantLights { get; private init; } = [];

    public static readonly string[] WaterFiles = [@"data\levels\rdr3\water.xml", @"data\levels\rdr3\waterguama.xml"];

    public IReadOnlyList<byte[]> Water { get; private init; } = [];

    public static List<byte[]> ReadWater(IEnumerable<Rdr2File> files)
    {
        var found = new Dictionary<string, Rdr2File>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files.Where(f => !f.Entry.IsArchive && !f.Entry.IsDirectory && f.Entry.Extension == ".xml")
                     .OrderBy(f => f.Path.StartsWith("update_", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            foreach (string name in WaterFiles)
                if (f.Path.EndsWith(@"\" + name, StringComparison.OrdinalIgnoreCase))
                    found.TryAdd(name, f);
        var result = new List<byte[]>();
        foreach (string name in WaterFiles)
            if (found.TryGetValue(name, out var file))
            {
                try
                {
                    result.Add(file.Read());
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
                {
                }
            }
        return result;
    }
    public int ArchetypeCount => _archetypes.Count;
    public int UnreadableTypes { get; }
    public int UnreadableMaps { get; }
    public int SkippedEntities { get; }
    public int TextureParentCount => _textureParents.Count;
    public int InteriorCount => _interiors.Count;
    public int InteriorInstances { get; }
    public IReadOnlyList<Rdr2CullBox> CullBoxes { get; }
    public int ScriptedMaps { get; private init; }

    public static readonly uint ParentListHash = Joaat.Hash("gtxd");

    public static bool IsParentList(Rdr2File f) => !f.Entry.IsDirectory && !f.Entry.IsArchive && f.Entry.Hash == ParentListHash;

    public static Dictionary<uint, uint> ReadTextureParents(IEnumerable<Rdr2File> files)
    {
        var parents = new Dictionary<uint, uint>();
        foreach (var f in files.Where(IsParentList).OrderBy(f => IsBaseLevel(f) ? 0 : 1).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                TextureParents.AddTo(parents, TextureParents.Read(f.Read()));
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException or System.Xml.XmlException)
            {
            }
        }
        return parents;
    }

    public static bool IsBaseLevel(Rdr2File f) =>
        f.Path.StartsWith("levels_", StringComparison.OrdinalIgnoreCase) && f.Path.Contains(@"\levels\", StringComparison.OrdinalIgnoreCase);

    public static bool IsMap(Rdr2File f) => f.Entry.IsResource && f.Entry.Extension == ".ymap";

    public static IEnumerable<Rdr2File> BaseMaps(IEnumerable<Rdr2File> files, IReadOnlySet<string>? enabledArchives = null) =>
        files.Where(f => IsMap(f) && IsBaseLevel(f) && (enabledArchives is null || Rdr2LevelFiles.LevelArchive(f) is not { } archive || enabledArchives.Contains(archive)))
            .GroupBy(f => f.Entry.Hash)
            .Select(g => g.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).First())
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase);

    public static Rdr2World Build(IEnumerable<Rdr2File> files, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var all = files as IReadOnlyCollection<Rdr2File> ?? [.. files];
        var textureParents = ReadTextureParents(all);
        var ordered = all.Where(f => !f.Entry.IsArchive && f.Entry.IsResource)
            .OrderBy(f => IsBaseLevel(f) ? 0 : 1)
            .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var index = new Dictionary<(uint, string), Rdr2File>();
        foreach (var f in ordered)
            if (Indexed.Contains(f.Entry.Extension))
                index.TryAdd((f.Entry.Hash, f.Entry.Extension), f);

        var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) };
        var types = ordered.Where(f => f.Entry.Extension == ".ytyp").ToList();
        var read = new (List<Archetype> Archetypes, List<Rdr2Interior> Interiors)?[types.Count];
        int done = 0, unreadableTypes = 0;
        Parallel.For(0, types.Count, options, i =>
        {
            try
            {
                read[i] = Rdr2MapTypes.ReadAll(types[i].ReadResource());
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
            {
                Interlocked.Increment(ref unreadableTypes);
            }
            int d = Interlocked.Increment(ref done);
            if (d % 200 == 0)
                progress?.Report($"Reading map types {d:N0}/{types.Count:N0}...");
        });
        var archetypes = new Dictionary<uint, Archetype>();
        var interiors = new Dictionary<uint, Rdr2Interior>();
        foreach (var r in read)
        {
            if (r is not { } types0) continue;
            foreach (var a in types0.Archetypes)
                archetypes.TryAdd(a.Name, a);
            foreach (var mlo in types0.Interiors)
                interiors.TryAdd(mlo.Name, mlo);
        }

        var dataFiles = Rdr2LevelFiles.DataFiles(all);
        var mapFiles = BaseMaps(ordered, Rdr2LevelFiles.EnabledArchives(dataFiles)).ToList();
        var summaries = new MapLodSummary?[mapFiles.Count];
        var lights = new Rdr2MapLights?[mapFiles.Count];
        int unreadableMaps = 0, skipped = 0, interiorInstances = 0, scripted = 0;
        done = 0;
        Parallel.For(0, mapFiles.Count, options, i =>
        {
            try
            {
                var meta = Rsc8Meta.Read(mapFiles[i].ReadResource());
                var map = Rdr2MapData.Read(meta);
                var found = Rdr2LodLights.Read(meta);
                if (!found.IsEmpty) lights[i] = found;
                summaries[i] = MapLodSummary.Of(map, Rdr2MapData.IsLodInParentMap);
                if (Rdr2MapData.IsScripted(map)) Interlocked.Increment(ref scripted);
                Interlocked.Add(ref skipped, map.SkippedEntities);
                Interlocked.Add(ref interiorInstances, map.Interiors.Count);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
            {
                Interlocked.Increment(ref unreadableMaps);
            }
            int d = Interlocked.Increment(ref done);
            if (d % 250 == 0)
                progress?.Report($"Indexing map placements {d:N0}/{mapFiles.Count:N0}...");
        });
        var kept = new List<Rdr2File>();
        var keptSummaries = new List<MapLodSummary>();
        var keptLights = new List<Rdr2MapLights>();
        for (int i = 0; i < mapFiles.Count; i++)
            if (summaries[i] is { } s)
            {
                kept.Add(mapFiles[i]);
                keptSummaries.Add(s);
                keptLights.Add(lights[i] ?? Rdr2MapLights.Empty);
            }
        progress?.Report("Linking map levels of detail...");
        var lodIndex = MapLodIndex.Build(keptSummaries);
        progress?.Report("Reading weathers...");
        var weathers = Rdr2Weathers.Read(all);
        return new Rdr2World(index, archetypes, [.. kept], lodIndex, unreadableTypes, unreadableMaps, skipped, textureParents,
            interiors, Rdr2CullBoxes.Load(dataFiles), interiorInstances)
        {
            Weathers = weathers,
            Water = ReadWater(all),
            ScriptedMaps = scripted,
            DistantLights = [.. keptLights.SelectMany(l => l.Distant)],
            _lights = [.. keptLights],
        };
    }

    private Rdr2MapLights[] _lights = [];

    public bool HasLodLights(int map) => map >= 0 && map < _lights.Length && _lights[map].Lod.Length > 0 && LightParent(map) >= 0;

    public IEnumerable<(Rdr2DistantLight Distant, Rdr2LodLight Lod)> LodLightsOf(int map)
    {
        if (!HasLodLights(map)) yield break;
        var lod = _lights[map].Lod;
        var distant = _lights[LightParent(map)].Distant;
        for (int i = 0; i < lod.Length && i < distant.Length; i++)
            yield return (distant[i], lod[i]);
    }

    public IEnumerable<int> LodLightMaps()
    {
        for (int i = 0; i < _lights.Length; i++)
            if (HasLodLights(i))
                yield return i;
    }

    private int LightParent(int map) => Index.ParentMapOf(map);

    public Rdr2File MapFile(int map) => _maps[map];

    public string NameOfMap(int map) => Path.GetFileNameWithoutExtension(_maps[map].Entry.Name);

    public int MapOf(Rdr2File file)
    {
        for (int i = 0; i < _maps.Length; i++)
            if (ReferenceEquals(_maps[i], file) || _maps[i].Path.Equals(file.Path, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    public MapPlacements ReadMap(int map) => Rdr2MapData.Read(_maps[map].ReadResource());

    public List<int> MapsAt(Vector3 eye)
    {
        var culled = Rdr2CullBoxes.Culled(CullBoxes, eye);
        if (culled.Count == 0) return Index.MapsAt(new Vector2(eye.X, eye.Y));
        return Index.MapsAt(new Vector2(eye.X, eye.Y), map =>
        {
            for (int at = map; at >= 0; at = Index.ParentMapOf(at))
                if (culled.Contains(Index.Map(at).Name)) return false;
            return true;
        });
    }

    public Rdr2Interior? Interior(uint archetype) => _interiors.GetValueOrDefault(archetype);

    public List<Rdr2PlacedEntity> Expand(MapPlacements map, int count = int.MaxValue)
    {
        var placements = map.Placements;
        count = Math.Min(count, placements.Count);
        var interiors = new Dictionary<int, InteriorPlacement>();
        foreach (var i in map.Interiors)
            interiors.TryAdd(i.Index, i);
        var list = new List<Rdr2PlacedEntity>(count);
        for (int i = 0; i < count; i++)
        {
            var p = placements[i];
            if (!interiors.TryGetValue(i, out var instance))
            {
                list.Add(new Rdr2PlacedEntity(p, i, float.PositiveInfinity));
                continue;
            }
            if (Interior(p.Archetype) is not { } mlo) continue;
            foreach (var child in mlo.DefaultEntities(instance.DefaultEntitySets))
            {
                float distance = child.LodDistance > 0 ? child.LodDistance : Archetype(child.Archetype)?.LodDistance ?? 0f;
                list.Add(new Rdr2PlacedEntity(Rdr2Interiors.PlaceIn(child, p), i, distance > 0 ? distance : float.PositiveInfinity));
            }
        }
        return list;
    }

    public Rdr2File? File(uint hash, string extension) => _files.GetValueOrDefault((hash, extension));

    public Archetype? Archetype(uint hash) => _archetypes.GetValueOrDefault(hash);

    public Rdr2ModelSource? ModelOf(Archetype archetype) => archetype.Asset switch
    {
        ArchetypeAsset.Drawable => File(archetype.AssetName, ".ydr") is { } ydr ? new Rdr2ModelSource(ydr, 0) : null,
        ArchetypeAsset.Fragment => File(archetype.AssetName, ".yft") is { } yft ? new Rdr2ModelSource(yft, 0) : null,
        ArchetypeAsset.DrawableDictionary => File(archetype.DrawableDictionary, ".ydd") is { } ydd ? new Rdr2ModelSource(ydd, archetype.AssetName) : null,
        _ => null,
    };

    public Rdr2File? TextureDictionary(Archetype archetype) =>
        archetype.TextureDictionary != 0 ? File(archetype.TextureDictionary, ".ytd") : null;

    public IEnumerable<Rdr2File> TextureDictionaries(Archetype archetype) => TextureDictionaries(archetype.TextureDictionary);

    public IEnumerable<Rdr2File> TextureDictionaries(uint dictionary)
    {
        foreach (var hash in TextureParents.Chain(_textureParents, dictionary))
            if (File(hash, ".ytd") is { } ytd)
                yield return ytd;
    }
}
