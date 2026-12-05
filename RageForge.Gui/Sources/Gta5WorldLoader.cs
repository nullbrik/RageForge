/* RAGEFORGE - GTA V World Loader */

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using RageForge.Core.Imaging;
using RageForge.Gta5;
using RageForge.Gta5.Maps;
using RageForge.Gta5.Resources;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;

namespace RageForge.Gui.Sources;

public sealed record WorldScene(Scene Scene, Vector4 Focus, string Info);

public sealed record Gta5SceneStats(int Objects, int Models, int Textured, int Untextured, int MissingTextures, int Hidden, int Unknown, int WithoutFile, int Unreadable)
{
    public int Timed { get; init; }

    public int Absent => Unknown + WithoutFile + Unreadable;
}

public sealed class Gta5WorldLoader
{
    private const float BatchCell = 200f;
    private const long DictionaryCacheBytes = 384L << 20;
    private const long DrawableCacheBytes = 512L << 20;
    private const long TextureCacheBytes = 768L << 20;
    private const uint FallbackSize = 16;
    public const uint HdBlockSize = 1024;
    private const float GrassDistanceScale = 0.75f;
    private const float GrassGroupCell = 50f;

    private readonly Gta5World _world;
    private readonly uint _maxTexture;
    private readonly uint _maxBlocks;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Owner, string Name), RowPalette?> _palettes = new();
    private readonly LruCache<string, (List<Gta5Texture>? List, long Bytes)> _dictionaries = new(DictionaryCacheBytes,
        d => d.Bytes, StringComparer.OrdinalIgnoreCase);
    private readonly LruCache<string, (List<Gta5Drawable>? List, long Bytes)> _drawables = new(DrawableCacheBytes, d => d.Bytes, StringComparer.OrdinalIgnoreCase);
    private readonly LruCache<(string Dictionary, string Name, uint Size), DecodedTexture?> _textures = new(TextureCacheBytes,
        t => t is { } d ? d.Rgba.LongLength + (d.Blocks?.Bytes ?? 0) : 1);

    public Gta5WorldLoader(Gta5World world, uint maxTexture = 512, uint maxBlocks = 0)
    {
        _world = world;
        _maxTexture = maxTexture;
        _maxBlocks = maxBlocks;
    }

    public Func<TtpfFormat, bool> NativeFormats { get; set; } = _ => false;

    public int Hour { get; set; } = 13;

    private sealed class Counters
    {
        public int Textured, Untextured, Unknown, WithoutFile, Unreadable;
        public uint Blocks;
        public readonly ConcurrentDictionary<(string Dictionary, string Name, uint Size), DecodedTexture?> Textures = new();
        public readonly ConcurrentDictionary<string, byte> MissingTextures = new(StringComparer.OrdinalIgnoreCase);
    }

    public WorldScene Load(Gta5File ymap, IProgress<string>? progress, CancellationToken ct)
    {
        string name = Path.GetFileNameWithoutExtension(ymap.Entry.Name);
        var map = Gta5MapData.Read(ymap.ReadResource());
        var placed = _world.Expand(map.Entities);
        var (scene, stats, shown) = Build(placed, BatchCell, ct, progress is null ? null : d => progress.Report($"Loading {name}: models {d}..."));
        int interiors = map.Entities.Count(e => e.IsInterior);
        string info = $"{name}    {stats.Objects:N0} objects    {stats.Models:N0} models"
            + $"    {stats.Textured:N0}/{stats.Textured + stats.Untextured:N0} meshes textured ({stats.MissingTextures:N0} textures not found)"
            + (stats.Hidden > 0 ? $"    {stats.Hidden:N0} proxies or night objects hidden" : string.Empty)
            + (interiors > 0 ? $"    {interiors} interior{(interiors > 1 ? "s" : string.Empty)}" : string.Empty)
            + (stats.Absent > 0 ? $"    {stats.Absent:N0} models not found ({stats.Unknown:N0} unknown, {stats.WithoutFile:N0} without a file, {stats.Unreadable:N0} unreadable)" : string.Empty);
        return new WorldScene(scene, Focus(shown), info);
    }

    public (Scene Scene, Gta5SceneStats Stats, List<Gta5MapEntity> Shown) Build(IReadOnlyList<Gta5MapEntity> placed, float batchCell, CancellationToken ct,
        Action<string>? progress = null, uint blocks = 0, IReadOnlyList<Gta5GrassBatch>? grass = null, int? hour = null,
        IReadOnlyDictionary<Gta5MapEntity, int>? lodIds = null, bool assemble = true)
    {
        int at = hour ?? Hour;
        var finite = placed.Where(IsFinite).ToList();
        var entities = finite.Where(e => IsShown(e, at)).ToList();
        int timed = finite.Count(e => _world.Archetype(e.Archetype) is { Kind: Gta5ArchetypeKind.Time });
        grass ??= [];
        var archetypes = entities.Select(e => e.Archetype).Concat(grass.Select(g => g.Archetype)).Distinct().ToList();
        var counters = new Counters { Blocks = blocks > 0 ? blocks : _maxBlocks };
        var drawables = _drawables;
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
                    if (LoadModel(archetype, source, drawables, counters) is { } model)
                        loaded[hash] = model;
                    else
                        Interlocked.Increment(ref counters.WithoutFile);
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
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
        var instances = new List<SceneInstance>(entities.Count + grass.Sum(g => g.Instances.Length));
        var tinted = models.Select(x => x.Meshes.Any(mesh => mesh.RowTint is not null)).ToArray();
        for (int i = 0; i < entities.Count; i++)
            if (indexOf.TryGetValue(entities[i].Archetype, out int m))
                instances.Add(new SceneInstance(m, i, entities[i].Transform, tinted[m] ? (int)Math.Min(entities[i].Tint, 255u) : 0,
                    float.PositiveInfinity, lodIds is not null && lodIds.TryGetValue(entities[i], out int lodId) ? lodId : -1));
        foreach (var batch in grass)
            if (indexOf.TryGetValue(batch.Archetype, out int m))
                for (int i = 0; i < batch.Instances.Length; i++)
                    instances.Add(new SceneInstance(m, -1, batch.Transform(i), 0, batch.LodDistance * GrassDistanceScale));

        int absent = counters.Unknown + counters.WithoutFile + counters.Unreadable;
        var scene = assemble
            ? WorldSceneAssembly.Assemble(models, instances, absent, batchCell, grass.Count > 0 ? GrassGroupCell : MathF.Max(150f, batchCell), counters.Blocks < HdBlockSize)
            : new Scene { Models = models, Instances = instances, MissingModels = absent };
        var stats = new Gta5SceneStats(instances.Count, models.Count, counters.Textured, counters.Untextured, counters.MissingTextures.Count,
            finite.Count - entities.Count, counters.Unknown, counters.WithoutFile, counters.Unreadable) { Timed = timed };
        return (scene, stats, entities);
    }

    public List<Gta5MapEntity> Area(Vector2 center, float radius, CancellationToken ct)
    {
        var placed = new List<Gta5MapEntity>();
        foreach (var cell in _world.Index.CellsWithin(0, center, radius))
            placed.AddRange(_world.Index.Entities(cell, ct).Where(e => RageForge.Gta6.Export.SceneGlbExporter.Within(e.Position, center, radius)));
        return _world.Expand(placed);
    }

    public (Scene Scene, Gta5SceneStats Stats) Export(Vector2 center, float radius, CancellationToken ct, Action<string>? progress = null)
    {
        var (scene, stats, _) = Build(Area(center, radius, ct), Gta5MapIndex.CellSize, ct, progress, assemble: false);
        return (scene, stats);
    }

    public bool IsShown(Gta5MapEntity e, int hour) =>
        !e.IsReflectionProxy && (_world.Archetype(e.Archetype) is not { } a || !a.IsShadowProxy && a.IsActiveAt(hour));

    public static bool IsFinite(Gta5MapEntity e) =>
        float.IsFinite(e.Position.X) && float.IsFinite(e.Position.Y) && float.IsFinite(e.Position.Z)
        && float.IsFinite(e.ScaleXY) && float.IsFinite(e.ScaleZ) && e.ScaleXY != 0 && e.ScaleZ != 0
        && MathF.Abs(e.Position.X) < 100_000 && MathF.Abs(e.Position.Y) < 100_000 && MathF.Abs(e.Position.Z) < 100_000;

    private static Vector4 Focus(List<Gta5MapEntity> entities)
    {
        if (entities.Count == 0) return Vector4.Zero;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var e in entities)
        {
            min = Vector3.Min(min, e.Position);
            max = Vector3.Max(max, e.Position);
        }
        var center = (min + max) * 0.5f;
        float radius = MathF.Max((max - min).Length() * 0.5f, 30f);
        return new Vector4(center, radius);
    }

    private SceneModel? LoadModel(Gta5Archetype archetype, Gta5ModelSource source, LruCache<string, (List<Gta5Drawable>? List, long Bytes)> cache, Counters counters)
    {
        var drawables = cache.GetOrAdd(source.File.Path, _ => Read(source.File)).List;
        if (drawables is null) return null;
        var drawable = source.Drawable != 0 ? drawables.FirstOrDefault(d => d.Hash == source.Drawable) : drawables.FirstOrDefault();
        if (drawable is null) return null;

        var meshes = new List<DecodedMesh>();
        foreach (var part in drawable.Cloth is { } cloth ? new[] { drawable, cloth } : [drawable])
            AddMeshes(part, archetype, source, counters, meshes);
        if (meshes.Count == 0) return null;
        var (center, radius) = Bounds(meshes);
        return new SceneModel(archetype.Name, drawable.Name, meshes, center, radius);
    }

    private void AddMeshes(Gta5Drawable drawable, Gta5Archetype archetype, Gta5ModelSource source, Counters counters, List<DecodedMesh> meshes)
    {
        foreach (var m in drawable.Meshes)
        {
            var shader = drawable.ShaderOf(m);
            if (shader?.IsHiddenHairLayer == true) continue;
            DecodedTexture? texture = null;
            if (shader?.Diffuse is { } wanted && m.Uv is not null)
            {
                texture = Texture(wanted, drawable, archetype, source, counters);
                if (texture is null)
                {
                    Interlocked.Increment(ref counters.Untextured);
                    counters.MissingTextures.TryAdd(wanted, 0);
                }
                else Interlocked.Increment(ref counters.Textured);
            }
            var normal = texture is not null && counters.Blocks >= HdBlockSize && shader is { IsTreeLod2: false, Normal: { } bump } ? Texture(bump, drawable, archetype, source, counters) : null;
            var mesh = Gta5ModelLoader.Convert(m, shader, texture, normal);
            if (texture is not null && counters.Blocks >= HdBlockSize && shader is { IsTreeLod2: false, Specular: { } spec, SpecularIntensity: > 0f })
            {
                mesh.SpecularMap = Texture(spec, drawable, archetype, source, counters);
                mesh.SpecularIntensity = mesh.SpecularMap is null ? 0f : shader.SpecularIntensity;
            }
            if (texture is not null && !mesh.IsTranslucent && !mesh.Coverage) mesh.TextureCutout = true;
            if (texture is not null && shader?.TintPalette is { } paletteName && Palette(paletteName, drawable, archetype, source) is { } palette
                && (shader.TintFromSecondColour ? m.Colors1 : m.Colors) is { } tintColours && tintColours.Length == m.Positions.Length * 4)
            {
                mesh.RowTint = palette;
                mesh.RowTintIndex = Channel(tintColours, 0);
            }
            if ((mesh.IsTranslucent || mesh.Coverage) && m.Colors is { } vc && vc.Length == m.Positions.Length * 4)
            {
                var alpha = new byte[m.Positions.Length];
                for (int i = 0; i < alpha.Length; i++)
                    alpha[i] = vc[i * 4 + 3];
                mesh.VertexAlpha = alpha;
            }
            if (texture is null && shader is { IsTerrain: true } && m.Uv is not null)
                Terrain(mesh, m, shader, drawable, archetype, source, counters);
            else if (shader is not { IsGrass: true } && m.Colors is { } colours && colours.Length == m.Positions.Length * 4)
            {
                mesh.VertexTint = Occlusion(colours);
                mesh.ArtificialLight = Channel(colours, 1);
            }
            if (mesh.Pass == MaterialPass.Decal && mesh.Texture is null && mesh.Terrain is null) continue;
            mesh.Positions.TrimExcess();
            mesh.Indices.TrimExcess();
            mesh.Normals?.TrimExcess();
            meshes.Add(mesh);
        }
    }

    private static byte[] Channel(byte[] colours, int channel)
    {
        var values = new byte[colours.Length / 4];
        for (int i = 0; i < values.Length; i++)
            values[i] = colours[i * 4 + channel];
        return values;
    }

    private static byte[] Occlusion(byte[] colours)
    {
        var tint = new byte[colours.Length];
        for (int i = 0; i < colours.Length; i += 4)
        {
            tint[i] = tint[i + 1] = tint[i + 2] = 255;
            tint[i + 3] = colours[i + 2];
        }
        return tint;
    }

    private static readonly DecodedTexture WhiteMask = new() { Rgba = [255, 255, 255, 255], Width = 1, Height = 1, Mip = 0 };

    private void Terrain(DecodedMesh mesh, Gta5Mesh m, Gta5Shader shader, Gta5Drawable drawable, Gta5Archetype archetype, Gta5ModelSource source, Counters counters)
    {
        var layers = new DecodedTexture?[4];
        DecodedTexture? previous = null;
        for (int i = 0; i < layers.Length; i++)
        {
            var layer = i < shader.Layers.Count && shader.Layers[i] is { } name ? Texture(name, drawable, archetype, source, counters) : null;
            layers[i] = layer ?? previous;
            previous = layers[i];
        }
        if (layers[0] is null && layers.FirstOrDefault(l => l is not null) is { } first)
            for (int i = 0; i < layers.Length && layers[i] is null; i++)
                layers[i] = first;
        if (layers[0] is null) return;
        var lookup = shader.Lookup is { } l ? Texture(l, drawable, archetype, source, counters) : null;
        int count = m.Positions.Length;
        var weights = new byte[count * 4];
        for (int i = 0; i < count; i++)
        {
            if (m.Colors1 is { } c1 && c1.Length == count * 4)
            {
                weights[i * 4] = c1[i * 4 + 2];
                weights[i * 4 + 1] = c1[i * 4 + 1];
                weights[i * 4 + 2] = c1[i * 4];
            }
            byte vertexShare = m.Colors is { } c0 && c0.Length == count * 4 ? c0[i * 4 + 3] : (byte)255;
            weights[i * 4 + 3] = lookup is null ? (byte)0 : (byte)(255 - vertexShare);
        }
        var maskUv = m.Uv1 ?? m.Uv!;
        mesh.Uvs.Clear();
        mesh.Uvs.Add((0, maskUv.Select(t => new Vec2(t.X, t.Y)).ToList()));
        mesh.Terrain = new TerrainLayers(lookup ?? WhiteMask, layers, m.Uv!.Select(t => new Vec2(t.X, t.Y)).ToList());
        mesh.VertexTint = weights;
    }

    internal static ulong StableKey((string Dictionary, string Name, uint Size) id)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in $"{id.Dictionary}|{id.Name}|{id.Size}")
            hash = (hash ^ c) * 1099511628211UL;
        return hash == 0 ? 1 : hash;
    }

    private static long ParsedBytes(List<Gta5Drawable> drawables) =>
        drawables.SelectMany(d => d.Cloth is { } c ? new[] { d, c } : [d]).Sum(d => d.Meshes.Sum(m => m.Positions.Length * 12L + (m.Normals?.Length ?? 0) * 12L + (m.Uv?.Length ?? 0) * 8L
            + (m.Uv1?.Length ?? 0) * 8L + (m.Colors?.Length ?? 0) + (m.Colors1?.Length ?? 0) + m.Indices.Length * 4L));

    private static (List<Gta5Drawable>? List, long Bytes) Read(Gta5File file)
    {
        try
        {
            var r = file.ReadResource();
            var drawables = Gta5Drawables.Read(r, file.Entry.Extension);
            return (drawables, r.System.LongLength + r.Graphics.LongLength + ParsedBytes(drawables));
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
        {
            return (null, 1);
        }
    }

    private DecodedTexture? Texture(string name, Gta5Drawable drawable, Gta5Archetype archetype, Gta5ModelSource source, Counters counters)
    {
        uint blocks = counters.Blocks;
        string key = name.ToLowerInvariant();
        if (drawable.Textures.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } embedded)
            return Cached(counters, ($"{source.File.Path}#{drawable.Hash}", key, blocks), () => Decode(embedded, blocks));
        foreach (var ytd in _world.TextureDictionaries(archetype.TextureDictionary))
        {
            if (blocks >= HdBlockSize && _world.HdTextures(ytd) is { } hd)
            {
                var sharp = Cached(counters, (hd.Path, key, blocks), () =>
                    Dictionary(hd)?.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } t ? Decode(t, blocks) : null);
                if (sharp is not null) return sharp;
            }
            var hit = Cached(counters, (ytd.Path, key, blocks), () =>
                Dictionary(ytd)?.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } t ? Decode(t, blocks) : null);
            if (hit is not null) return hit;
        }
        foreach (var ytd in _world.ResidentTextureDictionaries())
        {
            var hit = Cached(counters, (ytd.Path, key, blocks), () =>
                Dictionary(ytd)?.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } t ? Decode(t, blocks) : null);
            if (hit is not null) return hit;
        }
        return null;
    }

    private RowPalette? Palette(string name, Gta5Drawable drawable, Gta5Archetype archetype, Gta5ModelSource source)
    {
        Gta5Texture? found = drawable.Textures.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        string owner = $"{source.File.Path}#{drawable.Hash}";
        if (found is null)
            foreach (var ytd in _world.TextureDictionaries(archetype.TextureDictionary).Concat(_world.ResidentTextureDictionaries()))
                if (Dictionary(ytd)?.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit)
                {
                    found = hit;
                    owner = ytd.Path;
                    break;
                }
        if (found is not { Decodable: true } texture) return null;
        return _palettes.GetOrAdd((owner, name.ToLowerInvariant()), _ =>
        {
            try
            {
                var image = texture.Decode();
                return image.Width > 0 && image.Height > 0 ? new RowPalette(image.Rgba, (int)image.Width, (int)image.Height) : null;
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
            {
                return null;
            }
        });
    }

    private DecodedTexture? Cached(Counters counters, (string Dictionary, string Name, uint Size) key, Func<DecodedTexture?> decode)
    {
        return counters.Textures.GetOrAdd(key, k => _textures.GetOrAdd(k, id => decode() is { } d ? d with { Key = StableKey(id) } : null));
    }

    private List<Gta5Texture>? Dictionary(Gta5File ytd)
    {
        return _dictionaries.GetOrAdd(ytd.Path, _ =>
        {
            try
            {
                var r = ytd.ReadResource();
                return (Gta5TextureDictionary.Read(r), r.System.LongLength + r.Graphics.LongLength);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
            {
                return (null, 1);
            }
        }).List;
    }

    private DecodedTexture? Decode(Gta5Texture texture, uint blocks)
    {
        if (!texture.Decodable) return null;
        try
        {
            if (blocks > 0 && texture.Depth <= 1 && Compressed(texture.Format) is { } format && NativeFormats(format))
            {
                int first = texture.LevelFor(blocks);
                var chain = new MipChain
                {
                    Format = format,
                    Width = Math.Max(texture.Width >> first, 1),
                    Height = Math.Max(texture.Height >> first, 1),
                    Levels = texture.ReadLevels(first),
                };
                var small = texture.Decode(FallbackSize);
                return new DecodedTexture { Rgba = small.Rgba, Width = small.Width, Height = small.Height, Mip = 0, Blocks = chain };
            }
            var image = texture.Decode(_maxTexture);
            return new DecodedTexture { Rgba = image.Rgba, Width = image.Width, Height = image.Height, Mip = 0 };
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    internal static TtpfFormat? Compressed(TexelFormat format) => format switch
    {
        TexelFormat.Bc1 => TtpfFormat.Bc1,
        TexelFormat.Bc2 => TtpfFormat.Bc2,
        TexelFormat.Bc3 => TtpfFormat.Bc3,
        TexelFormat.Bc4 => TtpfFormat.Bc4,
        TexelFormat.Bc5 => TtpfFormat.Bc5,
        TexelFormat.Bc7 => TtpfFormat.Bc7,
        _ => null,
    };

    internal static (Vector3 Center, float Radius) Bounds(List<DecodedMesh> meshes)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var m in meshes)
            for (int i = 0; i < m.Positions.Count; i++)
            {
                var p = m.Positions[i];
                var v = new Vector3(p.X, p.Y, p.Z);
                if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z)) continue;
                float reach = m.Billboard is { } bb && i < bb.Count ? MathF.Sqrt(bb[i].U * bb[i].U + bb[i].V * bb[i].V) : 0f;
                min = Vector3.Min(min, v - new Vector3(reach));
                max = Vector3.Max(max, v + new Vector3(reach));
            }
        return min.X > max.X ? (Vector3.Zero, 0f) : ((min + max) * 0.5f, (max - min).Length() * 0.5f);
    }
}
