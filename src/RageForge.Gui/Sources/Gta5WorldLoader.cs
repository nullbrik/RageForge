/* RAGEFORGE - GTA V World Loader */

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using RageForge.Gta5;
using RageForge.Gta5.Maps;
using RageForge.Gta5.Resources;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;

namespace RageForge.Gui.Sources;

public sealed record WorldScene(Scene Scene, Vector4 Focus, string Info);

public sealed class Gta5WorldLoader
{
    private const uint MaxTextureSize = 512;
    private const float BatchCell = 200f;
    private const int Hour = 13;

    private readonly Gta5World _world;
    private readonly Gta5ModelResolver _resolver;
    private readonly ConcurrentDictionary<string, Lazy<List<Gta5Drawable>?>> _drawables = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Dictionary, string Name), Lazy<DecodedTexture?>> _textures = new();
    private int _textured;
    private int _untextured;
    private readonly ConcurrentDictionary<string, byte> _missingTextures = new(StringComparer.OrdinalIgnoreCase);

    public Gta5WorldLoader(Gta5World world, Gta5ModelResolver resolver)
    {
        _world = world;
        _resolver = resolver;
    }

    public WorldScene Load(Gta5File ymap, IProgress<string>? progress, CancellationToken ct)
    {
        string name = Path.GetFileNameWithoutExtension(ymap.Entry.Name);
        var map = Gta5MapData.Read(ymap.ReadResource());
        var placed = _world.Expand(map.Entities).Where(IsFinite).ToList();
        var entities = placed.Where(IsShown).ToList();
        int proxies = placed.Count - entities.Count;
        var archetypes = entities.Select(e => e.Archetype).Distinct().ToList();

        var loaded = new ConcurrentDictionary<uint, SceneModel>();
        int done = 0, unknown = 0, missing = 0, failed = 0;
        var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) };
        Parallel.ForEach(archetypes, options, hash =>
        {
            var archetype = _world.Archetype(hash);
            if (archetype is null) Interlocked.Increment(ref unknown);
            else if (_world.ModelOf(archetype) is not { } source) Interlocked.Increment(ref missing);
            else
            {
                try
                {
                    if (LoadModel(archetype, source) is { } model)
                        loaded[hash] = model;
                    else
                        Interlocked.Increment(ref missing);
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
                {
                    Interlocked.Increment(ref failed);
                }
            }
            int d = Interlocked.Increment(ref done);
            if (d % 16 == 0 || d == archetypes.Count)
                progress?.Report($"Loading {name}: models {d:N0}/{archetypes.Count:N0}...");
        });
        ct.ThrowIfCancellationRequested();

        var models = loaded.Values.OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
        var indexOf = new Dictionary<uint, int>(models.Count);
        for (int i = 0; i < models.Count; i++)
            indexOf[models[i].Archetype] = i;
        var instances = new List<SceneInstance>(entities.Count);
        for (int i = 0; i < entities.Count; i++)
            if (indexOf.TryGetValue(entities[i].Archetype, out int m))
                instances.Add(new SceneInstance(m, i, entities[i].Transform));

        int absent = unknown + missing + failed;
        var raw = new Scene { Models = models, Instances = instances, MissingModels = absent };
        var groups = SceneBatcher.Groups(raw, MathF.Max(150f, BatchCell));
        var scene = new Scene
        {
            Models = models,
            Instances = instances,
            MissingModels = absent,
            Batches = SceneBatcher.Build(raw, BatchCell),
            InstanceGroups = groups,
            ModelBatches = SceneBatcher.MergeModels(raw, groups.Select(g => (g.Model, g.Tint)).Distinct()),
        };
        foreach (var model in models)
            foreach (var mesh in model.Meshes)
                mesh.ReleaseGeometry();

        int interiors = map.Entities.Count(e => e.IsInterior);
        string info = $"{name}    {instances.Count:N0} objects    {models.Count:N0} models"
            + $"    {_textured:N0}/{_textured + _untextured:N0} meshes textured ({_missingTextures.Count:N0} textures not found)"
            + (proxies > 0 ? $"    {proxies:N0} proxies or night objects hidden" : string.Empty)
            + (interiors > 0 ? $"    {interiors} interior{(interiors > 1 ? "s" : string.Empty)}" : string.Empty)
            + (absent > 0 ? $"    {absent:N0} models not found ({unknown:N0} unknown, {missing:N0} without a file, {failed:N0} unreadable)" : string.Empty);
        return new WorldScene(scene, Focus(entities), info);
    }

    private bool IsShown(Gta5MapEntity e) =>
        !e.IsReflectionProxy && (_world.Archetype(e.Archetype) is not { } a || !a.IsShadowProxy && a.IsActiveAt(Hour));

    private static bool IsFinite(Gta5MapEntity e) =>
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

    private SceneModel? LoadModel(Gta5Archetype archetype, Gta5ModelSource source)
    {
        var drawables = _drawables.GetOrAdd(source.File.Path, _ => new Lazy<List<Gta5Drawable>?>(() => Read(source.File))).Value;
        if (drawables is null) return null;
        var drawable = source.Drawable != 0 ? drawables.FirstOrDefault(d => d.Hash == source.Drawable) : drawables.FirstOrDefault();
        if (drawable is null) return null;

        var meshes = new List<DecodedMesh>();
        foreach (var m in drawable.Meshes)
        {
            var shader = drawable.ShaderOf(m);
            if (shader?.IsHiddenHairLayer == true) continue;
            var texture = shader?.Diffuse is { } diffuse && m.Uv is not null ? Texture(diffuse, drawable, archetype, source) : null;
            if (shader?.Diffuse is { } wanted && m.Uv is not null)
            {
                if (texture is null)
                {
                    Interlocked.Increment(ref _untextured);
                    _missingTextures.TryAdd(wanted, 0);
                }
                else Interlocked.Increment(ref _textured);
            }
            var mesh = Gta5ModelLoader.Convert(m, shader, texture, null);
            if (mesh.Pass == MaterialPass.Decal && mesh.Texture is null) continue;
            mesh.Positions.TrimExcess();
            mesh.Indices.TrimExcess();
            mesh.Normals?.TrimExcess();
            meshes.Add(mesh);
        }
        if (meshes.Count == 0) return null;
        var (center, radius) = Bounds(meshes);
        return new SceneModel(archetype.Name, drawable.Name, meshes, center, radius);
    }

    private static List<Gta5Drawable>? Read(Gta5File file)
    {
        try
        {
            return Gta5Drawables.Read(file.ReadResource(), file.Entry.Extension);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private DecodedTexture? Texture(string name, Gta5Drawable drawable, Gta5Archetype archetype, Gta5ModelSource source)
    {
        if (drawable.Textures.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } embedded)
            return _textures.GetOrAdd(($"{source.File.Path}#{drawable.Hash}", name.ToLowerInvariant()), _ => new Lazy<DecodedTexture?>(() => Decode(embedded))).Value;
        foreach (var ytd in _world.TextureDictionaries(archetype.TextureDictionary))
        {
            var key = (ytd.Path, name.ToLowerInvariant());
            var hit = _textures.GetOrAdd(key, k => new Lazy<DecodedTexture?>(() =>
                _resolver.Dictionary(ytd).FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } t ? Decode(t) : null)).Value;
            if (hit is not null) return hit;
        }
        return null;
    }

    private static DecodedTexture? Decode(Gta5Texture texture)
    {
        if (!texture.Decodable) return null;
        try
        {
            var image = texture.Decode(MaxTextureSize);
            return new DecodedTexture { Rgba = image.Rgba, Width = image.Width, Height = image.Height, Mip = 0 };
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    private static (Vector3 Center, float Radius) Bounds(List<DecodedMesh> meshes)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var m in meshes)
            foreach (var p in m.Positions)
            {
                var v = new Vector3(p.X, p.Y, p.Z);
                if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z)) continue;
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
        return min.X > max.X ? (Vector3.Zero, 0f) : ((min + max) * 0.5f, (max - min).Length() * 0.5f);
    }
}
