/* RAGEFORGE - RDR2 Drawable */

using System.Buffers.Binary;
using System.Numerics;

namespace RageForge.Rdr2.Resources;

public enum Rdr2Lod
{
    High,
    Medium,
    Low,
    VeryLow,
}

public sealed class Rdr2Mesh
{
    public required Vector3[] Positions { get; init; }
    public Vector3[]? Normals { get; init; }
    public Vector4[]? Tangents { get; init; }
    public Vector2[]? Uv0 { get; init; }
    public Vector2[]? Uv1 { get; init; }
    public Vector2[]? Uv2 { get; init; }
    public byte[]? Colours { get; init; }
    public byte[]? BlendIndices { get; init; }
    public byte[]? BlendWeights { get; init; }
    public required uint[] Indices { get; init; }
    public int ShaderIndex { get; init; }
    public Rdr2Lod Lod { get; init; }
    public uint TessellationFlags { get; init; }
    public int Model { get; init; }
    public bool Skinned { get; init; }
    public byte RenderMask { get; init; }
    public required Rdr2VertexFormat Format { get; init; }

    public bool IsLodWater => TessellationFlags == 64;
}

public sealed class Rdr2Drawable
{
    public const int BaseSize = 0xB0;
    public const int ModelSize = 0x40;
    public const int GeometrySize = 0x40;

    public required string Name { get; init; }
    public required IReadOnlyList<Rdr2Shader> Shaders { get; init; }
    public required IReadOnlyList<Rdr2Texture> EmbeddedTextures { get; init; }
    public required IReadOnlyList<Rdr2Mesh> Meshes { get; init; }
    public Vector3 BoundsMin { get; init; }
    public Vector3 BoundsMax { get; init; }
    public float[] LodDistances { get; init; } = [];
    public bool HasSkeleton { get; init; }

    public Rdr2Shader? ShaderOf(Rdr2Mesh mesh) => mesh.ShaderIndex >= 0 && mesh.ShaderIndex < Shaders.Count ? Shaders[mesh.ShaderIndex] : null;

    public IEnumerable<Rdr2Mesh> MeshesAt(Rdr2Lod lod) => Meshes.Where(m => m.Lod == lod);

    public Rdr2Lod BestLod => Meshes.Count == 0 ? Rdr2Lod.High : Meshes.Min(m => m.Lod);

    public static Rdr2Drawable Read(Rsc8Resource r, ulong pointer, string? fallbackName = null, bool allLods = false)
    {
        var d = r.Span(pointer, BaseSize);
        ulong shaderGroup = U64(d, 0x10);
        ulong skeleton = U64(d, 0x18);
        string name = r.String(U64(d, 0xA8)) is { Length: > 0 } n ? n : fallbackName ?? "drawable";

        var shaders = new List<Rdr2Shader>();
        var embedded = new List<Rdr2Texture>();
        if (r.IsValid(shaderGroup))
        {
            ulong txd = r.U64(shaderGroup + 0x08);
            if (r.IsValid(txd))
                embedded.AddRange(Rdr2TextureDictionary.Read(r, txd));
            foreach (var p in Rsc8Arrays.Pointers(r, shaderGroup + 0x10))
                if (r.IsValid(p))
                    shaders.Add(Rdr2Shader.Read(r, p));
        }

        var meshes = new List<Rdr2Mesh>();
        int modelIndex = 0;
        for (int lod = 0; lod < 4; lod++)
        {
            ulong lodPtr = U64(d, 0x50 + lod * 8);
            if (!r.IsValid(lodPtr))
                continue;
            if (!allLods && meshes.Count > 0)
                break;
            foreach (var model in Rsc8Arrays.Pointers(r, lodPtr))
            {
                if (r.IsValid(model))
                    ReadModel(r, model, (Rdr2Lod)lod, modelIndex, meshes);
                modelIndex++;
            }
        }

        return new Rdr2Drawable
        {
            Name = name,
            Shaders = shaders,
            EmbeddedTextures = embedded,
            Meshes = meshes,
            BoundsMin = new Vector3(F32(d, 0x30), F32(d, 0x34), F32(d, 0x38)),
            BoundsMax = new Vector3(F32(d, 0x40), F32(d, 0x44), F32(d, 0x48)),
            LodDistances = [F32(d, 0x70), F32(d, 0x74), F32(d, 0x78), F32(d, 0x7C)],
            HasSkeleton = r.IsValid(skeleton),
        };
    }

    private static void ReadModel(Rsc8Resource r, ulong model, Rdr2Lod lod, int index, List<Rdr2Mesh> meshes)
    {
        var m = r.Span(model, ModelSize);
        var geometries = Rsc8Arrays.Pointers(r, model + 0x08);
        ulong mappings = U64(m, 0x20);
        bool skinned = m[0x31] != 0;
        byte mask = m[0x34];
        int mappingCount = BinaryPrimitives.ReadUInt16LittleEndian(m[0x36..]);
        var shaderIds = new ushort[geometries.Count];
        if (r.IsValid(mappings))
        {
            var span = r.SpanUpTo(mappings, Math.Min(mappingCount, geometries.Count) * 2);
            for (int i = 0; i < span.Length / 2; i++)
                shaderIds[i] = BinaryPrimitives.ReadUInt16LittleEndian(span[(i * 2)..]);
        }
        for (int g = 0; g < geometries.Count; g++)
        {
            if (!r.IsValid(geometries[g]))
                continue;
            var mesh = ReadGeometry(r, geometries[g], shaderIds[g], lod, index, skinned, mask);
            if (mesh is not null)
                meshes.Add(mesh);
        }
    }

