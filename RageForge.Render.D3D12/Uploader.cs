/* RAGEFORGE - Resource Uploader */

using System.Runtime.InteropServices;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace RageForge.Render.D3D12;

public sealed unsafe class Uploader(GraphicsDevice device, UploadRing ring, ID3D12PipelineState mips)
{
    private const ResourceStates ShaderRead = ResourceStates.PixelShaderResource | ResourceStates.NonPixelShaderResource;

    public long UploadedBytes { get; private set; }

    public long DedicatedBytes { get; set; }

    private UploadAllocation Stage(ulong size, ulong alignment)
    {
        if (size <= ring.Size / 8 && ring.TryAllocate(size, alignment, out var allocation)) return allocation;
        var buffer = device.CreateBuffer(size, HeapType.Upload, ResourceStates.GenericRead);
        void* mapped;
        buffer.Map(0, null, &mapped).CheckError();
        device.Retire(buffer);
        DedicatedBytes += (long)size;
        return new UploadAllocation(buffer, 0, (byte*)mapped, buffer.GPUVirtualAddress);
    }

    public GpuTexture? CreateTexture(ID3D12GraphicsCommandList list, RenderTexture source)
    {
        var t = TextureFormats.IsUsable(source) ? source : source.Fallback is { } fallback && TextureFormats.IsUsable(fallback) ? fallback : null;
        if (t is null) return null;
        var format = t.Format.ToDxgi();
        bool generate = t.NeedsMips && t.Format is TextureFormat.Rgba8;
        int levels = generate ? TextureFormats.MipCount(t.Width, t.Height) : t.Levels.Length;
        var desc = ResourceDescription.Texture2D(format, t.Width, t.Height, 1, (ushort)levels, 1, 0, generate ? ResourceFlags.AllowUnorderedAccess : ResourceFlags.None);
        var resource = device.TextureHeap.TryCreate(desc, RenderTexture.BlockBytes(t.Format), t.IsBlockCompressed, ResourceStates.CopyDest, out var placement)
            ?? device.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, desc, ResourceStates.CopyDest);
        long bytes = CopyLevels(list, resource, desc, t.Levels, RenderTexture.BlockBytes(t.Format), t.IsBlockCompressed);
        if (generate)
        {
            GenerateMips(list, resource, format, t.Width, t.Height, levels);
            bytes += bytes / 3;
        }
        else
            list.ResourceBarrierTransition(resource, ResourceStates.CopyDest, ShaderRead);
        int srv = device.Resources.Allocate();
        var view = new ShaderResourceViewDescription
        {
            Format = format,
            ViewDimension = ShaderResourceViewDimension.Texture2D,
            Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
            Texture2D = new Texture2DShaderResourceView { MipLevels = (uint)levels },
        };
        device.Device.CreateShaderResourceView(resource, view, device.Resources.Cpu(srv));
        UploadedBytes += bytes;
        return new GpuTexture(device, resource, srv, bytes, placement);
    }

    private long CopyLevels(ID3D12GraphicsCommandList list, ID3D12Resource resource, ResourceDescription desc, byte[][] levels, int unit, bool blocks)
    {
        int count = levels.Length;
        var layouts = new PlacedSubresourceFootPrint[count];
        var rows = new uint[count];
        var rowSizes = new ulong[count];
        device.Device.GetCopyableFootprints(desc, 0, (uint)count, 0, layouts, rows, rowSizes, out ulong total);
        var stage = Stage(total, 512);
        long bytes = 0;
        for (int i = 0; i < count; i++)
        {
            var layout = layouts[i];
            uint w = Math.Max(1u, (uint)desc.Width >> i);
            int sourcePitch = blocks ? (int)((w + 3) / 4) * unit : (int)w * unit;
            int copy = (int)Math.Min((ulong)sourcePitch, rowSizes[i]);
            var data = levels[i];
            for (int r = 0; r < rows[i]; r++)
            {
                int from = r * sourcePitch;
                if (from + copy > data.Length) break;
                data.AsSpan(from, copy).CopyTo(new Span<byte>(stage.Cpu + layout.Offset + (ulong)r * layout.Footprint.RowPitch, copy));
            }
            bytes += data.Length;
            var placed = new PlacedSubresourceFootPrint { Offset = stage.Offset + layout.Offset, Footprint = layout.Footprint };
            list.CopyTextureRegion(new TextureCopyLocation(resource, (uint)i), 0, 0, 0, new TextureCopyLocation(stage.Resource, placed), null);
        }
        return bytes;
    }

    private void GenerateMips(ID3D12GraphicsCommandList list, ID3D12Resource resource, Format format, uint width, uint height, int levels)
    {
        int srv = device.Resources.Allocate();
        device.Device.CreateShaderResourceView(resource, new ShaderResourceViewDescription
        {
            Format = format,
            ViewDimension = ShaderResourceViewDimension.Texture2D,
            Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
            Texture2D = new Texture2DShaderResourceView { MipLevels = (uint)levels },
        }, device.Resources.Cpu(srv));
        device.Retire(new DescriptorLease(device.Resources, srv));
        list.SetComputeRootSignature(device.RootSignature);
        list.SetPipelineState(mips);
        list.ResourceBarrierTransition(resource, ResourceStates.CopyDest, ResourceStates.NonPixelShaderResource, 0);
        for (int level = 1; level < levels; level++)
        {
            uint w = Math.Max(1u, width >> level), h = Math.Max(1u, height >> level);
            int uav = device.Resources.Allocate();
            device.Device.CreateUnorderedAccessView(resource, null, new UnorderedAccessViewDescription
            {
                Format = format,
                ViewDimension = UnorderedAccessViewDimension.Texture2D,
                Texture2D = new Texture2DUnorderedAccessView { MipSlice = (uint)level },
            }, device.Resources.Cpu(uav));
            device.Retire(new DescriptorLease(device.Resources, uav));
            list.ResourceBarrierTransition(resource, ResourceStates.CopyDest, ResourceStates.UnorderedAccess, (uint)level);
            Span<uint> constants = [(uint)srv, (uint)uav, w | h << 16, (uint)(level - 1)];
            list.SetComputeRoot32BitConstants(1, constants);
            list.Dispatch((w + 7) / 8, (h + 7) / 8, 1);
            list.ResourceBarrierTransition(resource, ResourceStates.UnorderedAccess, ResourceStates.NonPixelShaderResource, (uint)level);
        }
        list.ResourceBarrierTransition(resource, ResourceStates.NonPixelShaderResource, ShaderRead);
    }

    public GpuTexture CreateFloatTexture(ID3D12GraphicsCommandList list, float[] values, int channels, int width, int height, int depth, bool simultaneous, bool volume)
    {
        int outChannels = channels == 1 ? 1 : 4;
        float[] data = values;
        if (channels != outChannels)
        {
            data = new float[width * height * depth * 4];
            int n = width * height * depth;
            for (int i = 0; i < n; i++)
                for (int c = 0; c < 4; c++)
                    data[4 * i + c] = c < channels && channels * i + c < values.Length ? values[channels * i + c] : c == 3 ? 1f : 0f;
        }
        var format = outChannels == 1 ? Format.R32_Float : Format.R32G32B32A32_Float;
        var desc = volume
            ? ResourceDescription.Texture3D(format, (uint)width, (uint)height, (ushort)depth, 1)
            : ResourceDescription.Texture2D(format, (uint)width, (uint)height, 1, 1);
        if (simultaneous) desc.Flags |= ResourceFlags.AllowSimultaneousAccess;
        var resource = device.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, desc, simultaneous ? ResourceStates.Common : ResourceStates.CopyDest);
        var layouts = new PlacedSubresourceFootPrint[1];
        var rows = new uint[1];
        var rowSizes = new ulong[1];
        device.Device.GetCopyableFootprints(desc, 0, 1, 0, layouts, rows, rowSizes, out ulong total);
        var stage = Stage(total, 512);
        int pitch = width * outChannels * sizeof(float);
        var source = MemoryMarshal.AsBytes(data.AsSpan());
        var footprint = layouts[0].Footprint;
        for (int z = 0; z < depth; z++)
            for (int y = 0; y < height; y++)
            {
                int from = (z * height + y) * pitch;
                if (from + pitch > source.Length) break;
                source.Slice(from, pitch).CopyTo(new Span<byte>(stage.Cpu + layouts[0].Offset + ((ulong)z * rows[0] + (ulong)y) * footprint.RowPitch, pitch));
            }
        var placed = new PlacedSubresourceFootPrint { Offset = stage.Offset + layouts[0].Offset, Footprint = footprint };
        list.CopyTextureRegion(new TextureCopyLocation(resource, 0), 0, 0, 0, new TextureCopyLocation(stage.Resource, placed), null);
        if (!simultaneous) list.ResourceBarrierTransition(resource, ResourceStates.CopyDest, ShaderRead);
        int srv = device.Resources.Allocate();
        var view = new ShaderResourceViewDescription
        {
            Format = format,
            ViewDimension = volume ? ShaderResourceViewDimension.Texture3D : ShaderResourceViewDimension.Texture2D,
            Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
        };
        if (volume) view.Texture3D = new Texture3DShaderResourceView { MipLevels = 1 };
        else view.Texture2D = new Texture2DShaderResourceView { MipLevels = 1 };
        device.Device.CreateShaderResourceView(resource, view, device.Resources.Cpu(srv));
        return new GpuTexture(device, resource, srv, source.Length);
    }

    public ID3D12Resource CreateBuffer<T>(ID3D12GraphicsCommandList list, ReadOnlySpan<T> data, ResourceStates final) where T : unmanaged
    {
        ulong size = (ulong)Math.Max(16, data.Length * sizeof(T));
        var buffer = device.CreateBuffer(size, HeapType.Default, ResourceStates.Common);
        Fill(list, buffer, data);
        list.ResourceBarrierTransition(buffer, ResourceStates.CopyDest, final);
        return buffer;
    }

    public void UpdateBuffer<T>(ID3D12GraphicsCommandList list, ID3D12Resource buffer, ReadOnlySpan<T> data, ResourceStates state) where T : unmanaged
    {
        Fill(list, buffer, data);
        list.ResourceBarrierTransition(buffer, ResourceStates.CopyDest, state);
    }

    private void Fill<T>(ID3D12GraphicsCommandList list, ID3D12Resource buffer, ReadOnlySpan<T> data) where T : unmanaged
    {
        var bytes = MemoryMarshal.AsBytes(data);
        if (bytes.Length == 0) return;
        var stage = Stage((ulong)bytes.Length, 16);
        bytes.CopyTo(new Span<byte>(stage.Cpu, bytes.Length));
        list.CopyBufferRegion(buffer, 0, stage.Resource, stage.Offset, (ulong)bytes.Length);
        UploadedBytes += bytes.Length;
    }

    public void Copy(ID3D12GraphicsCommandList list, ID3D12Resource buffer, ulong offset, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0) return;
        var stage = Stage((ulong)bytes.Length, 16);
        bytes.CopyTo(new Span<byte>(stage.Cpu, bytes.Length));
        list.CopyBufferRegion(buffer, offset, stage.Resource, stage.Offset, (ulong)bytes.Length);
        UploadedBytes += bytes.Length;
    }

    public int StructuredView(ID3D12Resource buffer, int count, int stride, ulong offset)
    {
        int srv = device.Resources.Allocate();
        device.Device.CreateShaderResourceView(buffer, new ShaderResourceViewDescription
        {
            Format = Format.Unknown,
            ViewDimension = ShaderResourceViewDimension.Buffer,
            Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
            Buffer = new BufferShaderResourceView { FirstElement = offset / (ulong)stride, NumElements = (uint)Math.Max(1, count), StructureByteStride = (uint)stride },
        }, device.Resources.Cpu(srv));
        return srv;
    }

    public int StructuredView(ID3D12Resource buffer, int count, int stride)
    {
        int srv = device.Resources.Allocate();
        device.Device.CreateShaderResourceView(buffer, new ShaderResourceViewDescription
        {
            Format = Format.Unknown,
            ViewDimension = ShaderResourceViewDimension.Buffer,
            Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
            Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)Math.Max(1, count), StructureByteStride = (uint)stride },
        }, device.Resources.Cpu(srv));
        return srv;
    }
}
