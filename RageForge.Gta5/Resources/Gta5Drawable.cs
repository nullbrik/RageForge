/* RAGEFORGE - GTA V Drawable */

using System.Numerics;
using RageForge.Core.Hashing;

namespace RageForge.Gta5.Resources;

public enum Gta5Emission : byte
{
    None = 0,
    Always = 1,
    Night = 2,
}

public enum Gta5RenderBucket : byte
{
    Opaque = 0,
    Alpha = 1,
    Decal = 2,
    Cutout = 3,
}

public sealed record Gta5Shader(uint NameHash, Gta5RenderBucket Bucket, string? Diffuse, string? Normal, float OrderNumber = 0)
{
    public IReadOnlyList<string?> Layers { get; init; } = [];
    public string? Lookup { get; init; }
    public float Bumpiness { get; init; } = 1f;
    public string? Specular { get; init; }
    public string? TintPalette { get; init; }

    private static readonly HashSet<uint> SecondColourTint =
    [
        .. new[] { "trees_normal_diffspec_tnt", "trees_tnt", "trees_normal_spec_tnt" }.Select(Joaat.Hash),
    ];

    public bool TintFromSecondColour => SecondColourTint.Contains(NameHash);
    public float SpecularIntensity { get; init; }
    public Vector4 TreeLod2Normal { get; init; }
    public Vector4 TreeLod2Params { get; init; }

    private static readonly uint TreesLod2 = Joaat.Hash("trees_lod2");

    public bool IsTreeLod2 => NameHash == TreesLod2;

    private static readonly HashSet<uint> EmissiveAlways =
    [
        .. new[]
        {
            "emissive", "emissive_clip", "emissive_speclum", "emissive_tnt", "emissivestrong", "emissive_alpha", "emissive_alpha_tnt",
            "emissive_additive_alpha", "emissivestrong_alpha", "glass_emissive", "glass_emissive_alpha", "decal_emissive_only",
        }.Select(Joaat.Hash),
    ];

    private static readonly HashSet<uint> EmissiveNight =
    [
        .. new[]
        {
            "emissivenight", "emissivenight_geomnightonly", "emissivenight_alpha", "normal_spec_reflect_emissivenight",
            "normal_spec_reflect_emissivenight_alpha", "glass_emissivenight", "glass_emissivenight_alpha", "decal_emissivenight_only",
        }.Select(Joaat.Hash),
    ];

    private static readonly HashSet<uint> GrassShaders =
    [
        .. new[] { "grass_batch", "grass", "grass_camera_aligned", "grass_fur", "grass_fur_mask", "grass_fur_lod" }.Select(Joaat.Hash),
    ];

    public bool IsGrass => GrassShaders.Contains(NameHash);

    public Gta5Emission Emission => EmissiveAlways.Contains(NameHash) ? Gta5Emission.Always : EmissiveNight.Contains(NameHash) ? Gta5Emission.Night : Gta5Emission.None;

    public bool IsTerrain => Layers.Any(l => l is not null);

    public static readonly uint PedHairSpiked = Joaat.Hash("ped_hair_spiked");

    public bool IsHiddenHairLayer => NameHash == PedHairSpiked && OrderNumber > 0;
}

public sealed class Gta5Mesh
{
    public required Vector3[] Positions { get; init; }
    public Vector3[]? Normals { get; init; }
    public Vector2[]? Uv { get; init; }
    public Vector2[]? Uv1 { get; init; }
    public Vector2[]? Uv2 { get; init; }
    public byte[]? Colors { get; init; }
    public byte[]? Colors1 { get; init; }
    public required uint[] Indices { get; init; }
    public int Shader { get; init; }
}

public sealed class Gta5Drawable
{
    public required string Name { get; init; }
    public uint Hash { get; init; }
    public required List<Gta5Mesh> Meshes { get; init; }
    public required List<Gta5Shader> Shaders { get; init; }
    public required List<Gta5Texture> Textures { get; init; }
    public int Bones { get; init; }
    public Gta5Drawable? Cloth { get; init; }

    public Gta5Shader? ShaderOf(Gta5Mesh mesh) => mesh.Shader >= 0 && mesh.Shader < Shaders.Count ? Shaders[mesh.Shader] : null;
}

public static class Gta5Drawables
{
    public const int DrawableVersion = 165;
    public const int FragmentVersion = 162;
    public const int OldFragmentVersion = 160;