    public static Rdr2Mesh? ReadGeometry(Rsc8Resource r, ulong geometry, int shader, Rdr2Lod lod, int model, bool skinned, byte mask)
    {
        var g = r.Span(geometry, GeometrySize);
        ulong vb = U64(g, 0x08);
        ulong ib = U64(g, 0x10);
        uint tessellation = BinaryPrimitives.ReadUInt32LittleEndian(g[0x30..]);
        if (!r.IsValid(vb) || !r.IsValid(ib))
            return null;

        var v = r.Span(vb, 0x40);
        int vertexCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(v[0x08..]);
        ulong vertexData = U64(v, 0x18);
        ulong formatPtr = U64(v, 0x38);
        var i = r.Span(ib, 0x40);
        int indexCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(i[0x08..]);
        int indexSize = BinaryPrimitives.ReadUInt16LittleEndian(i[0x0C..]);
        ulong indexData = U64(i, 0x18);
        if (!r.IsValid(vertexData) || !r.IsValid(formatPtr) || !r.IsValid(indexData) || vertexCount == 0)
            return null;

        var format = Rdr2VertexFormat.Parse(r.Span(formatPtr, Rdr2VertexFormat.Size));
        var streams = new Rdr2VertexStreams(r, vertexData, format, vertexCount);
        if (!streams.Has(Rdr2VertexSlot.Position))
            return null;

        if (vertexCount < 0 || indexCount < 0)
            throw new InvalidDataException($"geometry claims {vertexCount} vertices and {indexCount} indices.");
        var raw = r.Span(indexData, ByteLength(indexCount, indexSize == 4 ? 4 : 2));
        var indices = new uint[indexCount];
        for (int k = 0; k < indexCount; k++)
            indices[k] = indexSize == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(raw[(k * 4)..]) : BinaryPrimitives.ReadUInt16LittleEndian(raw[(k * 2)..]);

        int colour = format.FirstPresent(Rdr2VertexSlot.Colour, 4);
        return new Rdr2Mesh
        {
            Positions = streams.Vector3(Rdr2VertexSlot.Position)!,
            Normals = streams.Vector3(Rdr2VertexSlot.Normal),
            Tangents = streams.Vector4(Rdr2VertexSlot.Tangent),
            Uv0 = streams.Vector2(Rdr2VertexSlot.TexCoord),
            Uv1 = streams.Vector2(Rdr2VertexSlot.TexCoord + 1),
            Uv2 = streams.Vector2(Rdr2VertexSlot.TexCoord + 2),
            Colours = colour >= 0 ? streams.Bytes4(colour) : null,
            BlendIndices = streams.Bytes4(Rdr2VertexSlot.BlendIndices),
            BlendWeights = streams.Bytes4(Rdr2VertexSlot.BlendWeight),
            Indices = indices,
            ShaderIndex = shader,
            Lod = lod,
            TessellationFlags = tessellation,
            Model = model,
            Skinned = skinned,
            RenderMask = mask,
            Format = format,
        };
    }

    internal static int ByteLength(int count, int size)
    {
        long bytes = (long)count * size;
        return bytes <= Array.MaxLength ? (int)bytes : throw new InvalidDataException($"{count} elements of {size} bytes is out of range.");
    }

    private static ulong U64(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt64LittleEndian(b[o..]);

    private static float F32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadSingleLittleEndian(b[o..]);
}

public sealed class Rdr2VertexStreams(Rsc8Resource r, ulong data, Rdr2VertexFormat format, int count)
{
    public bool Has(int slot) => format.Has(slot) && Rdr2VertexFormat.ElementSize(format.Types[slot]) > 0;

    private ReadOnlySpan<byte> Stream(int slot, out int size)
    {
        size = Rdr2VertexFormat.ElementSize(format.Types[slot]);
        return r.Span(data + format.Offsets[slot], Rdr2Drawable.ByteLength(count, size));
    }

    public Vector4[]? Vector4(int slot)
    {
        if (!Has(slot)) return null;
        var s = Stream(slot, out int size);
        var type = format.Types[slot];
        var result = new Vector4[count];
        for (int i = 0; i < count; i++)
            result[i] = Rdr2VertexFormat.Decode(type, s.Slice(i * size, size));
        return result;
    }

    public Vector3[]? Vector3(int slot) =>
        Vector4(slot) is { } v ? Array.ConvertAll(v, e => new System.Numerics.Vector3(e.X, e.Y, e.Z)) : null;

    public Vector2[]? Vector2(int slot) =>
        Vector4(slot) is { } v ? Array.ConvertAll(v, e => new System.Numerics.Vector2(e.X, e.Y)) : null;

    public byte[]? Bytes4(int slot)
    {
        if (!Has(slot)) return null;
        var type = format.Types[slot];
        if (type is Rdr2VertexType.Rgba8Unorm or Rdr2VertexType.Rgba8Uint)
            return Stream(slot, out _).ToArray();
        var v = Vector4(slot)!;
        var bytes = new byte[count * 4];
        for (int i = 0; i < count; i++)
        {
            bytes[i * 4] = (byte)Math.Clamp(v[i].X * 255f + 0.5f, 0, 255);
            bytes[i * 4 + 1] = (byte)Math.Clamp(v[i].Y * 255f + 0.5f, 0, 255);
            bytes[i * 4 + 2] = (byte)Math.Clamp(v[i].Z * 255f + 0.5f, 0, 255);
            bytes[i * 4 + 3] = (byte)Math.Clamp(v[i].W * 255f + 0.5f, 0, 255);
        }
        return bytes;
    }
}
