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

public sealed unsafe class GpuMesh(GraphicsDevice device, RenderMesh source, ID3D12Resource vertices, ID3D12Resource indices, int vertexView) : IDisposable
{
    private readonly ID3D12Resource?[] _staging = new ID3D12Resource?[GraphicsDevice.FrameCount];
    private readonly nint[] _mapped = new nint[GraphicsDevice.FrameCount];

    public static long StagingBytes;

    public RenderMesh Source { get; } = source;
    public ID3D12Resource Vertices { get; } = vertices;
    public ID3D12Resource Indices { get; } = indices;
    public int VertexView { get; } = vertexView;
    public uint IndexCount { get; init; }
    public int Version { get; set; }
    public MeshPass Pass { get; init; }
    public DrawConstants Draw { get; init; }
    public Vector3 Center { get; init; }

    public void Rewrite(ID3D12GraphicsCommandList list, int slot, ReadOnlySpan<RenderVertex> data, ResourceStates state)
    {
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(data);
        if (bytes.Length == 0) return;
        ulong width = Vertices.Description.Width;
        if ((ulong)bytes.Length > width) return;
        if (_staging[slot] is null)
        {
            var buffer = device.CreateBuffer(width, HeapType.Upload, ResourceStates.GenericRead);
            buffer.Name = "RageForge mesh rewrite staging";
            void* mapped;
            buffer.Map(0, null, &mapped).CheckError();
            _staging[slot] = buffer;
            _mapped[slot] = (nint)mapped;
            Interlocked.Add(ref StagingBytes, (long)width);
        }
        bytes.CopyTo(new Span<byte>((void*)_mapped[slot], bytes.Length));
        list.CopyBufferRegion(Vertices, 0, _staging[slot]!, 0, (ulong)bytes.Length);
        list.ResourceBarrierTransition(Vertices, ResourceStates.CopyDest, state);
    }

    public void Dispose()
    {
        for (int i = 0; i < _staging.Length; i++)
        {
            if (_staging[i] is not { } s) continue;
            Interlocked.Add(ref StagingBytes, -(long)s.Description.Width);
            s.Dispose();
            _staging[i] = null;
        }
        device.Resources.Free(VertexView);
        Vertices.Dispose();
        Indices.Dispose();
    }
}
