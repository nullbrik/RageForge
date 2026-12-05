/* RAGEFORGE - RDR2 Streamed World */

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using RageForge.Gta5;
using RageForge.Gta5.Maps;
using RageForge.Gta6.Ttpf;
using RageForge.Rage.World;
using RageForge.Rdr2.Maps;
using RageForge.Rdr2.Names;

namespace RageForge.Gui.Sources;

public sealed class Rdr2StreamedWorld : IStreamedWorld
{
    private const uint FullResolution = uint.MaxValue;
    private const long CachedEntities = 250_000;

    private readonly Rdr2World _world;
    private readonly Rdr2WorldLoader _loader;
    private readonly LruCache<int, MapPlacements?> _maps = new(CachedEntities, m => (m?.Placements.Count ?? 0) + 1);

    public Rdr2StreamedWorld(Rdr2World world, Rdr2Names names)
    {
        _world = world;
        _loader = new Rdr2WorldLoader(world, names, FullResolution);
    }

    public Rdr2World World => _world;

    public string Title => "RDR2";

    public Vector3 DefaultCenter { get; } = new(-300f, 790f, 118f);

    private MapLodIndex Index => _world.Index;

    public int EntityCount => Index.EntityCount;

    public Func<TtpfFormat, bool> NativeFormats
    {
        set => _loader.NativeFormats = value;
    }

    public float[] WaterTriangles => [];

    public IReadOnlyList<Vector4> WaterHoles => [];

    public float[] Lights => [];

    public List<int> MapsAt(Vector2 p) => Index.MapsAt(p);

    public List<int> MapsAt(Vector3 eye) => _world.MapsAt(eye);

    public int LevelOfMap(int map) => Index.LevelOfMap(map);

    public int ParentMapOf(int map) => Index.ParentMapOf(map);

    public Vector2 CenterOfMap(int map) => Index.CenterOfMap(map);

    public bool HasLodLights(int map) => false;

    public IEnumerable<Gta5LodLight> LodLightsOf(int map) => [];

    public RageForge.Core.Lighting.Timecycle? Weather(string name) => null;

    private MapPlacements? Map(int map) => _maps.GetOrAdd(map, at =>
    {
        try
        {
            return _world.ReadMap(at);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            return null;
        }
    });

    public ChunkBuild Build(int map, int level, int hour, CancellationToken ct)
    {
        var data = Map(map);
        var placements = data?.Placements ?? [];
        ct.ThrowIfCancellationRequested();
        int count = Math.Min(placements.Count, Index.Map(map).Count);
        int first = Index.BaseOf(map);
        var nodes = Enumerable.Range(first, count).Select(id => Gta5LodNode.From(id, Index.ParentOf(id), placements[id - first], _world.Archetype(placements[id - first].Archetype)?.LodDistance ?? 0f)).ToList();
        if (data is null || count == 0) return new ChunkBuild(null, false, nodes);
        var drawn = _world.Expand(data, count);
        if (drawn.Count == 0) return new ChunkBuild(null, false, nodes);
        var (scene, stats, _) = _loader.Build(drawn.ConvertAll(d => d.Placement), hour, Gta5MapIndex.SizeOf(level), ct,
            drawn.ConvertAll(d => first + d.Source), null, drawn.ConvertAll(d => d.MaxDistance));
        return new ChunkBuild(scene.Instances.Count == 0 ? null : scene, stats.Timed > 0, nodes);
    }
}
