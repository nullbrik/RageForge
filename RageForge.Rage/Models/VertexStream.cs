/* RAGEFORGE - Vertex Stream */

using System.Numerics;
using System.Runtime.InteropServices;

namespace RageForge.Rage.Models;

public enum VertexSemantic : byte
{
    Position,
    Normal,
    Tangent,
    Binormal,
    BlendWeights,
    BlendIndices,
    Colour,
    TexCoord,
    Region,
}

public enum VertexComponent : byte
{
    Float32,
    UNorm8,
    UInt8,
    UInt16,
}

public sealed class VertexStream
{
    private readonly byte[] _data;

    public VertexStream(VertexSemantic semantic, int set, VertexComponent component, int components, byte[] data)
    {
        if (set < 0)
            throw new ArgumentOutOfRangeException(nameof(set), "stream set cannot be negative.");
        if (components is < 1 or > 4)
            throw new ArgumentOutOfRangeException(nameof(components), "a vertex stream has 1 to 4 components.");
        int stride = SizeOf(component) * components;
        if (data.Length % stride != 0)
            throw new InvalidDataException($"{semantic}{set}: {data.Length} bytes is not a multiple of the {stride}-byte element.");
        Semantic = semantic;
        Set = set;
        Component = component;
        Components = components;
        _data = data;
        VertexCount = data.Length / stride;
    }

    public VertexSemantic Semantic { get; }
    public int Set { get; }
    public VertexComponent Component { get; }
    public int Components { get; }
    public int VertexCount { get; }
    public ReadOnlySpan<byte> Data => _data;

    public ReadOnlySpan<float> Floats => Component == VertexComponent.Float32
        ? MemoryMarshal.Cast<byte, float>(_data)
        : throw new InvalidOperationException($"{Semantic}{Set} holds {Component}, not floats.");

    public ReadOnlySpan<ushort> UInt16s => Component == VertexComponent.UInt16
        ? MemoryMarshal.Cast<byte, ushort>(_data)
        : throw new InvalidOperationException($"{Semantic}{Set} holds {Component}, not 16-bit integers.");

    public static int SizeOf(VertexComponent component) => component switch
    {
        VertexComponent.Float32 => 4,
        VertexComponent.UInt16 => 2,
        _ => 1,
    };

    public static VertexStream Of(VertexSemantic semantic, int set, ReadOnlySpan<Vector2> values) =>
        new(semantic, set, VertexComponent.Float32, 2, MemoryMarshal.AsBytes(values).ToArray());

    public static VertexStream Of(VertexSemantic semantic, int set, ReadOnlySpan<Vector3> values) =>
        new(semantic, set, VertexComponent.Float32, 3, MemoryMarshal.AsBytes(values).ToArray());

    public static VertexStream Of(VertexSemantic semantic, int set, ReadOnlySpan<Vector4> values) =>
        new(semantic, set, VertexComponent.Float32, 4, MemoryMarshal.AsBytes(values).ToArray());

    public static VertexStream Of(VertexSemantic semantic, int set, int components, ReadOnlySpan<ushort> values) =>
        new(semantic, set, VertexComponent.UInt16, components, MemoryMarshal.AsBytes(values).ToArray());

    public static VertexStream Of(VertexSemantic semantic, int set, VertexComponent component, int components, ReadOnlySpan<byte> values) =>
        new(semantic, set, component, components, values.ToArray());
}
