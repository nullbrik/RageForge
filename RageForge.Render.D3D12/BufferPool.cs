/* RAGEFORGE - Buffer Pool */

using System.Runtime.InteropServices;
using Vortice.Direct3D12;

namespace RageForge.Render.D3D12;

public sealed class BufferRange : IDisposable
{
    private readonly BufferPool _pool;
    private bool _freed;

    internal BufferRange(BufferPool pool, int page, ID3D12Resource resource, ulong offset, ulong size)
    {
        _pool = pool;
        Page = page;
        Resource = resource;
        Offset = offset;
        Size = size;
    }

    internal int Page { get; }
    public ID3D12Resource Resource { get; }
    public ulong Offset { get; }
    public ulong Size { get; }
    public ulong Address => Resource.GPUVirtualAddress + Offset;

    public void Dispose()
    {
        if (_freed) return;
        _freed = true;
        _pool.Free(this);
    }
}

public sealed unsafe class BufferPool : IDisposable
{
    public const ulong PageSize = 64UL << 20;
    public const ResourceStates ReadState = ResourceStates.NonPixelShaderResource | ResourceStates.PixelShaderResource | ResourceStates.IndexBuffer;

    private readonly GraphicsDevice _device;
    private readonly Uploader _uploader;
    private readonly object _gate = new();
    private readonly List<Page?> _pages = [];

    private sealed class Page(ID3D12Resource resource, ulong size)
    {
        public ID3D12Resource Resource { get; } = resource;
        public FreeList Space { get; } = new(size);
    }

    public BufferPool(GraphicsDevice device, Uploader uploader)
    {
        _device = device;
        _uploader = uploader;
    }

    public long ReservedBytes
    {
        get
        {
            lock (_gate)
            {
                long total = 0;
                foreach (var p in _pages) if (p is not null) total += (long)p.Space.Size;
                return total;
            }
        }
    }

    public BufferRange Upload<T>(ID3D12GraphicsCommandList list, ReadOnlySpan<T> data, ulong alignment) where T : unmanaged
    {
        var bytes = MemoryMarshal.AsBytes(data);
        var range = Allocate((ulong)Math.Max(16, bytes.Length), Math.Max(4UL, alignment));
        bool fresh = TakeFresh(range.Resource);
        if (bytes.Length > 0 || fresh)
        {
            list.ResourceBarrierTransition(range.Resource, fresh ? ResourceStates.Common : ReadState, ResourceStates.CopyDest);
            if (bytes.Length > 0) _uploader.Copy(list, range.Resource, range.Offset, bytes);
            list.ResourceBarrierTransition(range.Resource, ResourceStates.CopyDest, ReadState);
        }
        return range;
    }

    public BufferRange Allocate(ulong size, ulong alignment)
    {
        lock (_gate)
        {
            for (int i = 0; i < _pages.Count; i++)
                if (_pages[i] is { } page && page.Space.TryPlace(size, alignment, out ulong offset))
                    return new BufferRange(this, i, page.Resource, offset, size);
            ulong pageSize = Math.Max(PageSize, (size + alignment + 0xffff) & ~0xffffUL);
            var resource = _device.CreateBuffer(pageSize, HeapType.Default, ResourceStates.Common);
            resource.Name = "RageForge world buffer page";
            var created = new Page(resource, pageSize);
            int index = _pages.IndexOf(null);
            if (index < 0)
            {
                index = _pages.Count;
                _pages.Add(created);
            }
            else _pages[index] = created;
            _fresh.Add(resource);
            created.Space.TryPlace(size, alignment, out ulong first);
            return new BufferRange(this, index, resource, first, size);
        }
    }

    private readonly HashSet<ID3D12Resource> _fresh = [];

    private bool TakeFresh(ID3D12Resource resource)
    {
        lock (_gate) return _fresh.Remove(resource);
    }

    internal void Free(BufferRange range)
    {
        lock (_gate)
        {
            if (range.Page >= _pages.Count || _pages[range.Page] is not { } page || !ReferenceEquals(page.Resource, range.Resource)) return;
            page.Space.Release(range.Offset, range.Size);
            if (page.Space.Used == 0 && page.Space.Size > PageSize)
            {
                _pages[range.Page] = null;
                _fresh.Remove(page.Resource);
                page.Resource.Dispose();
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var page in _pages) page?.Resource.Dispose();
            _pages.Clear();
        }
    }
}
