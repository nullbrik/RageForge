/* RAGEFORGE - GPU Mesh */

using System.Numerics;
using Vortice.Direct3D12;

namespace RageForge.Render.D3D12;

public enum MeshPass
{
    Opaque,
    Cutout,
    Coverage,
    Strand,
    Decal,
    Blend,
}

public sealed class GpuMesh(GraphicsDevice device, RenderMesh source, ID3D12Resource vertices, ID3D12Resource indices, int vertexView) : IDisposable
{
    public RenderMesh Source { get; } = source;
    public ID3D12Resource Vertices { get; } = vertices;
    public ID3D12Resource Indices { get; } = indices;
    public int VertexView { get; } = vertexView;
    public uint IndexCount { get; init; }
    public int Version { get; set; }
    public MeshPass Pass { get; init; }
    public DrawConstants Draw { get; init; }
    public Vector3 Center { get; init; }

    public void Dispose()
    {
        device.Resources.Free(VertexView);
        Vertices.Dispose();
        Indices.Dispose();
    }
}
