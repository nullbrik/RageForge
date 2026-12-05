/* RAGEFORGE - Texture Heap */

using Vortice.Direct3D12;

namespace RageForge.Render.D3D12;

public sealed class TextureHeap(ID3D12Device device) : IDisposable
{
    public const ulong HeapSize = 64UL << 20;
    private const ulong SmallAlignment = 4096;
    private const ulong LargeAlignment = 65536;
    private const int SmallTileLimit = 16;

    private readonly Lock _gate = new();
    private readonly List<Block?> _blocks = [];

    private sealed class Block(ID3D12Heap heap)
    {
        public ID3D12Heap Heap { get; } = heap;
        public FreeList Space { get; } = new(HeapSize);
    }

    private sealed class Placement(TextureHeap owner, int block, ID3D12Heap heap, ulong offset, ulong size) : IDisposable
    {
        private bool _freed;

        public void Dispose()
        {
            if (_freed) return;
            _freed = true;
            owner.Release(block, heap, offset, size);
        }
    }

    public long ReservedBytes
    {
        get
        {
            lock (_gate) return _blocks.Count(b => b is not null) * (long)HeapSize;
        }
    }

    public ID3D12Resource? TryCreate(ResourceDescription desc, int elementBytes, bool blockCompressed, ResourceStates state, out IDisposable? placement)
    {
        placement = null;
        if (desc.Flags != ResourceFlags.None || desc.SampleDescription.Count > 1) return null;
        ResourceAllocationInfo info = default;
        bool small = false;
        if (desc.Dimension == ResourceDimension.Texture2D && desc.DepthOrArraySize == 1 && FitsSmall((uint)desc.Width, desc.Height, elementBytes, blockCompressed))
        {
            desc.Alignment = SmallAlignment;
            info = device.GetResourceAllocationInfo(0, desc);
            small = info.Alignment == SmallAlignment;
        }
        if (!small)
        {
            desc.Alignment = 0;
            info = device.GetResourceAllocationInfo(0, desc);
            if (info.Alignment > LargeAlignment) return null;
        }
        if (info.SizeInBytes == 0 || info.SizeInBytes > HeapSize) return null;
        lock (_gate)
        {
            if (!TryPlace(info.SizeInBytes, info.Alignment, out int index, out ulong offset)) return null;
            var heap = _blocks[index]!.Heap;
            if (device.CreatePlacedResource(heap, offset, desc, state, out ID3D12Resource? resource).Failure || resource is null)
            {
                ReleaseLocked(index, heap, offset, info.SizeInBytes);
                return null;
            }
            placement = new Placement(this, index, heap, offset, info.SizeInBytes);
            return resource;
        }
    }

    private static bool FitsSmall(uint width, uint height, int elementBytes, bool blockCompressed)
    {
        if (elementBytes <= 0) return false;
        uint w = blockCompressed ? (width + 3) / 4 : width;
        uint h = blockCompressed ? (height + 3) / 4 : height;
        uint tileW = 64, tileH = 64;
        for (int b = elementBytes; b > 1; b >>= 1)
        {
            if (tileH >= tileW) tileH >>= 1;
            else tileW >>= 1;
        }
        return (w + tileW - 1) / tileW * ((h + tileH - 1) / tileH) <= SmallTileLimit;
    }

    private bool TryPlace(ulong size, ulong alignment, out int index, out ulong offset)
    {
        for (index = 0; index < _blocks.Count; index++)
            if (_blocks[index] is { } block && block.Space.TryPlace(size, alignment, out offset)) return true;
        var heap = device.CreateHeap<ID3D12Heap>(new HeapDescription(HeapSize, new HeapProperties(HeapType.Default), LargeAlignment, HeapFlags.AllowOnlyNonRenderTargetDepthStencilTextures | HeapFlags.CreateNotZeroed));
        heap.Name = "RageForge texture heap";
        var created = new Block(heap);
        index = _blocks.IndexOf(null);
        if (index < 0)
        {
            index = _blocks.Count;
            _blocks.Add(created);
        }
        else _blocks[index] = created;
        return created.Space.TryPlace(size, alignment, out offset);
    }

    private void Release(int index, ID3D12Heap heap, ulong offset, ulong size)
    {
        lock (_gate) ReleaseLocked(index, heap, offset, size);
    }

    private void ReleaseLocked(int index, ID3D12Heap heap, ulong offset, ulong size)
    {
        if (index >= _blocks.Count || _blocks[index] is not { } block || !ReferenceEquals(block.Heap, heap)) return;
        block.Space.Release(offset, size);
        if (block.Space.Used > 0 || _blocks.Count(b => b is not null) <= 1) return;
        _blocks[index] = null;
        block.Heap.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var block in _blocks) block?.Heap.Dispose();
            _blocks.Clear();
        }
    }
}
