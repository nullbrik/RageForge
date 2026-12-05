/* RAGEFORGE - GTA V Streamed World */

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using RageForge.Gta5.Maps;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gui.Sources;

public sealed class Gta5StreamedWorld : IStreamedWorld
{
    private const uint FullResolution = uint.MaxValue;

    private readonly Gta5World _world;
    private readonly Gta5WorldLoader _loader;
    private float[]? _waterTriangles;

    public Gta5StreamedWorld(Gta5World world)
    {
        _world = world;
        _loader = new Gta5WorldLoader(world, FullResolution, FullResolution);
    }

    public string Title => "GTA V";

    public Vector3 DefaultCenter { get; } = new(200f, -900f, 30f);

    private Gta5MapIndex Index => _world.Index;

    public int EntityCount => Index.EntityCount;

    public Func<TtpfFormat, bool> NativeFormats
    {
        set => _loader.NativeFormats = value;
    }

    public float[] WaterTriangles => _waterTriangles ??= Gta5Water.Triangles(_world.Water.SelectMany(a => a.Quads));

    public IReadOnlyList<Vector4> WaterHoles => [.. _world.Water.Select(a => a.Bounds)];

    public float[] Lights
    {
        get
        {
            var lights = Index.DistantLights;
            var data = new float[lights.Count * 4];
            for (int i = 0; i < lights.Count; i++)
            {
                var l = lights[i];
                uint v = l.Rgbi;
                uint packed = ((v >> 16) & 0xFF) | (((v >> 8) & 0xFF) << 8) | ((v & 0xFF) << 16) | ((v >> 24) << 24);
                data[i * 4] = l.Position.X;
                data[i * 4 + 1] = l.Position.Y;
                data[i * 4 + 2] = l.Position.Z;
                data[i * 4 + 3] = BitConverter.UInt32BitsToSingle(packed);
            }
            return data;
        }
    }

    public List<int> MapsAt(Vector2 p) => Index.MapsAt(p);

    public int LevelOfMap(int map) => Index.LevelOfMap(map);

    public int ParentMapOf(int map) => Index.ParentMapOf(map);

    public Vector2 CenterOfMap(int map) => Index.CenterOfMap(map);

    public bool HasLodLights(int map) => Index.HasLodLights(map);

    public IEnumerable<Gta5LodLight> LodLightsOf(int map) => Index.LodLightsOf(map);

    public IReadOnlyList<string> WeatherNames { get; } = ["EXTRASUNNY", "CLEAR", "CLOUDS", "OVERCAST", "RAIN", "THUNDER", "FOGGY", "SMOG", "SNOW", "XMAS"];

    public RageForge.Core.Lighting.Timecycle? Weather(string name) => _world.Weathers.GetValueOrDefault(name);

    public RageForge.Gui.Controls.Atmosphere Atmosphere(RageForge.Core.Lighting.Timecycle cycle, double hours) => Gta5Atmosphere.From(cycle, hours);

    public ChunkBuild Build(int map, int level, int hour, CancellationToken ct)
    {
        var placements = Index.Placements(map);
        ct.ThrowIfCancellationRequested();
        var entities = placements.ConvertAll(p => p.Entity);
        var nodes = placements.ConvertAll(p => Gta5LodNode.From(p.Id, Index.ParentOf(p.Id), p.Entity, _world.Archetype(p.Entity.Archetype)?.LodDistance ?? 0f));
        var lodIds = new Dictionary<Gta5MapEntity, int>(placements.Count, ReferenceEqualityComparer.Instance);
        foreach (var (entity, id) in placements)
            lodIds[entity] = id;
        var grass = Index.Grass(map);
        if (entities.Count == 0 && grass.Count == 0) return new ChunkBuild(null, false, nodes);
        var placed = _world.Expand(entities);
        var (scene, stats, _) = _loader.Build(placed, Gta5MapIndex.SizeOf(level), ct, null, FullResolution, grass, hour, lodIds);
        return new ChunkBuild(scene.Instances.Count == 0 ? null : scene, stats.Timed > 0, nodes);
    }
}
