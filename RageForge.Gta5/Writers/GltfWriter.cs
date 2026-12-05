/* RAGEFORGE - glTF Writer */

using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace RageForge.Gta5.Writers;

public enum GltfAlpha
{
    Opaque,
    Mask,
    Blend,
}

public sealed record GltfPbr(
    byte[]? MetallicRoughnessPng = null,
    float Metallic = 0,
    float Roughness = 1,
    byte[]? SpecularPng = null,
    float? Specular = null,
    Vector3? SpecularColor = null,
    Vector3? SheenColor = null,
    float SheenRoughness = 0,
    float? Transmission = null,
    byte[]? EmissivePng = null,
    Vector3? Emissive = null,
    Vector4? BaseColorFactor = null,
    byte[]? OcclusionPng = null,
    float OcclusionStrength = 1,
    float? Ior = null,
    byte[]? DiffuseTransmissionPng = null,
    float? DiffuseTransmission = null,
    Vector3? DiffuseTransmissionColor = null,
    float? Clearcoat = null,
    float ClearcoatRoughness = 0,
    float? Iridescence = null,
    float IridescenceIor = 1.3f,
    float IridescenceThickness = 400,
    float? Anisotropy = null,
    float? EmissiveStrength = null,
    int BaseColorTexCoord = 0,
    string? Extras = null,
    bool DoubleSided = false);

public sealed record GltfMaterial(string Name, byte[]? BaseColorPng, byte[]? NormalPng, GltfAlpha Alpha, GltfPbr? Pbr = null);

public sealed record GltfMorphTarget(string Name, Vector3[] Positions, Vector3[]? Normals = null, float Weight = 0);

public sealed record GltfMesh(string Name, Vector3[] Positions, Vector3[]? Normals, Vector2[]? Uv, uint[] Indices, int Material, ushort[]? Joints = null, float[]? Weights = null, IReadOnlyList<GltfMorphTarget>? Morphs = null,
    Vector2[]? Uv1 = null, Vector4[]? Colors = null);

public sealed record GltfNode(string Name, int Mesh, Matrix4x4 Transform);

public sealed record GltfBone(string Name, int Parent, Matrix4x4 Bind, Matrix4x4? Pose = null);

public enum GltfPath
{
    Rotation,
    Translation,
}

public sealed record GltfChannel(int Bone, GltfPath Path, float[] Times, Vector4[] Values);

public sealed record GltfAnimation(string Name, IReadOnlyList<GltfChannel> Channels);

public static class GltfWriter
{
    private const uint GlbMagic = 0x46546C67;
    private const uint JsonChunk = 0x4E4F534A;
    private const uint BinChunk = 0x004E4942;
    private const int FloatType = 5126;
    private const int UIntType = 5125;
    private const int UShortType = 5123;
    private const int ArrayBuffer = 34962;
    private const int ElementArrayBuffer = 34963;

