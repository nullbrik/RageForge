/* RAGEFORGE - Upload Ring */

using System.Runtime.CompilerServices;
using Vortice.Direct3D12;

namespace RageForge.Render.D3D12;

public readonly unsafe struct UploadAllocation(ID3D12Resource resource, ulong offset, byte* cpu, ulong gpu)
{
    public ID3D12Resource Resource { get; } = resource;
    public ulong Offset { get; } = offset;
    public byte* Cpu { get; } = cpu;
    public ulong Gpu { get; } = gpu;

    public void Write<T>(in T value) where T : unmanaged => Unsafe.Write(Cpu, value);

    public void Write<T>(ReadOnlySpan<T> values) where T : unmanaged =>
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(values).CopyTo(new Span<byte>(Cpu, values.Length * sizeof(T)));
}

public sealed unsafe class UploadRing : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly Queue<(ulong Fence, ulong Head)> _frames = new();
    private readonly byte* _cpu;
    private readonly ulong _gpu;
    private ulong _head;
    private ulong _tail;

    public UploadRing(GraphicsDevice device, ulong size)
    {
        _device = device;
        Size = size;
        Buffer = device.CreateBuffer(size, HeapType.Upload, ResourceStates.GenericRead);
        Buffer.Name = "RageForge upload ring";
        void* mapped;
        Buffer.Map(0, null, &mapped).CheckError();
        _cpu = (byte*)mapped;
        _gpu = Buffer.GPUVirtualAddress;
    }

    public ID3D12Resource Buffer { get; }
    public ulong Size { get; }

    public bool TryAllocate(ulong size, ulong alignment, out UploadAllocation allocation)
    {
        allocation = default;
        if (size > Size) return false;
        while (true)
        {
            ulong start = (_head + alignment - 1) / alignment * alignment;
            if (start % Size + size > Size) start = (start / Size + 1) * Size;
            if (start + size - _tail <= Size)
            {
                _head = start + size;
                ulong offset = start % Size;
                allocation = new UploadAllocation(Buffer, offset, _cpu + offset, _gpu + offset);
                return true;
            }
            if (_frames.Count == 0) return false;
            var (fence, head) = _frames.Dequeue();
            _device.WaitGraphics(fence);
            _tail = head;
        }
    }

    public UploadAllocation Allocate(ulong size, ulong alignment = 256)
    {
        if (TryAllocate(size, alignment, out var allocation)) return allocation;
        var buffer = _device.CreateBuffer(Math.Max(size, 256), HeapType.Upload, ResourceStates.GenericRead);
        void* mapped;
        buffer.Map(0, null, &mapped).CheckError();
        _device.Retire(buffer);
        return new UploadAllocation(buffer, 0, (byte*)mapped, buffer.GPUVirtualAddress);
    }

    public ulong Constants<T>(in T value) where T : unmanaged
    {
        var a = Allocate((ulong)((sizeof(T) + 255) & ~255));
        a.Write(value);
        return a.Gpu;
    }

    public void EndFrame(ulong fence) => _frames.Enqueue((fence, _head));

    public void Reclaim(ulong completed)
    {
        while (_frames.Count > 0 && _frames.Peek().Fence <= completed)
            _tail = _frames.Dequeue().Head;
    }

    public void Dispose()
    {
        Buffer.Unmap(0);
        Buffer.Dispose();
    }
}