    private const int MaxItems = 4096;
    private static readonly uint DiffuseSampler = Joaat.Hash("diffusesampler");
    private static readonly uint BumpSampler = Joaat.Hash("bumpsampler");
    private static readonly uint SpecSampler = Joaat.Hash("specsampler");
    private static readonly uint TintPaletteSampler = Joaat.Hash("tintpalettesampler");
    private static readonly uint SpecularIntensityParam = Joaat.Hash("specularintensitymult");
    private static readonly uint OrderNumber = Joaat.Hash("ordernumber");
    private static readonly uint BumpinessParam = Joaat.Hash("bumpiness");
    private static readonly uint TreeLod2NormalParam = Joaat.Hash("treelod2normal");
    private static readonly uint TreeLod2ParamsParam = Joaat.Hash("treelod2params");
    private static readonly uint LookupSampler = Joaat.Hash("lookupsampler");
    private static readonly uint[] LayerSamplers =
    [
        Joaat.Hash("texturesampler_layer0"), Joaat.Hash("texturesampler_layer1"), Joaat.Hash("texturesampler_layer2"), Joaat.Hash("texturesampler_layer3"),
    ];
    private static readonly uint[] DiffuseFallbacks =
    [
        Joaat.Hash("diffusesampler2"), Joaat.Hash("texturesamp"), Joaat.Hash("platebgsampler"), Joaat.Hash("diffusesamplerextra"),
    ];

    public static bool IsModel(string extension) => extension is ".ydr" or ".yft" or ".ydd";

    public static List<Gta5Drawable> Read(Rsc7Resource r, string extension)
    {
        switch (extension)
        {
            case ".ydr":
                Require(r, DrawableVersion);
                return [ReadDrawable(r, Rsc7Resource.SystemBase, null)];
            case ".yft":
                if (r.Version != FragmentVersion && r.Version != OldFragmentVersion)
                    Require(r, FragmentVersion);
                ulong drawable = r.U64(Rsc7Resource.SystemBase + 0x30);
                if (drawable == 0)
                    throw new InvalidDataException("fragment has no drawable.");
                ulong cloth = r.U64(Rsc7Resource.SystemBase + 0xF8);
                var main = ReadDrawable(r, drawable, null);
                return [cloth != 0 && cloth != drawable && TryReadDrawable(r, cloth, main.Name) is { } clothDrawable ? new Gta5Drawable
                {
                    Name = main.Name, Hash = main.Hash, Meshes = main.Meshes, Shaders = main.Shaders, Textures = main.Textures, Bones = main.Bones,
                    Cloth = clothDrawable,
                } : main];
            case ".ydd":
                Require(r, DrawableVersion);
                return ReadDictionary(r);
            default:
                throw new NotSupportedException($"{extension} is not a model.");
        }
    }

    private static void Require(Rsc7Resource r, int version)
    {
        if (r.Version != version)
            throw new NotSupportedException($"resource version {r.Version} not supported (expected {version}).");
    }

    private static List<Gta5Drawable> ReadDictionary(Rsc7Resource r)
    {
        ulong root = Rsc7Resource.SystemBase;
        ulong hashes = r.U64(root + 0x20);
        int count = Count(r.U16(root + 0x38));
        ulong list = r.U64(root + 0x30);
        var drawables = new List<Gta5Drawable>(count);
        for (int i = 0; i < count; i++)
        {
            ulong item = r.U64(list + (ulong)i * 8);
            if (item == 0) continue;
            uint hash = hashes != 0 ? r.U32(hashes + (ulong)i * 4) : 0;
            string fallback = hashes != 0 ? $"0x{hash:x8}" : $"drawable_{i}";
            var drawable = ReadDrawable(r, item, fallback, Gta5PedComponents.NameOf(hash));
            drawables.Add(new Gta5Drawable
            {
                Name = drawable.Name,
                Hash = hash,
                Meshes = drawable.Meshes,
                Shaders = drawable.Shaders,
                Textures = drawable.Textures,
                Bones = drawable.Bones,
            });
        }
        return drawables;
    }

    private static int Count(int n) => n <= MaxItems ? n : throw new InvalidDataException($"list claims {n} items.");

