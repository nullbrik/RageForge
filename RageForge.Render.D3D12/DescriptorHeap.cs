/* RAGEFORGE - Descriptor Heap */

using Vortice.Direct3D12;

namespace RageForge.Render.D3D12;

public sealed class DescriptorHeap : IDisposable
{
    private readonly Stack<int> _free = new();
    private readonly CpuDescriptorHandle _cpuStart;
    private readonly GpuDescriptorHandle _gpuStart;
    private int _next;

    public DescriptorHeap(ID3D12Device device, DescriptorHeapType type, int capacity, bool shaderVisible)
    {
        Capacity = capacity;
        Heap = device.CreateDescriptorHeap(new DescriptorHeapDescription(type, (uint)capacity, shaderVisible ? DescriptorHeapFlags.ShaderVisible : DescriptorHeapFlags.None));
        Increment = device.GetDescriptorHandleIncrementSize(type);
        _cpuStart = Heap.GetCPUDescriptorHandleForHeapStart();
        if (shaderVisible) _gpuStart = Heap.GetGPUDescriptorHandleForHeapStart();
    }

    public ID3D12DescriptorHeap Heap { get; }
    public uint Increment { get; }
    public int Capacity { get; }

    public int Allocate()
    {
        lock (_free)
        {
            if (_free.Count > 0) return _free.Pop();
            if (_next >= Capacity) throw new InvalidOperationException("Descriptor heap is full.");
            return _next++;
        }
    }

    public void Free(int index)
    {
        if (index < 0) return;
        lock (_free)
            _free.Push(index);
    }

    public CpuDescriptorHandle Cpu(int index) => new(_cpuStart, index, Increment);

    public GpuDescriptorHandle Gpu(int index) => new(_gpuStart, index, Increment);

    public void Dispose() => Heap.Dispose();
}

public sealed class DescriptorLease(DescriptorHeap heap, int index) : IDisposable
{
    public int Index { get; } = index;

    private int _freed;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _freed, 1) == 0) heap.Free(Index);
    }
}
