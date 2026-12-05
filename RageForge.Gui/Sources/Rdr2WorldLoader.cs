/* RAGEFORGE - RDR2 World Loader */

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using RageForge.Gta5;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;
using RageForge.Rage.World;
using RageForge.Rdr2;
using RageForge.Rdr2.Maps;
using RageForge.Rdr2.Names;
using RageForge.Rdr2.Resources;

namespace RageForge.Gui.Sources;

public sealed record Rdr2SceneStats(int Objects, int Models, int Textured, int Untextured, int MissingTextures, int Hidden, int Unknown, int WithoutFile, int Unreadable, int Timed)
{
    public int Absent => Unknown + WithoutFile + Unreadable;
}

public sealed class Rdr2WorldLoader
{
    private const long ModelCacheBytes = 512L << 20;
    private const long DictionaryCacheBytes = 384L << 20;
    private const long TextureCacheBytes = 768L << 20;
    private const uint FallbackSize = 16;
    private const uint MaxNativeSize = 1024;

    private readonly Rdr2World _world;
    private readonly Rdr2Names _names;
    private readonly uint _maxTexture;
    private readonly LruCache<string, (List<Rdr2Part>? Parts, long Bytes)> _models;
    private readonly LruCache<string, (List<Rdr2Texture>? List, long Bytes)> _dictionaries;
    private readonly LruCache<(string Owner, string Name), DecodedTexture?> _textures;
    private readonly ConcurrentDictionary<(uint Dictionary, string Model), IReadOnlyList<Rdr2File>> _candidates = new();
    private static readonly Rdr2TextureResolver Siblings = new(null);

    public Rdr2WorldLoader(Rdr2World world, Rdr2Names names, uint maxTexture = 512)
    {
        _world = world;
        _names = names;
        _maxTexture = maxTexture;
        _models = new(ModelCacheBytes, m => m.Bytes, StringComparer.OrdinalIgnoreCase);
        _dictionaries = new(DictionaryCacheBytes, d => d.Bytes, StringComparer.OrdinalIgnoreCase);
        _textures = new(TextureCacheBytes, t => t is { } d ? d.Rgba.LongLength + (d.Blocks?.Bytes ?? 0) : 1);
    }

    public Func<TtpfFormat, bool> NativeFormats { get; set; } = _ => false;

    private sealed class Counters
    {
        public int Textured, Untextured, Unknown, WithoutFile, Unreadable;
        public readonly ConcurrentDictionary<string, byte> MissingTextures = new(StringComparer.OrdinalIgnoreCase);
    }

    public WorldScene Load(Rdr2File ymap, int hour, IProgress<string>? progress, CancellationToken ct)
    {
        string name = Path.GetFileNameWithoutExtension(ymap.Entry.Name);
        var map = Rdr2MapData.Read(ymap.ReadResource());
        var drawn = _world.Expand(map);
        int interiorEntities = drawn.Count(d => map.Interiors.Any(i => i.Index == d.Source));
        var (scene, stats, shown) = Build(drawn.ConvertAll(d => d.Placement), hour, 200f, ct, null, progress is null ? null : d => progress.Report($"Loading {name}: models {d}..."),
            drawn.ConvertAll(d => d.MaxDistance));
        string info = $"{name}    {stats.Objects:N0} objects    {stats.Models:N0} models"
            + $"    {stats.Textured:N0}/{stats.Textured + stats.Untextured:N0} meshes textured ({stats.MissingTextures:N0} textures not found)"
            + (stats.Hidden > 0 ? $"    {stats.Hidden:N0} hidden at this hour" : string.Empty)
            + (map.Interiors.Count > 0 ? $"    {map.Interiors.Count} interiors ({interiorEntities:N0} interior entities)" : string.Empty)
            + (map.SkippedEntities > 0 ? $"    {map.SkippedEntities} unknown entity types skipped" : string.Empty)
            + (stats.Absent > 0 ? $"    {stats.Absent:N0} models not found ({stats.Unknown:N0} unknown, {stats.WithoutFile:N0} without a file, {stats.Unreadable:N0} unreadable)" : string.Empty);
        return new WorldScene(scene, Focus(shown), info);
    }

