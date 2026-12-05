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
    private readonly int[] _lightMaps;
    private readonly LruCache<int, MapPlacements?> _maps = new(CachedEntities, m => (m?.Placements.Count ?? 0) + 1);

    public Rdr2StreamedWorld(Rdr2World world, Rdr2Names names)
    {
        _world = world;
        _loader = new Rdr2WorldLoader(world, names, FullResolution);
        _lightMaps = [.. world.LodLightMaps()];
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

    private Gta5WaterArea[]? _water;

    private Gta5WaterArea[] WaterAreas => _water ??= [.. _world.Water.Select(ReadWaterArea).Where(a => a.Quads.Count > 0)];

    private static Gta5WaterArea ReadWaterArea(byte[] xml)
    {
        try
        {
            return Gta5Water.Read(xml);
        }
        catch (System.Xml.XmlException)
        {
            return new Gta5WaterArea([]);
        }
    }

    public float[] WaterTriangles => Gta5Water.Triangles(WaterAreas.SelectMany(a => a.Quads));

    public IReadOnlyList<Vector4> WaterHoles => [.. WaterAreas.Select(a => a.Bounds)];

    public float[] Lights
    {
        get
        {
            var lights = _world.DistantLights;
            var data = new float[lights.Count * 4];
            for (int i = 0; i < lights.Count; i++)
            {
                var l = lights[i];
                uint packed = (l.Colour & 0xFFFFFF) | RageForge.Gui.Controls.WorldLayers.IntensityByte(l.Intensity) << 24;
                data[i * 4] = l.Position.X;
                data[i * 4 + 1] = l.Position.Y;
                data[i * 4 + 2] = l.Position.Z;
                data[i * 4 + 3] = BitConverter.UInt32BitsToSingle(packed);
            }
            return data;
        }
    }

    public List<int> MapsAt(Vector2 p) => WithLights(Index.MapsAt(p), p);

    public List<int> MapsAt(Vector3 eye) => WithLights(_world.MapsAt(eye), new Vector2(eye.X, eye.Y));

    private List<int> WithLights(List<int> result, Vector2 p)
    {
        var seen = new HashSet<int>(result);
        foreach (int map in _lightMaps)
        {
            var m = Index.Map(map);
            if (p.X < m.StreamMin.X || p.X > m.StreamMax.X || p.Y < m.StreamMin.Y || p.Y > m.StreamMax.Y) continue;
            for (int at = map; at >= 0 && seen.Add(at); at = Index.ParentMapOf(at))
                result.Add(at);
        }
        return result;
    }

    public int LevelOfMap(int map) => Index.LevelOfMap(map);

    public int ParentMapOf(int map) => Index.ParentMapOf(map);

    public Vector2 CenterOfMap(int map) => Index.CenterOfMap(map);

    public bool HasLodLights(int map) => _world.HasLodLights(map);

    public IEnumerable<Gta5LodLight> LodLightsOf(int map)
    {
        foreach (var (d, l) in _world.LodLightsOf(map))
        {
            uint rgbi = (uint)d.R << 16 | (uint)d.G << 8 | d.B | RageForge.Gui.Controls.WorldLayers.IntensityByte(d.Intensity) << 24;
            var info = new Gta5LodLightInfo(l.Direction, l.Falloff, MathF.Max(l.FalloffExponent, 0f), l.TimeAndStateFlags, 0, l.ConeInnerAngle, l.ConeOuterAngleOrCapExt, l.CoronaIntensity);
            yield return new Gta5LodLight(d.Position, rgbi, info);
        }
    }

    public IReadOnlyList<string> WeatherNames => _world.Weathers.Names;

    public RageForge.Core.Lighting.Timecycle? Weather(string name) => _world.Weathers.Cycles.GetValueOrDefault(name);

    public RageForge.Gui.Controls.Atmosphere Atmosphere(RageForge.Core.Lighting.Timecycle cycle, double hours) => Rdr2Atmosphere.From(cycle, hours);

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
