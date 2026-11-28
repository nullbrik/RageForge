/* RAGEFORGE - glTF Writer */

using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace RageForge.Gta5.Writers;

public enum GltfAlpha
{
    Opaque,
    Mask,
    Blend,
}

public sealed record GltfMaterial(string Name, byte[]? BaseColorPng, byte[]? NormalPng, GltfAlpha Alpha);

public sealed record GltfMesh(string Name, Vector3[] Positions, Vector3[]? Normals, Vector2[]? Uv, uint[] Indices, int Material);

public static class GltfWriter
{
    private const uint GlbMagic = 0x46546C67;
    private const uint JsonChunk = 0x4E4F534A;
    private const uint BinChunk = 0x004E4942;
    private const int FloatType = 5126;
    private const int UIntType = 5125;
    private const int ArrayBuffer = 34962;
    private const int ElementArrayBuffer = 34963;

    public static byte[] WriteGlb(IReadOnlyList<GltfMesh> meshes, IReadOnlyList<GltfMaterial> materials, string generator = "RageForge")
    {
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
        var materialTextures = new List<(int? Base, int? Normal)>();
        foreach (var m in materials)
        {
            int? b = m.BaseColorPng is { } png ? AddImage(png) : null;
            int? n = m.NormalPng is { } npng ? AddImage(npng) : null;
            materialTextures.Add((b, n));
        }

        int AddImage(byte[] png)
        {
            images.Add(View(png, null));
            return images.Count - 1;
        }

        var primitives = new List<(string Name, int Position, int? Normal, int? Uv, int Indices, int Material)>();
        foreach (var mesh in meshes)
        {
            var positions = mesh.Positions.Select(ToYUp).ToArray();
            var min = positions.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
            var max = positions.Aggregate(new Vector3(float.MinValue), Vector3.Max);
            int pos = Accessor(View(Floats(positions.SelectMany(p => new[] { p.X, p.Y, p.Z })), ArrayBuffer), FloatType, positions.Length, "VEC3", min, max);
            int? nrm = mesh.Normals is { } normals && normals.Length == positions.Length
                ? Accessor(View(Floats(normals.Select(n => Vector3.Normalize(ToYUp(n))).Select(n => float.IsFinite(n.X) ? n : Vector3.UnitY).SelectMany(n => new[] { n.X, n.Y, n.Z })), ArrayBuffer), FloatType, normals.Length, "VEC3")
                : null;
            int? uv = mesh.Uv is { } uvs && uvs.Length == positions.Length
                ? Accessor(View(Floats(uvs.SelectMany(t => new[] { t.X, t.Y })), ArrayBuffer), FloatType, uvs.Length, "VEC2")
                : null;
            var indexBytes = new byte[mesh.Indices.Length * 4];
            for (int i = 0; i < mesh.Indices.Length; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(indexBytes.AsSpan(i * 4), mesh.Indices[i]);
            int idx = Accessor(View(indexBytes, ElementArrayBuffer), UIntType, mesh.Indices.Length, "SCALAR");
            primitives.Add((mesh.Name, pos, nrm, uv, idx, mesh.Material));
        }

        while (bin.Length % 4 != 0) bin.WriteByte(0);

        var json = new MemoryStream();
        using (var w = new Utf8JsonWriter(json))
        {
            w.WriteStartObject();
            w.WriteStartObject("asset");
            w.WriteString("version", "2.0");
            w.WriteString("generator", generator);
            w.WriteEndObject();
            w.WriteNumber("scene", 0);
            w.WriteStartArray("scenes");
            w.WriteStartObject();
            w.WriteStartArray("nodes");
            for (int i = 0; i < primitives.Count; i++) w.WriteNumberValue(i);
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();

            w.WriteStartArray("nodes");
            for (int i = 0; i < primitives.Count; i++)
            {
                w.WriteStartObject();
                w.WriteString("name", primitives[i].Name);
                w.WriteNumber("mesh", i);
                w.WriteEndObject();
            }
            w.WriteEndArray();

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
                w.WriteEndObject();
                w.WriteNumber("indices", p.Indices);
                if (p.Material >= 0 && p.Material < materials.Count) w.WriteNumber("material", p.Material);
                w.WriteNumber("mode", 4);
                w.WriteEndObject();
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("materials");
            for (int i = 0; i < materials.Count; i++)
            {
                var m = materials[i];
                var (b, n) = materialTextures[i];
                w.WriteStartObject();
                w.WriteString("name", m.Name);
                w.WriteStartObject("pbrMetallicRoughness");
                if (b is { } bi)
                {
                    w.WriteStartObject("baseColorTexture");
                    w.WriteNumber("index", bi);
                    w.WriteEndObject();
                }
                w.WriteNumber("metallicFactor", 0);
                w.WriteNumber("roughnessFactor", 1);
                w.WriteEndObject();
                if (n is { } ni)
                {
                    w.WriteStartObject("normalTexture");
                    w.WriteNumber("index", ni);
                    w.WriteEndObject();
                }
                if (m.Alpha != GltfAlpha.Opaque)
                {
                    w.WriteString("alphaMode", m.Alpha == GltfAlpha.Mask ? "MASK" : "BLEND");
                    if (m.Alpha == GltfAlpha.Mask) w.WriteNumber("alphaCutoff", 0.5);
                    w.WriteBoolean("doubleSided", true);
                }
                w.WriteEndObject();
            }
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

        var jsonBytes = json.ToArray().ToList();
        while (jsonBytes.Count % 4 != 0) jsonBytes.Add((byte)' ');
        var binBytes = bin.ToArray();

        var glb = new byte[12 + 8 + jsonBytes.Count + 8 + binBytes.Length];
        var s = glb.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(s, GlbMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(s[4..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(s[8..], (uint)glb.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(s[12..], (uint)jsonBytes.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(s[16..], JsonChunk);
        jsonBytes.ToArray().CopyTo(glb, 20);
        int binStart = 20 + jsonBytes.Count;
        BinaryPrimitives.WriteUInt32LittleEndian(s[binStart..], (uint)binBytes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(s[(binStart + 4)..], BinChunk);
        binBytes.CopyTo(glb, binStart + 8);
        return glb;
    }

    private static Vector3 ToYUp(Vector3 v) => new(v.X, v.Z, -v.Y);

    private static byte[] Floats(IEnumerable<float> values)
    {
        var list = values.ToArray();
        var bytes = new byte[list.Length * 4];
        for (int i = 0; i < list.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), list[i]);
        return bytes;
    }

    public static string SafeName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(Path.GetInvalidFileNameChars().Contains(c) ? '_' : c);
        return sb.ToString();
    }
}