    public static byte[] WriteGlb(IReadOnlyList<GltfMesh> meshes, IReadOnlyList<GltfMaterial> materials, string generator = "RageForge", IReadOnlyList<GltfBone>? bones = null,
        IReadOnlyList<GltfAnimation>? animations = null, IReadOnlyList<GltfNode>? nodes = null)
    {
        bones ??= [];
        if (nodes is not null && (bones.Count > 0 || animations is { Count: > 0 }))
            throw new ArgumentException("placed nodes cannot be combined with a skeleton or animations.", nameof(nodes));
        animations ??= [];
        var bin = new MemoryStream();
        var views = new List<(int Offset, int Length, int? Target)>();
        var accessors = new List<Action<Utf8JsonWriter>>();

        int View(ReadOnlySpan<byte> bytes, int? target)
        {
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            int offset = (int)bin.Length;
            bin.Write(bytes);
            views.Add((offset, bytes.Length, target));
            return views.Count - 1;
        }

        int Accessor(int view, int componentType, int count, string type, Vector3? min = null, Vector3? max = null)
        {
            accessors.Add(w =>
            {
                w.WriteStartObject();
                w.WriteNumber("bufferView", view);
                w.WriteNumber("componentType", componentType);
                w.WriteNumber("count", count);
                w.WriteString("type", type);
                if (min is { } lo && max is { } hi)
                {
                    w.WriteStartArray("min");
                    w.WriteNumberValue(lo.X); w.WriteNumberValue(lo.Y); w.WriteNumberValue(lo.Z);
                    w.WriteEndArray();
                    w.WriteStartArray("max");
                    w.WriteNumberValue(hi.X); w.WriteNumberValue(hi.Y); w.WriteNumberValue(hi.Z);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            });
            return accessors.Count - 1;
        }

        var images = new List<int>();
        var imageOf = new Dictionary<byte[], int>(ReferenceEqualityComparer.Instance);
        var materialTextures = new List<(int? Base, int? Normal, int? MetallicRoughness, int? Specular, int? Emissive, int? Occlusion, int? Diffuse)>();
        foreach (var m in materials)
        {
            int? b = m.BaseColorPng is { } png ? AddImage(png) : null;
            int? n = m.NormalPng is { } npng ? AddImage(npng) : null;
            int? mr = m.Pbr?.MetallicRoughnessPng is { } mrpng ? AddImage(mrpng) : null;
            int? sp = m.Pbr?.SpecularPng is { } sppng ? AddImage(sppng) : null;
            int? em = m.Pbr?.EmissivePng is { } empng ? AddImage(empng) : null;
            int? oc = m.Pbr?.OcclusionPng is { } ocpng ? AddImage(ocpng) : null;
            int? dt = m.Pbr?.DiffuseTransmissionPng is { } dtpng ? AddImage(dtpng) : null;
            materialTextures.Add((b, n, mr, sp, em, oc, dt));
        }
        var extensions = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var m in materials)
        {
            if (m.Pbr is not { } pbr) continue;
            foreach (var e in Extensions(pbr)) extensions.Add(e);
        }

        int AddImage(byte[] png)
        {
            if (imageOf.TryGetValue(png, out int known)) return known;
            images.Add(View(png, null));
            imageOf[png] = images.Count - 1;
            return images.Count - 1;
        }

        var primitives = new List<(string Name, int Position, int? Normal, int? Uv, int Indices, int Material, int? Joints, int? Weights, List<(string Name, int Position, int? Normal)> Targets,
            int? Uv1, int? Color, float[] TargetWeights)>();
        foreach (var mesh in meshes)
        {
            var positions = YUp(mesh.Positions);
            var (min, max) = Bounds(positions);
            int pos = Accessor(View(Floats(positions), ArrayBuffer), FloatType, positions.Length, "VEC3", min, max);
            int? nrm = mesh.Normals is { } normals && normals.Length == positions.Length
                ? Accessor(View(Floats(UnitNormals(normals)), ArrayBuffer), FloatType, normals.Length, "VEC3")
                : null;
            int? uv = mesh.Uv is { } uvs && uvs.Length == positions.Length
                ? Accessor(View(Floats(uvs), ArrayBuffer), FloatType, uvs.Length, "VEC2")
                : null;
            int? uv1 = mesh.Uv1 is { } uvs1 && uvs1.Length == positions.Length
                ? Accessor(View(Floats(uvs1), ArrayBuffer), FloatType, uvs1.Length, "VEC2")
                : null;
            int? color = mesh.Colors is { } colors && colors.Length == positions.Length
                ? Accessor(View(Floats(colors), ArrayBuffer), FloatType, colors.Length, "VEC4")
                : null;
            var indexBytes = new byte[mesh.Indices.Length * 4];
            for (int i = 0; i < mesh.Indices.Length; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(indexBytes.AsSpan(i * 4), mesh.Indices[i]);
            int idx = Accessor(View(indexBytes, ElementArrayBuffer), UIntType, mesh.Indices.Length, "SCALAR");
            int? joints = null, weights = null;
            if (bones.Count > 0 && mesh.Joints is { } js && mesh.Weights is { } ws && js.Length == 4 * positions.Length && ws.Length == js.Length)
            {
                var jointBytes = new byte[js.Length * 2];
                for (int i = 0; i < js.Length; i++)
                    BinaryPrimitives.WriteUInt16LittleEndian(jointBytes.AsSpan(i * 2), js[i]);
                joints = Accessor(View(jointBytes, ArrayBuffer), UShortType, positions.Length, "VEC4");
                weights = Accessor(View(Floats(ws), ArrayBuffer), FloatType, positions.Length, "VEC4");
            }
            var targets = new List<(string, int, int?)>();
            var targetWeights = new List<float>();
            foreach (var morph in mesh.Morphs ?? [])
            {
                if (morph.Positions.Length != positions.Length) continue;
                var deltas = YUp(morph.Positions);
                var (dMin, dMax) = Bounds(deltas);
                int tp = Accessor(View(Floats(deltas), ArrayBuffer), FloatType, deltas.Length, "VEC3", dMin, dMax);
                int? tn = nrm is not null && morph.Normals is { } mn && mn.Length == positions.Length
                    ? Accessor(View(Floats(YUp(mn)), ArrayBuffer), FloatType, mn.Length, "VEC3")
                    : null;
                targets.Add((morph.Name, tp, tn));
                targetWeights.Add(morph.Weight);
            }
            primitives.Add((mesh.Name, pos, nrm, uv, idx, mesh.Material, joints, weights, targets, uv1, color, [.. targetWeights]));
        }

        var yUp = bones.Select(b => ToYUp(b.Bind)).ToArray();
        var posed = bones.Select(b => ToYUp(b.Pose ?? b.Bind)).ToArray();
        int? inverseBinds = null;
        if (bones.Count > 0)
            inverseBinds = Accessor(View(Floats(Array.ConvertAll(yUp, m => Matrix4x4.Invert(m, out var inv) ? inv : Matrix4x4.Identity)), null), FloatType, bones.Count, "MAT4");
        bool skinned = primitives.Any(p => p.Joints is not null);
        int boneBase = nodes?.Count ?? primitives.Count;
        var animationAccessors = new List<(string Name, List<(int Input, int Output, int Node, string Path)> Channels)>();
        foreach (var animation in animations)
        {
            var channels = new List<(int, int, int, string)>();
            foreach (var c in animation.Channels)
            {
                if (c.Bone < 0 || c.Bone >= bones.Count || c.Times.Length == 0 || c.Times.Length != c.Values.Length) continue;
                int input = View(Floats(c.Times), null);
                float tMin = c.Times.Min(), tMax = c.Times.Max();
                accessors.Add(w =>
                {
                    w.WriteStartObject();
                    w.WriteNumber("bufferView", input);
                    w.WriteNumber("componentType", FloatType);
                    w.WriteNumber("count", c.Times.Length);
                    w.WriteString("type", "SCALAR");
                    w.WriteStartArray("min"); w.WriteNumberValue(tMin); w.WriteEndArray();
                    w.WriteStartArray("max"); w.WriteNumberValue(tMax); w.WriteEndArray();
                    w.WriteEndObject();
                });
                int inputAccessor = accessors.Count - 1;
                int output = c.Path == GltfPath.Rotation
                    ? Accessor(View(Floats(Array.ConvertAll(c.Values, q => Quaternion.Normalize(new Quaternion(q.X, q.Z, -q.Y, q.W)))), null), FloatType, c.Values.Length, "VEC4")
                    : Accessor(View(Floats(Array.ConvertAll(c.Values, t => new Vector3(t.X, t.Z, -t.Y))), null), FloatType, c.Values.Length, "VEC3");
                channels.Add((inputAccessor, output, boneBase + c.Bone, c.Path == GltfPath.Rotation ? "rotation" : "translation"));
            }
            if (channels.Count > 0) animationAccessors.Add((animation.Name, channels));
        }

        while (bin.Length % 4 != 0) bin.WriteByte(0);

        var children = new List<int>?[bones.Count];
        for (int c = 0; c < bones.Count; c++)
            if (bones[c].Parent >= 0 && bones[c].Parent < bones.Count)
                (children[bones[c].Parent] ??= []).Add(c);

        var json = new MemoryStream();
        using (var w = new Utf8JsonWriter(json))
        {
            w.WriteStartObject();
            if (extensions.Count > 0)
            {
                w.WriteStartArray("extensionsUsed");
                foreach (var e in extensions) w.WriteStringValue(e);
                w.WriteEndArray();
            }
            w.WriteStartObject("asset");
            w.WriteString("version", "2.0");
            w.WriteString("generator", generator);
            w.WriteEndObject();
            w.WriteNumber("scene", 0);
            w.WriteStartArray("scenes");
            w.WriteStartObject();
            w.WriteStartArray("nodes");
            for (int i = 0; i < boneBase; i++) w.WriteNumberValue(i);
            for (int i = 0; i < bones.Count; i++)
                if (bones[i].Parent < 0 || bones[i].Parent >= bones.Count) w.WriteNumberValue(boneBase + i);
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();

            w.WriteStartArray("nodes");
            foreach (var node in nodes ?? [])
            {
                if (node.Mesh < 0 || node.Mesh >= primitives.Count)
                    throw new ArgumentException($"node {node.Name} references mesh {node.Mesh} of {primitives.Count}.", nameof(nodes));
                w.WriteStartObject();
                w.WriteString("name", node.Name);
                w.WriteNumber("mesh", node.Mesh);
                if (!node.Transform.IsIdentity)
                {
                    w.WriteStartArray("matrix");
                    foreach (float f in Elements(ToYUp(node.Transform))) w.WriteNumberValue(f);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            for (int i = 0; nodes is null && i < primitives.Count; i++)
            {
                w.WriteStartObject();
                w.WriteString("name", primitives[i].Name);
                w.WriteNumber("mesh", i);
                if (primitives[i].Joints is not null) w.WriteNumber("skin", 0);
                w.WriteEndObject();
            }
            for (int i = 0; i < bones.Count; i++)
            {
                w.WriteStartObject();
                w.WriteString("name", bones[i].Name);
                int parent = bones[i].Parent;
                var local = parent >= 0 && parent < bones.Count && Matrix4x4.Invert(posed[parent], out var parentInverse) ? posed[i] * parentInverse : posed[i];
                if (animationAccessors.Count > 0 && Matrix4x4.Decompose(local, out var scale, out var rotation, out var translation))
                {
                    w.WriteStartArray("translation"); w.WriteNumberValue(translation.X); w.WriteNumberValue(translation.Y); w.WriteNumberValue(translation.Z); w.WriteEndArray();
                    w.WriteStartArray("rotation"); w.WriteNumberValue(rotation.X); w.WriteNumberValue(rotation.Y); w.WriteNumberValue(rotation.Z); w.WriteNumberValue(rotation.W); w.WriteEndArray();
                    w.WriteStartArray("scale"); w.WriteNumberValue(scale.X); w.WriteNumberValue(scale.Y); w.WriteNumberValue(scale.Z); w.WriteEndArray();
                }
                else
                {
                    w.WriteStartArray("matrix");
                    foreach (float f in Elements(local)) w.WriteNumberValue(f);
                    w.WriteEndArray();
                }
                if (children[i] is { } kids)
                {
                    w.WriteStartArray("children");
                    foreach (int c in kids) w.WriteNumberValue(boneBase + c);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();

            if (skinned && inverseBinds is { } ibm)
            {
                w.WriteStartArray("skins");
                w.WriteStartObject();
                w.WriteNumber("inverseBindMatrices", ibm);
                w.WriteStartArray("joints");
                for (int i = 0; i < bones.Count; i++) w.WriteNumberValue(boneBase + i);
                w.WriteEndArray();
                w.WriteEndObject();
                w.WriteEndArray();
            }

            w.WriteStartArray("meshes");
            foreach (var p in primitives)
            {
                w.WriteStartObject();
                w.WriteString("name", p.Name);
                w.WriteStartArray("primitives");
                w.WriteStartObject();
                w.WriteStartObject("attributes");
                w.WriteNumber("POSITION", p.Position);
                if (p.Normal is { } n) w.WriteNumber("NORMAL", n);
                if (p.Uv is { } t) w.WriteNumber("TEXCOORD_0", t);
                if (p.Uv1 is { } t1) w.WriteNumber("TEXCOORD_1", t1);
                if (p.Color is { } c0) w.WriteNumber("COLOR_0", c0);
                if (p.Joints is { } j && p.Weights is { } wt)
                {
                    w.WriteNumber("JOINTS_0", j);
                    w.WriteNumber("WEIGHTS_0", wt);
                }
                w.WriteEndObject();
                w.WriteNumber("indices", p.Indices);
                if (p.Material >= 0 && p.Material < materials.Count) w.WriteNumber("material", p.Material);
                w.WriteNumber("mode", 4);
                if (p.Targets.Count > 0)
                {
                    w.WriteStartArray("targets");
                    foreach (var (_, tp, tn) in p.Targets)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("POSITION", tp);
                        if (tn is { } tnv) w.WriteNumber("NORMAL", tnv);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                w.WriteEndObject();
                w.WriteEndArray();
                if (p.Targets.Count > 0)
                {
                    w.WriteStartArray("weights");
                    foreach (var tw in p.TargetWeights) w.WriteNumberValue(tw);
                    w.WriteEndArray();
                    w.WriteStartObject("extras");
                    w.WriteStartArray("targetNames");
                    foreach (var (name, _, _) in p.Targets) w.WriteStringValue(name);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("materials");
            for (int i = 0; i < materials.Count; i++)
                WriteMaterial(w, materials[i], materialTextures[i]);
            w.WriteEndArray();

            if (images.Count > 0)
            {
                w.WriteStartArray("samplers");
                w.WriteStartObject();
                w.WriteNumber("magFilter", 9729);
                w.WriteNumber("minFilter", 9987);
                w.WriteNumber("wrapS", 10497);
                w.WriteNumber("wrapT", 10497);
                w.WriteEndObject();
                w.WriteEndArray();
                w.WriteStartArray("images");
                foreach (int view in images)
                {
                    w.WriteStartObject();
                    w.WriteNumber("bufferView", view);
                    w.WriteString("mimeType", "image/png");
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("textures");
                for (int i = 0; i < images.Count; i++)
                {
                    w.WriteStartObject();
                    w.WriteNumber("sampler", 0);
                    w.WriteNumber("source", i);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }

            if (animationAccessors.Count > 0)
            {
                w.WriteStartArray("animations");
                foreach (var (name, channels) in animationAccessors)
                {
                    w.WriteStartObject();
                    w.WriteString("name", name);
                    w.WriteStartArray("samplers");
                    foreach (var (input, output, _, _) in channels)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("input", input);
                        w.WriteNumber("output", output);
                        w.WriteString("interpolation", "LINEAR");
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteStartArray("channels");
                    for (int c = 0; c < channels.Count; c++)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("sampler", c);
                        w.WriteStartObject("target");
                        w.WriteNumber("node", channels[c].Node);
                        w.WriteString("path", channels[c].Path);
                        w.WriteEndObject();
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }

            w.WriteStartArray("accessors");
            foreach (var a in accessors) a(w);
            w.WriteEndArray();

            w.WriteStartArray("bufferViews");
            foreach (var (offset, length, target) in views)
            {
                w.WriteStartObject();
                w.WriteNumber("buffer", 0);
                w.WriteNumber("byteOffset", offset);
                w.WriteNumber("byteLength", length);
                if (target is { } tg) w.WriteNumber("target", tg);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("buffers");
            w.WriteStartObject();
            w.WriteNumber("byteLength", bin.Length);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }

        var jsonBytes = json.GetBuffer().AsSpan(0, (int)json.Length);
        int jsonLength = (jsonBytes.Length + 3) & ~3;
        var binBytes = bin.GetBuffer().AsSpan(0, (int)bin.Length);

        var glb = new byte[12 + 8 + jsonLength + 8 + binBytes.Length];
        var s = glb.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(s, GlbMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(s[4..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(s[8..], (uint)glb.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(s[12..], (uint)jsonLength);
        BinaryPrimitives.WriteUInt32LittleEndian(s[16..], JsonChunk);
        jsonBytes.CopyTo(s[20..]);
        s.Slice(20 + jsonBytes.Length, jsonLength - jsonBytes.Length).Fill((byte)' ');
        int binStart = 20 + jsonLength;
        BinaryPrimitives.WriteUInt32LittleEndian(s[binStart..], (uint)binBytes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(s[(binStart + 4)..], BinChunk);
        binBytes.CopyTo(s[(binStart + 8)..]);
        return glb;
    }

    private static IEnumerable<string> Extensions(GltfPbr pbr)
    {
        if (pbr.Specular is not null || pbr.SpecularColor is not null || pbr.SpecularPng is not null) yield return "KHR_materials_specular";
        if (pbr.SheenColor is not null) yield return "KHR_materials_sheen";
        if (pbr.Transmission is not null) yield return "KHR_materials_transmission";
        if (pbr.Ior is not null) yield return "KHR_materials_ior";
        if (pbr.DiffuseTransmission is not null || pbr.DiffuseTransmissionPng is not null) yield return "KHR_materials_diffuse_transmission";
        if (pbr.Clearcoat is not null) yield return "KHR_materials_clearcoat";
        if (pbr.Iridescence is not null) yield return "KHR_materials_iridescence";
        if (pbr.Anisotropy is not null) yield return "KHR_materials_anisotropy";
        if (pbr.EmissiveStrength is > 1) yield return "KHR_materials_emissive_strength";
    }

    private static void TextureRef(Utf8JsonWriter w, string name, int index, int texCoord = 0, float? scale = null, string scaleName = "scale")
    {
        w.WriteStartObject(name);
        w.WriteNumber("index", index);
        if (texCoord != 0) w.WriteNumber("texCoord", texCoord);
        if (scale is { } s) w.WriteNumber(scaleName, s);
        w.WriteEndObject();
    }

    private static void Triple(Utf8JsonWriter w, string name, Vector3 v)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(v.X); w.WriteNumberValue(v.Y); w.WriteNumberValue(v.Z);
        w.WriteEndArray();
    }

    private static void WriteMaterial(Utf8JsonWriter w, GltfMaterial m, (int? Base, int? Normal, int? MetallicRoughness, int? Specular, int? Emissive, int? Occlusion, int? Diffuse) t)
    {
        var pbr = m.Pbr;
        w.WriteStartObject();
        w.WriteString("name", m.Name);
        w.WriteStartObject("pbrMetallicRoughness");
        if (pbr?.BaseColorFactor is { } bf)
        {
            w.WriteStartArray("baseColorFactor");
            w.WriteNumberValue(bf.X); w.WriteNumberValue(bf.Y); w.WriteNumberValue(bf.Z); w.WriteNumberValue(bf.W);
            w.WriteEndArray();
        }
        if (t.Base is { } bi) TextureRef(w, "baseColorTexture", bi, pbr?.BaseColorTexCoord ?? 0);
        if (t.MetallicRoughness is { } mri) TextureRef(w, "metallicRoughnessTexture", mri);
        w.WriteNumber("metallicFactor", pbr?.Metallic ?? 0);
        w.WriteNumber("roughnessFactor", pbr?.Roughness ?? 1);
        w.WriteEndObject();
        if (t.Emissive is { } emi) TextureRef(w, "emissiveTexture", emi);
        if (pbr?.Emissive is not null || t.Emissive is not null)
        {
            var e = pbr?.Emissive ?? Vector3.One;
            if (pbr?.EmissiveStrength is { } es && es < 1) e *= es;
            Triple(w, "emissiveFactor", e);
        }
        if (t.Occlusion is { } oci) TextureRef(w, "occlusionTexture", oci, 0, pbr?.OcclusionStrength ?? 1, "strength");
        if (pbr is not null && Extensions(pbr).Any())
        {
            w.WriteStartObject("extensions");
            if (pbr.Specular is not null || pbr.SpecularColor is not null || t.Specular is not null)
            {
                w.WriteStartObject("KHR_materials_specular");
                if (pbr.Specular is { } sf) w.WriteNumber("specularFactor", sf);
                if (t.Specular is { } spi) TextureRef(w, "specularTexture", spi);
                if (pbr.SpecularColor is { } sc) Triple(w, "specularColorFactor", sc);
                w.WriteEndObject();
            }
            if (pbr.SheenColor is { } sh)
            {
                w.WriteStartObject("KHR_materials_sheen");
                Triple(w, "sheenColorFactor", sh);
                w.WriteNumber("sheenRoughnessFactor", pbr.SheenRoughness);
                w.WriteEndObject();
            }
            if (pbr.Transmission is { } tr)
            {
                w.WriteStartObject("KHR_materials_transmission");
                w.WriteNumber("transmissionFactor", tr);
                w.WriteEndObject();
            }
            if (pbr.Ior is { } ior)
            {
                w.WriteStartObject("KHR_materials_ior");
                w.WriteNumber("ior", ior);
                w.WriteEndObject();
            }
            if (pbr.DiffuseTransmission is not null || t.Diffuse is not null)
            {
                w.WriteStartObject("KHR_materials_diffuse_transmission");
                w.WriteNumber("diffuseTransmissionFactor", pbr.DiffuseTransmission ?? 1);
                if (t.Diffuse is { } dti) TextureRef(w, "diffuseTransmissionTexture", dti);
                Triple(w, "diffuseTransmissionColorFactor", pbr.DiffuseTransmissionColor ?? Vector3.One);
                if (t.Diffuse is { } dtc) TextureRef(w, "diffuseTransmissionColorTexture", dtc);
                w.WriteEndObject();
            }
            if (pbr.Clearcoat is { } cc)
            {
                w.WriteStartObject("KHR_materials_clearcoat");
                w.WriteNumber("clearcoatFactor", cc);
                w.WriteNumber("clearcoatRoughnessFactor", pbr.ClearcoatRoughness);
                w.WriteEndObject();
            }
            if (pbr.Iridescence is { } ir)
            {
                w.WriteStartObject("KHR_materials_iridescence");
                w.WriteNumber("iridescenceFactor", ir);
                w.WriteNumber("iridescenceIor", pbr.IridescenceIor);
                w.WriteNumber("iridescenceThicknessMaximum", pbr.IridescenceThickness);
                w.WriteEndObject();
            }
            if (pbr.Anisotropy is { } an)
            {
                w.WriteStartObject("KHR_materials_anisotropy");
                w.WriteNumber("anisotropyStrength", an);
                w.WriteEndObject();
            }
            if (pbr.EmissiveStrength is { } strength && strength > 1)
            {
                w.WriteStartObject("KHR_materials_emissive_strength");
                w.WriteNumber("emissiveStrength", strength);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        if (t.Normal is { } ni) TextureRef(w, "normalTexture", ni);
        if (m.Alpha != GltfAlpha.Opaque)
        {
            w.WriteString("alphaMode", m.Alpha == GltfAlpha.Mask ? "MASK" : "BLEND");
            if (m.Alpha == GltfAlpha.Mask) w.WriteNumber("alphaCutoff", 0.5);
        }
        if (m.Alpha != GltfAlpha.Opaque || pbr?.DoubleSided == true) w.WriteBoolean("doubleSided", true);
        if (pbr?.Extras is { Length: > 0 } extras)
        {
            w.WritePropertyName("extras");
            w.WriteRawValue(extras);
        }
        w.WriteEndObject();
    }

    private static Vector3 ToYUp(Vector3 v) => new(v.X, v.Z, -v.Y);

    private static readonly Matrix4x4 ZUpToYUp = new(1, 0, 0, 0, 0, 0, -1, 0, 0, 1, 0, 0, 0, 0, 0, 1);

    private static Matrix4x4 ToYUp(Matrix4x4 m) => Matrix4x4.Transpose(ZUpToYUp) * m * ZUpToYUp;

    private static float[] Elements(Matrix4x4 m) =>
        [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];

    private static Vector3[] YUp(Vector3[] values)
    {
        var result = new Vector3[values.Length];
        for (int i = 0; i < values.Length; i++)
            result[i] = ToYUp(values[i]);
        return result;
    }

    private static Vector3[] UnitNormals(Vector3[] normals)
    {
        var result = new Vector3[normals.Length];
        for (int i = 0; i < normals.Length; i++)
        {
            var n = Vector3.Normalize(ToYUp(normals[i]));
            result[i] = float.IsFinite(n.X) ? n : Vector3.UnitY;
        }
        return result;
    }

    private static (Vector3 Min, Vector3 Max) Bounds(Vector3[] values)
    {
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var v in values)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }
        return (min, max);
    }

    private static byte[] Floats<T>(T[] values) where T : unmanaged => Floats(MemoryMarshal.Cast<T, float>(values));

    private static byte[] Floats(ReadOnlySpan<float> values)
    {
        var bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), values[i]);
        return bytes;
    }

    private static readonly SearchValues<char> InvalidNameChars = SearchValues.Create(Path.GetInvalidFileNameChars());

    public static string SafeName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(InvalidNameChars.Contains(c) ? '_' : c);
        return sb.ToString();
    }
}
