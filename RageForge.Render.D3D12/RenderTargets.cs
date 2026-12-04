/* RAGEFORGE - Render Targets */

using Vortice.Direct3D12;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace RageForge.Render.D3D12;

public sealed class TargetTexture : IDisposable
{
    private readonly GraphicsDevice _device;

    public TargetTexture(GraphicsDevice device, ID3D12Resource resource, ResourceStates state)
    {
        _device = device;
        Resource = resource;
        State = state;
    }

    public ID3D12Resource Resource { get; }
    public ResourceStates State { get; set; }
    public int Rtv { get; init; } = -1;
    public int Dsv { get; init; } = -1;
    public int Srv { get; init; } = -1;
    public int Uav { get; init; } = -1;

    public void Transition(ID3D12GraphicsCommandList list, ResourceStates to)
    {
        if (State == to) return;
        list.ResourceBarrierTransition(Resource, State, to);
        State = to;
    }

    public void Dispose()
    {
        if (Rtv >= 0) _device.Targets.Free(Rtv);
        if (Dsv >= 0) _device.Depths.Free(Dsv);
        if (Srv >= 0) _device.Resources.Free(Srv);
        if (Uav >= 0) _device.Resources.Free(Uav);
        Resource.Dispose();
    }

    public static TargetTexture Colour(GraphicsDevice device, Format format, int width, int height, int samples, Color4 clear, bool uav, string name, bool simultaneous = false)
    {
        var flags = ResourceFlags.None;
        if (samples == 1 && !simultaneous) flags |= ResourceFlags.AllowRenderTarget;
        if (samples > 1) flags |= ResourceFlags.AllowRenderTarget;
        if (uav) flags |= ResourceFlags.AllowUnorderedAccess;
        if (simultaneous) flags |= ResourceFlags.AllowSimultaneousAccess;
        var desc = ResourceDescription.Texture2D(format, (uint)width, (uint)height, 1, 1, (uint)samples, 0, flags);
        bool target = (flags & ResourceFlags.AllowRenderTarget) != 0;
        var state = simultaneous ? ResourceStates.Common : target ? ResourceStates.RenderTarget : ResourceStates.UnorderedAccess;
        var resource = device.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, desc, state,
            target ? new ClearValue(format, clear) : null);
        resource.Name = name;
        int rtv = -1, srv = device.Resources.Allocate(), uavIndex = -1;
        if (target)
        {
            rtv = device.Targets.Allocate();
            device.Device.CreateRenderTargetView(resource, null, device.Targets.Cpu(rtv));
        }
        device.Device.CreateShaderResourceView(resource, new ShaderResourceViewDescription
        {
            Format = format,
            ViewDimension = samples > 1 ? ShaderResourceViewDimension.Texture2DMultisampled : ShaderResourceViewDimension.Texture2D,
            Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
            Texture2D = new Texture2DShaderResourceView { MipLevels = 1 },
        }, device.Resources.Cpu(srv));
        if (uav)
        {
            uavIndex = device.Resources.Allocate();
            device.Device.CreateUnorderedAccessView(resource, null, new UnorderedAccessViewDescription
            {
                Format = format,
                ViewDimension = UnorderedAccessViewDimension.Texture2D,
            }, device.Resources.Cpu(uavIndex));
        }
        return new TargetTexture(device, resource, state) { Rtv = rtv, Srv = srv, Uav = uavIndex };
    }

    public static TargetTexture Depth(GraphicsDevice device, int width, int height, int samples, float clear, string name)
    {
        var desc = ResourceDescription.Texture2D(Format.R32_Typeless, (uint)width, (uint)height, 1, 1, (uint)samples, 0, ResourceFlags.AllowDepthStencil);
        var resource = device.Device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None, desc, ResourceStates.DepthWrite,
            new ClearValue(Format.D32_Float, clear));
        resource.Name = name;
        int dsv = device.Depths.Allocate();
        device.Device.CreateDepthStencilView(resource, new DepthStencilViewDescription
        {
            Format = Format.D32_Float,
            ViewDimension = samples > 1 ? DepthStencilViewDimension.Texture2DMultisampled : DepthStencilViewDimension.Texture2D,
        }, device.Depths.Cpu(dsv));
        int srv = device.Resources.Allocate();
        device.Device.CreateShaderResourceView(resource, new ShaderResourceViewDescription
        {
            Format = Format.R32_Float,
            ViewDimension = samples > 1 ? ShaderResourceViewDimension.Texture2DMultisampled : ShaderResourceViewDimension.Texture2D,
            Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
            Texture2D = new Texture2DShaderResourceView { MipLevels = 1 },
        }, device.Resources.Cpu(srv));
        return new TargetTexture(device, resource, ResourceStates.DepthWrite) { Dsv = dsv, Srv = srv };
    }
}

public sealed class ScreenTargets : IDisposable
{
    public ScreenTargets(GraphicsDevice device, int width, int height, Color4 clear)
    {
        Width = width;
        Height = height;
        Scene = TargetTexture.Colour(device, Pipelines.SceneFormat, width, height, Pipelines.Samples, clear, false, "RageForge scene");
        SceneDepth = TargetTexture.Depth(device, width, height, Pipelines.Samples, 0f, "RageForge scene depth");
        Resolved = TargetTexture.Colour(device, Pipelines.SceneFormat, width, height, 1, clear, false, "RageForge resolved");
        History = TargetTexture.Colour(device, Format.R32G32B32A32_Float, width, height, 1, default, true, "RageForge history");
        Occlusion = TargetTexture.Depth(device, width, height, 1, 0f, "RageForge occlusion depth");
        StrandMask = TargetTexture.Colour(device, Pipelines.StrandMaskFormat, width, height, Pipelines.Samples, default, false, "RageForge strand mask");
        StrandResolved = TargetTexture.Colour(device, Pipelines.StrandMaskFormat, width, height, 1, default, false, "RageForge strand mask resolved");
        Blurred = TargetTexture.Colour(device, Pipelines.SceneFormat, width, height, 1, default, true, "RageForge hair blur");
        var bloom = new TargetTexture[BloomLevels];
        for (int i = 0; i < BloomLevels; i++)
            bloom[i] = TargetTexture.Colour(device, Pipelines.SceneFormat, Math.Max(1, width >> (3 + i)), Math.Max(1, height >> (3 + i)), 1, default, true, $"RageForge bloom {i}");
        Bloom = bloom;
    }

    public const int BloomLevels = 5;

    public TargetTexture StrandMask { get; }
    public TargetTexture StrandResolved { get; }
    public TargetTexture Blurred { get; }
    public IReadOnlyList<TargetTexture> Bloom { get; }

    public int Width { get; }
    public int Height { get; }
    public TargetTexture Scene { get; }
    public TargetTexture SceneDepth { get; }
    public TargetTexture Resolved { get; }
    public TargetTexture History { get; }
    public TargetTexture Occlusion { get; }

    public void Dispose()
    {
        Scene.Dispose();
        SceneDepth.Dispose();
        Resolved.Dispose();
        History.Dispose();
        Occlusion.Dispose();
        StrandMask.Dispose();
        StrandResolved.Dispose();
        Blurred.Dispose();
        foreach (var level in Bloom) level.Dispose();
    }
}