    private static Gta5Drawable? TryReadDrawable(Rsc7Resource r, ulong p, string name)
    {
        try
        {
            return ReadDrawable(r, p, name);
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    public static Gta5Drawable ReadDrawable(Rsc7Resource r, ulong p, string? fallbackName, string? overrideName = null)
    {
        ulong shaderGroup = r.U64(p + 0x10);
        var (shaders, textures) = shaderGroup != 0 ? ReadShaderGroup(r, shaderGroup) : ([], []);
        var bones = ReadBones(r, r.U64(p + 0x18));

        ulong models = 0;
        foreach (ulong lod in (ulong[])[0x50, 0x58, 0x60, 0x68])
            if ((models = r.U64(p + lod)) != 0) break;

        var meshes = new List<Gta5Mesh>();
        if (models != 0)
        {
            ulong list = r.U64(models);
            int count = Count(r.U16(models + 8));
            for (int i = 0; i < count; i++)
                ReadModel(r, r.U64(list + (ulong)i * 8), bones, meshes, shaders);
        }

        string name = overrideName ?? (r.String(r.U64(p + 0xA8)) is { Length: > 0 } n ? n.Split(".#")[0] : fallbackName ?? "drawable");
        return new Gta5Drawable { Name = name, Meshes = meshes, Shaders = shaders, Textures = textures, Bones = bones.Length };
    }

    private static (List<Gta5Shader>, List<Gta5Texture>) ReadShaderGroup(Rsc7Resource r, ulong p)
    {
        ulong dict = r.U64(p + 0x08);
        var textures = dict != 0 ? Gta5TextureDictionary.Read(r, dict) : [];
        ulong list = r.U64(p + 0x10);
        int count = Count(r.U16(p + 0x18));
        var shaders = new List<Gta5Shader>(count);
        for (int i = 0; i < count; i++)
            shaders.Add(ReadShader(r, r.U64(list + (ulong)i * 8)));
        return (shaders, textures);
    }

    private static Gta5Shader ReadShader(Rsc7Resource r, ulong p)
    {
        ulong parameters = r.U64(p);
        uint name = r.U32(p + 0x08);
        int count = r.U8(p + 0x10);
        var bucket = (Gta5RenderBucket)(r.U8(p + 0x11) & 3);

        ulong hashes = parameters + (ulong)count * 16;
        for (int i = 0; i < count; i++)
            hashes += (ulong)r.U8(parameters + (ulong)i * 16) * 16;

        string? diffuse = null, normal = null, fallback = null, lookup = null;
        var layers = new string?[LayerSamplers.Length];
        float order = 0, bumpiness = 1f, specularIntensity = 0f;
        string? specular = null, tintPalette = null;
        Vector4 treeNormal = default, treeParams = default;
        for (int i = 0; i < count; i++)
        {
            ulong param = parameters + (ulong)i * 16;
            if (r.U8(param) != 0)
            {
                uint vectorHash = r.U32(hashes + (ulong)i * 4);
                if (r.U64(param + 8) is var vector and not 0)
                {
                    if (vectorHash == OrderNumber) order = BitConverter.ToSingle(r.Span(vector, 4));
                    else if (vectorHash == BumpinessParam) bumpiness = BitConverter.ToSingle(r.Span(vector, 4));
                    else if (vectorHash == SpecularIntensityParam) specularIntensity = BitConverter.ToSingle(r.Span(vector, 4));
                    else if (vectorHash == TreeLod2NormalParam) treeNormal = Vector4Of(r.Span(vector, 16));
                    else if (vectorHash == TreeLod2ParamsParam) treeParams = Vector4Of(r.Span(vector, 16));
                }
                continue;
            }
            ulong texture = r.U64(param + 8);
            if (texture == 0 || r.String(r.U64(texture + 0x28)) is not { Length: > 0 } textureName) continue;
            uint hash = r.U32(hashes + (ulong)i * 4);
            if (hash == DiffuseSampler) diffuse = textureName;
            else if (hash == BumpSampler) normal = textureName;
            else if (hash == SpecSampler) specular = textureName;
            else if (hash == TintPaletteSampler) tintPalette = textureName;
            else if (hash == LookupSampler) lookup = textureName;
            else if (Array.IndexOf(LayerSamplers, hash) is var layer and >= 0) layers[layer] = textureName;
            else if (fallback is null && DiffuseFallbacks.Contains(hash)) fallback = textureName;
        }
        return new Gta5Shader(name, bucket, diffuse ?? fallback, normal, order)
        {
            Layers = layers.Any(l => l is not null) ? layers : [],
            Lookup = lookup,
            Bumpiness = float.IsFinite(bumpiness) ? bumpiness : 1f,
            Specular = specular,
            TintPalette = tintPalette,
            SpecularIntensity = float.IsFinite(specularIntensity) ? specularIntensity : 0f,
            TreeLod2Normal = treeNormal,
            TreeLod2Params = treeParams,
        };
    }

    private static Vector4 Vector4Of(ReadOnlySpan<byte> b) =>
        b.Length < 16 ? default : new Vector4(BitConverter.ToSingle(b), BitConverter.ToSingle(b[4..]), BitConverter.ToSingle(b[8..]), BitConverter.ToSingle(b[12..]));

    private static Matrix4x4[] ReadBones(Rsc7Resource r, ulong skeleton)
    {
        if (skeleton == 0) return [];
        ulong inverted = r.U64(skeleton + 0x28);
        int count = r.U16(skeleton + 0x5E);
        if (inverted == 0 || count == 0 || count > MaxItems) return [];
        var bones = new Matrix4x4[count];
        for (int i = 0; i < count; i++)
        {
            var f = r.Span(inverted + (ulong)i * 64, 64);
            var m = new Matrix4x4(
                F(f, 0), F(f, 1), F(f, 2), 0,
                F(f, 4), F(f, 5), F(f, 6), 0,
                F(f, 8), F(f, 9), F(f, 10), 0,
                F(f, 12), F(f, 13), F(f, 14), 1);
            bones[i] = Matrix4x4.Invert(m, out var world) ? world : Matrix4x4.Identity;
        }
        return bones;
    }

    private static float F(ReadOnlySpan<byte> b, int i) => BitConverter.ToSingle(b[(i * 4)..]);

    private static void ReadModel(Rsc7Resource r, ulong p, Matrix4x4[] bones, List<Gta5Mesh> meshes, List<Gta5Shader> shaders)
    {
        if (p == 0 || (r.U16(p + 0x2C) & 1) == 0) return;
        ulong geometries = r.U64(p + 0x08);
        int count = Count(r.U16(p + 0x10));
        ulong mapping = r.U64(p + 0x20);
        uint binding = r.U32(p + 0x28);
        bool skinned = ((binding >> 8) & 0xFF) != 0;
        int bone = (int)(binding >> 24);
        Matrix4x4? transform = !skinned && bone > 0 && bone < bones.Length ? bones[bone] : null;

        for (int i = 0; i < count; i++)
        {
            int shader = mapping != 0 ? r.U16(mapping + (ulong)i * 2) : -1;
            bool terrainShader = shader >= 0 && shader < shaders.Count && shaders[shader].IsTerrain;
            bool treeShader = shader >= 0 && shader < shaders.Count && shaders[shader].IsTreeLod2;
            var mesh = ReadGeometry(r, r.U64(geometries + (ulong)i * 8), shader, transform, terrainShader, treeShader);
            if (mesh is not null)
                meshes.Add(mesh);
        }
    }

    private static Gta5Mesh? ReadGeometry(Rsc7Resource r, ulong p, int shader, Matrix4x4? transform, bool terrainShader, bool treeShader = false)
    {
        if (p == 0) return null;
        ulong vb = r.U64(p + 0x18);
        ulong ib = r.U64(p + 0x38);
        if (vb == 0 || ib == 0) return null;

        int stride = r.U16(vb + 0x08);
        ulong data = r.U64(vb + 0x10);
        if (data == 0) data = r.U64(vb + 0x20);
        int vertexCount = (int)r.U32(vb + 0x18);
        var layout = Gta5VertexLayout.Read(r, r.U64(vb + 0x30));
        if (data == 0 || vertexCount == 0 || stride == 0 || !layout.Has(Gta5VertexSemantic.Position))
            return null;
        if (layout.Type(Gta5VertexSemantic.Position) != Gta5VertexType.Float3)
            throw new NotSupportedException($"position type {layout.Type(Gta5VertexSemantic.Position)} not supported.");
        if (layout.PackedSize != stride)
            throw new InvalidDataException($"vertex layout {layout.Flags:x}/{layout.Types:x16} packs {layout.PackedSize} bytes, stride is {stride}.");

        int vertexBytes = ByteLength(vertexCount, stride, "vertex");
        var vertices = r.Span(data, vertexBytes);
        if (vertices.Length < vertexBytes)
            throw new InvalidDataException("vertex data truncated.");

        var positions = new Vector3[vertexCount];
        int po = layout.Offset(Gta5VertexSemantic.Position);
        for (int i = 0; i < vertexCount; i++)
        {
            var v = Vec3(vertices, i * stride + po);
            positions[i] = transform is { } t ? Vector3.Transform(v, t) : v;
        }

        Vector3[]? normals = null;
        if (layout.Has(Gta5VertexSemantic.Normal) && layout.Type(Gta5VertexSemantic.Normal) == Gta5VertexType.Float3)
        {
            normals = new Vector3[vertexCount];
            int no = layout.Offset(Gta5VertexSemantic.Normal);
            for (int i = 0; i < vertexCount; i++)
            {
                var n = Vec3(vertices, i * stride + no);
                normals[i] = transform is { } t ? Vector3.Normalize(Vector3.TransformNormal(n, t)) : n;
            }
        }

        var uv = ReadUv(layout, Gta5VertexSemantic.TexCoord0, vertices, stride, vertexCount);
        var colors = ReadColours(layout, Gta5VertexSemantic.Colour0, vertices, stride, vertexCount);
        bool terrain = terrainShader || layout.Has(Gta5VertexSemantic.Colour1);
        var uv1 = terrain || treeShader ? ReadUv(layout, Gta5VertexSemantic.TexCoord1, vertices, stride, vertexCount) : null;
        var uv2 = treeShader ? ReadUv(layout, Gta5VertexSemantic.TexCoord2, vertices, stride, vertexCount) : null;
        var colors1 = terrain ? ReadColours(layout, Gta5VertexSemantic.Colour1, vertices, stride, vertexCount) : null;

        int indexCount = (int)r.U32(ib + 0x08);
        int indexBytes = ByteLength(indexCount, 2, "index");
        var indexData = r.Span(r.U64(ib + 0x10), indexBytes);
        if (indexData.Length < indexBytes)
            throw new InvalidDataException("index data truncated.");
        var indices = new uint[indexCount - indexCount % 3];
        for (int i = 0; i < indices.Length; i++)
        {
            uint index = BitConverter.ToUInt16(indexData[(i * 2)..]);
            if (index >= vertexCount)
                throw new InvalidDataException($"index {index} out of {vertexCount} vertices.");
            indices[i] = index;
        }

        return new Gta5Mesh { Positions = positions, Normals = normals, Uv = uv, Uv1 = uv1, Uv2 = uv2, Colors = colors, Colors1 = colors1, Indices = indices, Shader = shader };
    }

    private static int ByteLength(int count, int size, string what)
    {
        long bytes = (long)count * size;
        return count >= 0 && bytes <= Array.MaxLength
            ? (int)bytes
            : throw new InvalidDataException($"{what} count {count} is out of range.");
    }

    private static Vector2[]? ReadUv(Gta5VertexLayout layout, Gta5VertexSemantic semantic, ReadOnlySpan<byte> vertices, int stride, int vertexCount)
    {
        if (!layout.Has(semantic)) return null;
        int uo = layout.Offset(semantic);
        var type = layout.Type(semantic);
        if (type is not (Gta5VertexType.Float2 or Gta5VertexType.Half2)) return null;
        var uv = new Vector2[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            int o = i * stride + uo;
            uv[i] = type == Gta5VertexType.Float2
                ? new Vector2(BitConverter.ToSingle(vertices[o..]), BitConverter.ToSingle(vertices[(o + 4)..]))
                : new Vector2((float)BitConverter.ToHalf(vertices[o..]), (float)BitConverter.ToHalf(vertices[(o + 2)..]));
        }
        return uv;
    }

    private static byte[]? ReadColours(Gta5VertexLayout layout, Gta5VertexSemantic semantic, ReadOnlySpan<byte> vertices, int stride, int vertexCount)
    {
        if (!layout.Has(semantic) || layout.Type(semantic) != Gta5VertexType.Colour) return null;
        var colors = new byte[vertexCount * 4];
        int co = layout.Offset(semantic);
        for (int i = 0; i < vertexCount; i++)
        {
            int o = i * stride + co;
            colors[i * 4] = vertices[o + 2];
            colors[i * 4 + 1] = vertices[o + 1];
            colors[i * 4 + 2] = vertices[o];
            colors[i * 4 + 3] = vertices[o + 3];
        }
        return colors;
    }

    private static Vector3 Vec3(ReadOnlySpan<byte> b, int o) =>
        new(BitConverter.ToSingle(b[o..]), BitConverter.ToSingle(b[(o + 4)..]), BitConverter.ToSingle(b[(o + 8)..]));
}
