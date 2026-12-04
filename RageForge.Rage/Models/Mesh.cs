/* RAGEFORGE - Mesh */

namespace RageForge.Rage.Models;

public sealed class Mesh
{
    private Mesh(IReadOnlyList<VertexStream> streams, uint[] indices, int material, IReadOnlyList<uint> bonePalette, int vertexCount)
    {
        Streams = streams;
        Indices = indices;
        Material = material;
        BonePalette = bonePalette;
        VertexCount = vertexCount;
    }

    public IReadOnlyList<VertexStream> Streams { get; }
    public uint[] Indices { get; }
    public int Material { get; }
    public IReadOnlyList<uint> BonePalette { get; }
    public int VertexCount { get; }

    public VertexStream? Stream(VertexSemantic semantic, int set = 0)
    {
        foreach (var s in Streams)
            if (s.Semantic == semantic && s.Set == set)
                return s;
        return null;
    }

    public static Mesh Create(IReadOnlyList<VertexStream> streams, uint[] indices, int material = -1, IReadOnlyList<uint>? bonePalette = null)
    {
        var position = streams.FirstOrDefault(s => s.Semantic == VertexSemantic.Position && s.Set == 0)
            ?? throw new InvalidDataException("a mesh needs a position stream.");
        int count = position.VertexCount;
        var seen = new HashSet<(VertexSemantic, int)>();
        foreach (var s in streams)
        {
            if (!seen.Add((s.Semantic, s.Set)))
                throw new InvalidDataException($"stream {s.Semantic}{s.Set} appears twice.");
            if (s.VertexCount != count)
                throw new InvalidDataException($"stream {s.Semantic}{s.Set} has {s.VertexCount} vertices, positions have {count}.");
        }
        if (indices.Length % 3 != 0)
            throw new InvalidDataException($"{indices.Length} indices do not form whole triangles.");
        foreach (uint index in indices)
            if (index >= count)
                throw new InvalidDataException($"index {index} out of {count} vertices.");
        return new Mesh(streams, indices, material, bonePalette ?? [], count);
    }
}
