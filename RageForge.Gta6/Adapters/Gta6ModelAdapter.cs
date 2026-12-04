/* RAGEFORGE - GTA VI Model Adapter */

using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Model;
using RageForge.Rage.Models;
using RageForge.Rage.Resources;
using GameDrawable = RageForge.Gta6.Model.Drawable;
using GameSkeleton = RageForge.Gta6.Model.Skeleton;
using SharedBone = RageForge.Rage.Models.Bone;
using SharedDrawable = RageForge.Rage.Models.Drawable;
using SharedSkeleton = RageForge.Rage.Models.Skeleton;

namespace RageForge.Gta6.Adapters;

public sealed class Gta6DrawableReader(TextureCatalog? catalog = null) : IDrawableReader
{
    public TextureCatalog? Catalog { get; } = catalog;

    public bool CanRead(string extension) => true;

    public IReadOnlyList<SharedDrawable> Read(IResource resource, string extension)
    {
        var r = Gta6Adapters.Rage(resource);
        var skeleton = GameSkeleton.Find(r) is { } s ? ToSkeleton(s) : null;
        string name = RageResource.FindResourceName(r.Sys)?.Name ?? "drawable";
        if (DrawableTree.Dictionary(r) is { Count: > 0 } children)
            return children.Select(c => ToDrawable($"0x{c.Hash:x8}", c.Hash, GameDrawable.ExtractMeshes(r, Catalog, c.Drawable), skeleton)).ToList();
        return [ToDrawable(name, RageForge.Core.Hashing.Joaat.Hash(name), GameDrawable.ExtractMeshes(r, Catalog), skeleton)];
    }

    public static SharedDrawable ToDrawable(string name, uint hash, IReadOnlyList<DecodedMesh> meshes, SharedSkeleton? skeleton = null) => new()
    {
        Name = name,
        NameHash = hash,
        Meshes = meshes.Select((m, i) => ToMesh(m, i)).ToList(),
        Materials = meshes.Select(ToMaterial).ToList(),
        Skeleton = skeleton,
    };

    public static Mesh ToMesh(DecodedMesh mesh, int material = -1)
    {
        int count = mesh.Positions.Count;
        var streams = new List<VertexStream>
        {
            VertexStream.Of(VertexSemantic.Position, 0, mesh.Positions.Select(p => new Vector3(p.X, p.Y, p.Z)).ToArray()),
        };
        if (mesh.Normals is { } normals && normals.Count == count)
            streams.Add(VertexStream.Of(VertexSemantic.Normal, 0, normals.Select(n => new Vector3(n.X, n.Y, n.Z)).ToArray()));
        int set = 0;
        foreach (var (_, uv) in mesh.Uvs)
            if (uv.Count == count)
                streams.Add(VertexStream.Of(VertexSemantic.TexCoord, set++, uv.Select(t => new Vector2(t.U, t.V)).ToArray()));
        AddBytes(streams, VertexSemantic.Colour, 0, VertexComponent.UNorm8, mesh.Colors, count);
        AddBytes(streams, VertexSemantic.Colour, 1, VertexComponent.UNorm8, mesh.Colors1, count);
        AddBytes(streams, VertexSemantic.BlendWeights, 0, VertexComponent.UNorm8, mesh.Weights, count);
        AddBytes(streams, VertexSemantic.Region, 0, VertexComponent.UInt8, mesh.Regions, count);
        if (mesh.Joints is { } joints && joints.Length == 4 * count)
            streams.Add(VertexStream.Of(VertexSemantic.BlendIndices, 0, 4, joints));
        return Mesh.Create(streams, [.. mesh.Indices], material, mesh.BonePalette);
    }

    public static Material ToMaterial(DecodedMesh mesh)
    {
        var textures = new List<MaterialTexture>();
        var seen = new HashSet<ulong>();
        if (mesh.TextureHash is { } albedo && seen.Add(albedo))
            textures.Add(new MaterialTexture(TextureRole.Albedo, SlotOf(mesh, albedo), mesh.TextureName, albedo));
        if (mesh.NormalHash is { } normal && seen.Add(normal))
            textures.Add(new MaterialTexture(TextureRole.Normal, SlotOf(mesh, normal), null, normal));
        if (mesh.TerrainMaterial is { } terrain)
        {
            if (seen.Add(terrain.Mask))
                textures.Add(new MaterialTexture(TextureRole.Mask, SlotOf(mesh, terrain.Mask), null, terrain.Mask));
            for (int i = 0; i < terrain.Layers.Length; i++)
                textures.Add(new MaterialTexture(TextureRole.TerrainLayer, SlotOf(mesh, terrain.Layers[i]), null, terrain.Layers[i], i));
        }
        foreach (var (slot, hash) in mesh.TextureParams)
            if (seen.Add(hash))
                textures.Add(new MaterialTexture(slot == GameDrawable.PaletteSlot ? TextureRole.TintPalette : TextureRole.Other, slot, null, hash));

        return new Material
        {
            EffectHash = mesh.Shader,
            EffectName = ShadingModels.Name(mesh.Shader),
            Shading = ShadingOf(mesh),
            Parameters = mesh.Constants.ToDictionary(c => c.Key, c => c.Value.Select(BitConverter.UInt32BitsToSingle).ToArray()),
            Textures = textures,
        };
    }

    public static ShadingModel ShadingOf(DecodedMesh mesh)
    {
        if (mesh.Strands) return ShadingModel.Hair;
        if (mesh.Cornea) return ShadingModel.Eye;
        if (mesh.Skin) return ShadingModel.Skin;
        if (mesh.TerrainMaterial is not null) return ShadingModel.Terrain;
        var surface = ShadingModels.Classify(mesh.Shader, mesh.Constants).Surface;
        switch (surface)
        {
            case SurfaceKind.Glass or SurfaceKind.Window: return ShadingModel.Glass;
            case SurfaceKind.Water: return ShadingModel.Water;
            case SurfaceKind.Paint: return ShadingModel.Paint;
            case SurfaceKind.Emissive: return ShadingModel.Emissive;
        }
        return mesh.Pass switch
        {
            MaterialPass.Alpha => ShadingModel.Translucent,
            MaterialPass.Decal => ShadingModel.Decal,
            MaterialPass.Cutout => ShadingModel.Cutout,
            _ => mesh.TextureCutout ? ShadingModel.Cutout : ShadingModel.Opaque,
        };
    }

    public static SharedSkeleton ToSkeleton(GameSkeleton skeleton) =>
        new(skeleton.Bones.Select(b => new SharedBone(b.Index, b.Name, b.NameHash, b.Parent, b.Translation, b.Rotation, b.Scale)).ToList());

    private static uint SlotOf(DecodedMesh mesh, ulong hash)
    {
        foreach (var (slot, h) in mesh.TextureParams)
            if (h == hash)
                return slot;
        return 0;
    }

    private static void AddBytes(List<VertexStream> streams, VertexSemantic semantic, int set, VertexComponent component, byte[]? data, int count)
    {
        if (data is not null && data.Length == 4 * count)
            streams.Add(VertexStream.Of(semantic, set, component, 4, data));
    }
}