    public List<Placement> Area(Vector2 center, float radius, CancellationToken ct)
    {
        var placed = new List<Placement>();
        var index = _world.Index;
        for (int map = 0; map < index.MapCount; map++)
        {
            ct.ThrowIfCancellationRequested();
            var summary = index.Map(map);
            if (!summary.Enabled || !summary.Levels.Any(l => l == 0)) continue;
            var nearest = Vector2.Clamp(center, summary.StreamMin, summary.StreamMax);
            if (Vector2.DistanceSquared(nearest, center) > radius * radius) continue;
            MapPlacements data;
            try
            {
                data = _world.ReadMap(map);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
            {
                continue;
            }
            int count = Math.Min(data.Placements.Count, summary.Count);
            foreach (var d in _world.Expand(data, count))
                if (d.Source < count && summary.Levels[d.Source] == 0 && RageForge.Gta6.Export.SceneGlbExporter.Within(d.Placement.Position, center, radius))
                    placed.Add(d.Placement);
        }
        return placed;
    }

    public (Scene Scene, Rdr2SceneStats Stats) Export(Vector2 center, float radius, int hour, CancellationToken ct, Action<string>? progress = null)
    {
        var (scene, stats, _) = Build(Area(center, radius, ct), hour, 200f, ct, null, progress, null, assemble: false);
        return (scene, stats);
    }

    public static bool IsFinite(Placement p) =>
        float.IsFinite(p.Position.X) && float.IsFinite(p.Position.Y) && float.IsFinite(p.Position.Z)
        && float.IsFinite(p.Scale.X) && float.IsFinite(p.Scale.Z) && p.Scale.X != 0 && p.Scale.Z != 0
        && MathF.Abs(p.Position.X) < 100_000 && MathF.Abs(p.Position.Y) < 100_000 && MathF.Abs(p.Position.Z) < 100_000;

    public (Scene Scene, Rdr2SceneStats Stats, List<Placement> Shown) Build(IReadOnlyList<Placement> placed, int hour, float batchCell, CancellationToken ct,
        IReadOnlyList<int>? lodIds = null, Action<string>? progress = null, IReadOnlyList<float>? distances = null, bool assemble = true)
    {
        var finite = Enumerable.Range(0, placed.Count).Where(i => IsFinite(placed[i])).ToList();
        var shown = finite.Where(i => _world.Archetype(placed[i].Archetype) is not { } a || a.IsActiveAt(hour)).ToList();
        int timed = finite.Count(i => _world.Archetype(placed[i].Archetype) is { ActiveHours: not null });
        var archetypes = shown.Select(i => placed[i].Archetype).Distinct().ToList();
        var counters = new Counters();
        var loaded = new ConcurrentDictionary<uint, SceneModel>();
        int done = 0;
        var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) };
        Parallel.ForEach(archetypes, options, hash =>
        {
            var archetype = _world.Archetype(hash);
            if (archetype is null) Interlocked.Increment(ref counters.Unknown);
            else if (_world.ModelOf(archetype) is not { } source) Interlocked.Increment(ref counters.WithoutFile);
            else
            {
                try
                {
                    if (LoadModel(archetype, source, counters) is { } model)
                        loaded[hash] = model;
                    else
                        Interlocked.Increment(ref counters.WithoutFile);
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
                {
                    Interlocked.Increment(ref counters.Unreadable);
                }
            }
            int d = Interlocked.Increment(ref done);
            if (progress is not null && (d % 16 == 0 || d == archetypes.Count))
                progress($"{d:N0}/{archetypes.Count:N0}");
        });
        ct.ThrowIfCancellationRequested();

        var models = loaded.Values.OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
        var indexOf = new Dictionary<uint, int>(models.Count);
        for (int i = 0; i < models.Count; i++)
            indexOf[models[i].Archetype] = i;
        var instances = new List<SceneInstance>(shown.Count);
        foreach (int i in shown)
            if (indexOf.TryGetValue(placed[i].Archetype, out int m))
                instances.Add(new SceneInstance(m, i, placed[i].Transform, 0, distances is not null && i < distances.Count ? distances[i] : float.PositiveInfinity, lodIds is not null && i < lodIds.Count ? lodIds[i] : -1));
        int absent = counters.Unknown + counters.WithoutFile + counters.Unreadable;
        var scene = assemble
            ? WorldSceneAssembly.Assemble(models, instances, absent, batchCell, MathF.Max(150f, batchCell), true)
            : new Scene { Models = models, Instances = instances, MissingModels = absent };
        var stats = new Rdr2SceneStats(instances.Count, models.Count, counters.Textured, counters.Untextured, counters.MissingTextures.Count,
            finite.Count - shown.Count, counters.Unknown, counters.WithoutFile, counters.Unreadable, timed);
        return (scene, stats, [.. shown.Select(i => placed[i])]);
    }

