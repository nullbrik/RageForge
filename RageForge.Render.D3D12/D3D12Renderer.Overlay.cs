/* RAGEFORGE - D3D12 Renderer Overlay */

using Vortice.Direct3D12;
using Vortice.DXGI;

namespace RageForge.Render.D3D12;

public sealed partial class D3D12Renderer
{
    public const int OverlayCount = 8;
    private const int OverlayGranule = 64;
    private const uint OverlayRowAlignment = 256;

    private readonly OverlayLayer?[] _overlays = new OverlayLayer?[OverlayCount];

    private sealed class OverlayLayer
    {
        public byte[] Pixels = [];
        public int Width, Height, X, Y;
        public bool Shown, Dirty;
        public ID3D12Resource? Texture;
        public int Srv = -1;
        public int TextureWidth, TextureHeight;
    }

    public void SetOverlay(int index, ReadOnlySpan<byte> bgra, int width, int height, int x, int y)
    {
        if ((uint)index >= OverlayCount) return;
        var layer = _overlays[index] ??= new OverlayLayer();
        width = Math.Clamp(width, 0, ushort.MaxValue);
        height = Math.Clamp(height, 0, ushort.MaxValue);
        int bytes = width * height * 4;
        if (width == 0 || height == 0 || bgra.Length < bytes)
        {
            layer.Shown = false;
            return;
        }
        if (layer.Pixels.Length < bytes) layer.Pixels = new byte[bytes];
        bgra[..bytes].CopyTo(layer.Pixels);
        layer.Width = width;
        layer.Height = height;
        layer.X = Math.Clamp(x, 0, ushort.MaxValue);
        layer.Y = Math.Clamp(y, 0, ushort.MaxValue);
        layer.Shown = true;
        layer.Dirty = true;
    }

    public void HideOverlay(int index)
    {
        if ((uint)index < OverlayCount && _overlays[index] is { } layer) layer.Shown = false;
    }

    private unsafe void ApplyOverlays(ID3D12GraphicsCommandList list)
    {
        foreach (var layer in _overlays)
        {
            if (layer is not { Shown: true, Dirty: true }) continue;
            layer.Dirty = false;
            if (layer.Texture is null || layer.TextureWidth < layer.Width || layer.TextureHeight < layer.Height)
                CreateOverlayTexture(layer);
            else
                list.ResourceBarrierTransition(layer.Texture!, ResourceStates.PixelShaderResource, ResourceStates.CopyDest);
            uint pitch = ((uint)layer.Width * 4 + OverlayRowAlignment - 1) / OverlayRowAlignment * OverlayRowAlignment;
            var stage = _ring.Allocate(pitch * (uint)layer.Height, 512);
            int row = layer.Width * 4;
            for (int y = 0; y < layer.Height; y++)
                layer.Pixels.AsSpan(y * row, row).CopyTo(new Span<byte>(stage.Cpu + (ulong)y * pitch, row));
            var placed = new PlacedSubresourceFootPrint
            {
                Offset = stage.Offset,
                Footprint = new SubresourceFootPrint(Format.B8G8R8A8_UNorm, (uint)layer.Width, (uint)layer.Height, 1, pitch),
            };
            list.CopyTextureRegion(new TextureCopyLocation(layer.Texture!, 0), 0, 0, 0, new TextureCopyLocation(stage.Resource, placed), null);
            list.ResourceBarrierTransition(layer.Texture!, ResourceStates.CopyDest, ResourceStates.PixelShaderResource);
        }
    }

    private void CreateOverlayTexture(OverlayLayer layer)
    {
        ReleaseOverlayTexture(layer, true);
        int width = (layer.Width + OverlayGranule - 1) / OverlayGranule * OverlayGranule;
        int height = (layer.Height + OverlayGranule - 1) / OverlayGranule * OverlayGranule;
        var desc = ResourceDescription.Texture2D(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1);
        layer.Texture = _device.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, desc, ResourceStates.CopyDest);
        layer.Texture.Name = "RageForge overlay";
        layer.Srv = _device.Resources.Allocate();
        _device.Device.CreateShaderResourceView(layer.Texture, new ShaderResourceViewDescription
        {
            Format = Format.B8G8R8A8_UNorm,
            ViewDimension = ShaderResourceViewDimension.Texture2D,
            Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
            Texture2D = new Texture2DShaderResourceView { MipLevels = 1 },
        }, _device.Resources.Cpu(layer.Srv));
        layer.TextureWidth = width;
        layer.TextureHeight = height;
    }

    private void ReleaseOverlayTexture(OverlayLayer layer, bool deferred)
    {
        if (layer.Texture is null) return;
        if (deferred)
        {
            _device.Retire(layer.Texture);
            _device.Retire(new DescriptorLease(_device.Resources, layer.Srv));
        }
        else
        {
            layer.Texture.Dispose();
            _device.Resources.Free(layer.Srv);
        }
        layer.Texture = null;
        layer.Srv = -1;
        layer.TextureWidth = layer.TextureHeight = 0;
    }

    private void DrawOverlays(ID3D12GraphicsCommandList list, int width, int height)
    {
        bool bound = false;
        uint screen = (uint)Math.Min(width, ushort.MaxValue) | (uint)Math.Min(height, ushort.MaxValue) << 16;
        foreach (var layer in _overlays)
        {
            if (layer is not { Shown: true, Texture: not null }) continue;
            if (!bound)
            {
                list.SetPipelineState(_pipelines.Overlay);
                bound = true;
            }
            SetPass(list, (uint)layer.Srv, (uint)layer.X | (uint)layer.Y << 16, (uint)layer.Width | (uint)layer.Height << 16, screen);
            list.DrawInstanced(6, 1, 0, 0);
        }
    }

    private void DisposeOverlays()
    {
        foreach (var layer in _overlays)
            if (layer is not null) ReleaseOverlayTexture(layer, false);
    }
}
