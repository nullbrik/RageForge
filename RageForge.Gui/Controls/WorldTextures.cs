/* RAGEFORGE - World Scene Adapter */

using System.Numerics;
using RageForge.Gta6.Ttpf;
using RageForge.Gta6.World;
using RageForge.Render;

namespace RageForge.Gui.Controls;

public static class WorldTextures
{
    public static TextureFormat? Format(TtpfFormat format) => format switch
    {
        TtpfFormat.Bc1 => TextureFormat.Bc1,
        TtpfFormat.Bc2 => TextureFormat.Bc2,
        TtpfFormat.Bc3 => TextureFormat.Bc3,
        TtpfFormat.Bc4 => TextureFormat.Bc4,
        TtpfFormat.Bc5 => TextureFormat.Bc5,
        TtpfFormat.Bc6U => TextureFormat.Bc6U,
        TtpfFormat.Bc6S => TextureFormat.Bc6S,
        TtpfFormat.Bc7 => TextureFormat.Bc7,
        TtpfFormat.Rgba8 => TextureFormat.Rgba8,
        TtpfFormat.Bgra8 => TextureFormat.Bgra8,
        TtpfFormat.R8 => TextureFormat.R8,
        TtpfFormat.Rg8 => TextureFormat.Rg8,
        TtpfFormat.R16F => TextureFormat.R16F,
        TtpfFormat.Rgba16F => TextureFormat.Rgba16F,
        TtpfFormat.Rgba16 => TextureFormat.Rgba16,
        _ => null,
    };

    public static RenderTexture? FromChain(MipChain chain, object key) =>
        Format(chain.Format) is { } format && chain.Levels.Length > 0
            ? new RenderTexture { Format = format, Width = chain.Width, Height = chain.Height, Levels = chain.Levels, Key = key }
            : null;

    private static RenderTexture? Render(DecodedTexture t)
    {
        if (t.Width == 0 || t.Height == 0) return null;
        object key = t.Key != 0 ? (t.Key, t.Width) : t.Rgba;
        RenderTexture? rgba = t.Rgba.Length >= (long)t.Width * t.Height * 4 ? RenderTexture.FromRgba(t.Rgba, t.Width, t.Height, key) : null;
        if (t.Blocks is { } chain && Format(chain.Format) is { } format && chain.Levels.Length > 0)
            return new RenderTexture { Format = format, Width = chain.Width, Height = chain.Height, Levels = chain.Levels, Fallback = rgba, Key = key };
        return rgba;
    }

    private static WorldTexture? World(DecodedTexture? t) =>
        t is { } d && Render(d) is { } r ? new WorldTexture { Texture = r, StreamHash = d.Key } : null;

    public static WorldMesh Mesh(SceneBatch b)
    {
        IReadOnlyList<RenderTexture>? array = null;
        if (b.TextureArray is { Count: > 0 } layers)
        {
            var list = new List<RenderTexture>(layers.Count);
            foreach (var l in layers)
                if (l.Blocks is { } chain && FromChain(chain, l.Rgba) is { } r) list.Add(r);
            if (list.Count == layers.Count) array = list;
        }
        return new WorldMesh
        {
            Vertices = b.Vertices,
            Indices = b.Indices,
            TerrainExtra = b.TerrainExtra,
            Material = new WorldMaterial
            {
                Albedo = World(b.Texture),
                AlbedoArray = array,
                ArrayKey = b.TextureArray,
                Normal = World(b.Normal),
                Specular = World(b.Specular),
                Mask = b.Layers is { Length: > 0 } ? World(b.Mask) : null,
                Layers = b.Layers is { } ls ? [.. ls.Where(l => l is not null).Take(4).Select(l => World(l)).OfType<WorldTexture>()] : [],
                Terrain = b.Terrain is { } blend ? new WorldTerrainBlend
                {
                    Materials = [.. blend.Materials.Take(4).Select(World)],
                    UvSet = blend.UvSet,
                    LookupUvSet = blend.LookupUvSet,
                    UvScaleBias = blend.UvScaleBias,
                    HeightScale = blend.HeightScale,
                    HeightBias = blend.HeightBias,
                    Present = blend.Present,
                    Params = blend.Params,
                    Tint = World(blend.Tint),
                    TintIntensity = blend.TintIntensity,
                    TintBlend = blend.TintBlend,
                } : null,
                Cutout = b.Cutout,
                Blend = b.Blend,
                Decal = b.Decal,
                Water = b.Water,
                Coverage = b.Coverage,
                Billboard = b.Billboard,
                Emissive = b.Emissive,
                Bumpiness = b.Bumpiness,
                SpecularIntensity = b.SpecularIntensity,
                Look = new SurfaceLook(b.Look.Model, (int)b.Look.Surface, b.Look.Sheen, b.Look.Coat, b.Look.Lobes, b.Look.Scatter, b.Look.Glow),
            },
        };
    }

    private static Vector3 ToYUp(Vector3 zUp) => new(zUp.X, zUp.Z, -zUp.Y);

    public static WorldChunk Chunk(Scene scene)
    {
        var batches = new List<WorldBatch>(scene.Batches.Count);
        foreach (var b in scene.Batches)
        {
            if (b.Indices.Length == 0) continue;
            batches.Add(new WorldBatch { Mesh = Mesh(b), Center = ToYUp(b.Center), Radius = b.Radius, Small = b.Small, LodIds = b.LodIds, Triangles = b.Triangles });
        }
        var models = new Dictionary<(int, int), IReadOnlyList<WorldMesh>?>();
        var groups = new List<WorldGroup>(scene.InstanceGroups.Count);
        foreach (var g in scene.InstanceGroups)
        {
            var variant = (g.Model, g.Tint);
            if (!models.TryGetValue(variant, out var meshes))
            {
                meshes = scene.ModelBatches.TryGetValue(variant, out var merged) ? [.. merged.Where(m => m.Indices.Length > 0).Select(Mesh)] : null;
                models[variant] = meshes;
            }
            groups.Add(new WorldGroup
            {
                ModelKey = (scene.Models[g.Model].Archetype, g.Tint),
                Meshes = meshes,
                Transforms = g.Transforms,
                Center = ToYUp(g.Center),
                Radius = g.Radius,
                Small = g.Small,
                MaxDistance = g.MaxDistance,
                LodIds = g.LodIds,
            });
        }
        return new WorldChunk
        {
            Batches = batches,
            Groups = groups,
            Uploaded = () =>
            {
                foreach (var b in scene.Batches) b.Release();
                foreach (var list in scene.ModelBatches.Values)
                    foreach (var b in list) b.Release();
            },
        };
    }
}