    private static Vector4 Focus(List<Placement> placements)
    {
        if (placements.Count == 0) return Vector4.Zero;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in placements)
        {
            min = Vector3.Min(min, p.Position);
            max = Vector3.Max(max, p.Position);
        }
        return new Vector4((min + max) * 0.5f, MathF.Max((max - min).Length() * 0.5f, 30f));
    }

    private SceneModel? LoadModel(Archetype archetype, Rdr2ModelSource source, Counters counters)
    {
        var parts = _models.GetOrAdd(source.File.Path, _ => ReadParts(source.File)).Parts;
        if (parts is null) return null;
        var part = source.Piece != 0 ? parts.FirstOrDefault(p => p.Hash == source.Piece) : parts.FirstOrDefault();
        if (part is null) return null;
        var drawable = part.Drawable;
        var meshes = new List<DecodedMesh>();
        var blends = new Dictionary<Rdr2Shader, TerrainSet?>(ReferenceEqualityComparer.Instance);
        foreach (var m in drawable.MeshesAt(drawable.BestLod))
        {
            if (m.IsLodWater) continue;
            var shader = drawable.ShaderOf(m);
            var material = shader is null ? null : Rdr2Material.From(shader, _names);
            DecodedTexture? albedo = null;
            if (m.Uv0 is not null && (material?.Albedo ?? material?.WaterFog) is { } wanted)
            {
                albedo = Texture(wanted, drawable, archetype, source);
                if (albedo is null)
                {
                    Interlocked.Increment(ref counters.Untextured);
                    counters.MissingTextures.TryAdd(wanted, 0);
                }
                else Interlocked.Increment(ref counters.Textured);
            }
            var mesh = Rdr2ModelLoader.Convert(m, material, albedo, null, null);
            if (shader is not null && m.Uv0 is not null && Rdr2Terrain.From(shader, material?.Shader) is { } terrain)
                Terrain(mesh, m, shader, terrain, blends, drawable, archetype, source, counters);
            if (mesh.Pass == MaterialPass.Decal && mesh.Texture is null) continue;
            mesh.Positions.TrimExcess();
            mesh.Indices.TrimExcess();
            mesh.Normals?.TrimExcess();
            meshes.Add(mesh);
        }
        if (meshes.Count == 0) return null;
        var (center, radius) = Gta5WorldLoader.Bounds(meshes);
        return new SceneModel(archetype.Name, part.Name, meshes, center, radius);
    }

    private sealed record TerrainSet(TerrainBlend Blend, DecodedTexture?[] Layers, DecodedTexture Lookup);

    private static readonly DecodedTexture EmptyLookup = new() { Rgba = [0, 0, 0, 0], Width = 1, Height = 1, Mip = 0 };

    private void Terrain(DecodedMesh mesh, Rdr2Mesh m, Rdr2Shader shader, Rdr2Terrain terrain, Dictionary<Rdr2Shader, TerrainSet?> blends,
        Rdr2Drawable drawable, Archetype archetype, Rdr2ModelSource source, Counters counters)
    {
        DecodedTexture? Load(string? name)
        {
            if (name is null) return null;
            var texture = Texture(name, drawable, archetype, source);
            if (texture is null) counters.MissingTextures.TryAdd(name, 0);
            return texture;
        }
        if (!blends.TryGetValue(shader, out var set))
        {
            var layers = terrain.Albedo.Select(Load).ToArray();
            set = layers.Any(l => l is not null) ? new TerrainSet(new TerrainBlend(
                [.. terrain.MaterialA.Select(Load)],
                terrain.UvSet, terrain.LookupUvSet, terrain.UvScaleBias, terrain.HeightScale, terrain.HeightBias,
                new Vector4(layers[0] is null ? 0f : 1f, layers[1] is null ? 0f : 1f, layers[2] is null ? 0f : 1f, layers[3] is null ? 0f : 1f),
                (int)terrain.Params) is var blend && terrain.TintBlend != Vector4.Zero && Load(terrain.Tint) is { } tint
                    ? blend with { Tint = tint, TintIntensity = terrain.TintIntensity, TintBlend = terrain.TintBlend }
                    : blend, Filled(layers), Load(terrain.Lookup) ?? EmptyLookup) : null;
            blends[shader] = set;
        }
        if (set is null) return;
        int count = m.Positions.Length;
        var colours = new byte[count * 4];
        if (m.Colours is { } raw && raw.Length == count * 4)
            Array.Copy(raw, colours, colours.Length);
        static List<Vec2> Uv(Vector2[] uv) => [.. uv.Select(t => new Vec2(t.X, t.Y))];
        var uv0 = m.Uv0!;
        mesh.Terrain = new TerrainLayers(set.Lookup, set.Layers, Uv(m.Uv1 is { } uv1 && uv1.Length == count ? uv1 : uv0))
        {
            Blend = set.Blend,
            ThirdUv = terrain.UsesThirdUv ? Uv(m.Uv2 is { } uv2 && uv2.Length == count ? uv2 : uv0) : null,
            Colours = colours,
        };
    }

    private static DecodedTexture?[] Filled(DecodedTexture?[] layers)
    {
        var filled = (DecodedTexture?[])layers.Clone();
        var first = filled.First(l => l is not null);
        for (int i = 0; i < filled.Length; i++)
            filled[i] ??= i > 0 ? filled[i - 1] : first;
        return filled;
    }

    private (List<Rdr2Part>? Parts, long Bytes) ReadParts(Rdr2File file)
    {
        try
        {
            var r = file.ReadResource();
            var parts = Rdr2Models.Load(r, file.Entry.Extension, file.Entry.Name, _names);
            long parsed = parts.Sum(p => p.Drawable.Meshes.Sum(m => m.Positions.Length * 12L + (m.Normals?.Length ?? 0) * 12L + ((m.Uv0?.Length ?? 0) + (m.Uv1?.Length ?? 0) + (m.Uv2?.Length ?? 0)) * 8L + (m.Colours?.Length ?? 0) + m.Indices.Length * 4L));
            return (parts, r.Data.LongLength + parsed);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            return (null, 1);
        }
    }

    private DecodedTexture? Texture(string name, Rdr2Drawable drawable, Archetype archetype, Rdr2ModelSource source)
    {
        string key = name.ToLowerInvariant();
        if (drawable.EmbeddedTextures.FirstOrDefault(t => t.HasData && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } embedded)
            return Cached(($"{source.File.Path}#{drawable.Name}", key), () => Decode(embedded));
        foreach (var ytd in Dictionaries(archetype, source.File))
            if (Cached((ytd.Path, key), () =>
                    Dictionary(ytd)?.FirstOrDefault(t => t.HasData && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } t ? Decode(t) : null) is { } found)
                return found;
        return null;
    }

    private IReadOnlyList<Rdr2File> Dictionaries(Archetype archetype, Rdr2File model) => _candidates.GetOrAdd((archetype.TextureDictionary, model.Path), _ =>
    {
        var list = new List<Rdr2File>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(IEnumerable<Rdr2File> files)
        {
            foreach (var f in files)
                if (seen.Add(f.Path))
                    list.Add(f);
        }
        Add(_world.TextureDictionaries(archetype));
        var siblings = Siblings.Candidates(model, []);
        Add(siblings);
        foreach (var sibling in siblings)
            Add(_world.TextureDictionaries(sibling.Entry.Hash));
        return list;
    });

    private DecodedTexture? Cached((string Owner, string Name) id, Func<DecodedTexture?> decode) =>
        _textures.GetOrAdd(id, k => decode() is { } d ? d with { Key = Gta5WorldLoader.StableKey((k.Owner, k.Name, 0)) } : null);

    private List<Rdr2Texture>? Dictionary(Rdr2File ytd) => _dictionaries.GetOrAdd(ytd.Path, _ =>
    {
        try
        {
            var r = ytd.ReadResource();
            return (Rdr2TextureDictionary.Read(r), r.Data.LongLength);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            return (null, 1);
        }
    }).List;

    private DecodedTexture? Decode(Rdr2Texture texture)
    {
        if (!texture.Decodable) return null;
        try
        {
            if (texture.Depth <= 1 && texture.Dimension != Rdr2TextureDimension.Cube && Gta5WorldLoader.Compressed(texture.Texel) is { } format && NativeFormats(format))
            {
                var levels = texture.Levels();
                int first = 0;
                while (first + 1 < levels.Count && Math.Max(texture.Width >> first, texture.Height >> first) > MaxNativeSize)
                    first++;
                var small = texture.Decode(FallbackSize);
                return new DecodedTexture
                {
                    Rgba = small.Rgba, Width = small.Width, Height = small.Height, Mip = 0,
                    Blocks = new MipChain
                    {
                        Format = format,
                        Width = Math.Max((uint)texture.Width >> first, 1),
                        Height = Math.Max((uint)texture.Height >> first, 1),
                        Levels = [.. levels.Skip(first)],
                    },
                };
            }
            var image = texture.Decode(_maxTexture);
            return new DecodedTexture { Rgba = image.Rgba, Width = image.Width, Height = image.Height, Mip = 0 };
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }
}
