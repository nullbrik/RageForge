/* RAGEFORGE - GTA V Model Adapter */

using System.Numerics;
using RageForge.Core.Hashing;
using RageForge.Gta5.Resources;
using RageForge.Rage.Models;
using RageForge.Rage.Resources;

namespace RageForge.Gta5.Adapters;

public sealed class Gta5DrawableReader : IDrawableReader
{
    private static readonly uint DiffuseSampler = Joaat.Hash("diffusesampler");
    private static readonly uint BumpSampler = Joaat.Hash("bumpsampler");
    private static readonly uint SpecSampler = Joaat.Hash("specsampler");
    private static readonly uint TintPaletteSampler = Joaat.Hash("tintpalettesampler");
    private static readonly uint LookupSampler = Joaat.Hash("lookupsampler");
    private static readonly uint[] LayerSamplers =
    [
        Joaat.Hash("texturesampler_layer0"), Joaat.Hash("texturesampler_layer1"), Joaat.Hash("texturesampler_layer2"), Joaat.Hash("texturesampler_layer3"),
    ];

    public static readonly uint Bumpiness = Joaat.Hash("bumpiness");
    public static readonly uint SpecularIntensity = Joaat.Hash("specularintensitymult");
    public static readonly uint OrderNumber = Joaat.Hash("ordernumber");
    public static readonly uint TreeLod2Normal = Joaat.Hash("treelod2normal");
    public static readonly uint TreeLod2Params = Joaat.Hash("treelod2params");

    public bool CanRead(string extension) => Gta5Drawables.IsModel(extension);

    public IReadOnlyList<Drawable> Read(IResource resource, string extension) =>
        Gta5Drawables.Read(Gta5Adapters.Rsc7(resource), extension).Select(ToDrawable).ToList();

    public static Drawable ToDrawable(Gta5Drawable drawable) => new()
    {
        Name = drawable.Name,
        NameHash = drawable.Hash != 0 ? drawable.Hash : Joaat.Hash(drawable.Name),
        Meshes = drawable.Meshes.Select(ToMesh).ToList(),
        Materials = drawable.Shaders.Select(ToMaterial).ToList(),
    };

    public static Mesh ToMesh(Gta5Mesh mesh)
    {
        var streams = new List<VertexStream> { VertexStream.Of(VertexSemantic.Position, 0, mesh.Positions) };
        if (mesh.Normals is { } n) streams.Add(VertexStream.Of(VertexSemantic.Normal, 0, n));
        if (mesh.Uv is { } uv0) streams.Add(VertexStream.Of(VertexSemantic.TexCoord, 0, uv0));
        if (mesh.Uv1 is { } uv1) streams.Add(VertexStream.Of(VertexSemantic.TexCoord, 1, uv1));
        if (mesh.Uv2 is { } uv2) streams.Add(VertexStream.Of(VertexSemantic.TexCoord, 2, uv2));
        if (mesh.Colors is { } c0) streams.Add(VertexStream.Of(VertexSemantic.Colour, 0, VertexComponent.UNorm8, 4, c0));
        if (mesh.Colors1 is { } c1) streams.Add(VertexStream.Of(VertexSemantic.Colour, 1, VertexComponent.UNorm8, 4, c1));
        return Mesh.Create(streams, mesh.Indices, mesh.Shader);
    }

    public static Material ToMaterial(Gta5Shader shader)
    {
        var textures = new List<MaterialTexture>();
        void Add(TextureRole role, uint slot, string? name, int layer = 0)
        {
            if (name is { Length: > 0 })
                textures.Add(new MaterialTexture(role, slot, name, Joaat.Hash(name), layer));
        }
        Add(TextureRole.Albedo, DiffuseSampler, shader.Diffuse);
        Add(TextureRole.Normal, BumpSampler, shader.Normal);
        Add(TextureRole.Specular, SpecSampler, shader.Specular);
        Add(TextureRole.TintPalette, TintPaletteSampler, shader.TintPalette);
        Add(TextureRole.Lookup, LookupSampler, shader.Lookup);
        for (int i = 0; i < shader.Layers.Count && i < LayerSamplers.Length; i++)
            Add(TextureRole.TerrainLayer, LayerSamplers[i], shader.Layers[i], i);

        var parameters = new Dictionary<uint, float[]>
        {
            [Bumpiness] = [shader.Bumpiness],
            [SpecularIntensity] = [shader.SpecularIntensity],
            [OrderNumber] = [shader.OrderNumber],
        };
        if (shader.IsTreeLod2)
        {
            parameters[TreeLod2Normal] = Floats(shader.TreeLod2Normal);
            parameters[TreeLod2Params] = Floats(shader.TreeLod2Params);
        }

        return new Material
        {
            EffectHash = shader.NameHash,
            Shading = ShadingOf(shader),
            Parameters = parameters,
            Textures = textures,
        };
    }

    public static ShadingModel ShadingOf(Gta5Shader shader)
    {
        if (shader.IsTerrain) return ShadingModel.Terrain;
        if (shader.IsGrass) return ShadingModel.Vegetation;
        if (shader.Emission != Gta5Emission.None) return ShadingModel.Emissive;
        return shader.Bucket switch
        {
            Gta5RenderBucket.Alpha => ShadingModel.Translucent,
            Gta5RenderBucket.Decal => ShadingModel.Decal,
            Gta5RenderBucket.Cutout => ShadingModel.Cutout,
            _ => ShadingModel.Opaque,
        };
    }

    private static float[] Floats(Vector4 v) => [v.X, v.Y, v.Z, v.W];
}
