/* RAGEFORGE - World Pipeline States */

using Vortice.Direct3D12;
using Vortice.Dxc;
using Vortice.DXGI;

namespace RageForge.Render.D3D12;

public sealed class WorldPipelines : IDisposable
{
    public const Format AlbedoFormat = Format.R8G8B8A8_UNorm;
    public const Format NormalFormat = Format.R8G8B8A8_UNorm;
    public const Format SpecularFormat = Format.R8G8B8A8_UNorm;
    public static readonly Format[] Targets = [Pipelines.SceneFormat, AlbedoFormat, NormalFormat, SpecularFormat];

    private readonly List<ID3D12PipelineState> _all = [];

    public WorldPipelines(GraphicsDevice device)
    {
        var root = device.RootSignature;
        var d = device.Device;
        var vs = ShaderCompiler.Compile("World.hlsl", "VSWorld", DxcShaderStage.Vertex);
        var ps = ShaderCompiler.Compile("World.hlsl", "PSWorld", DxcShaderStage.Pixel);
        var vsDepth = ShaderCompiler.Compile("World.hlsl", "VSWorldDepth", DxcShaderStage.Vertex);
        var psDepth = ShaderCompiler.Compile("World.hlsl", "PSWorldDepthMasked", DxcShaderStage.Pixel);
        var vsSky = ShaderCompiler.Compile("World.hlsl", "VSWorldSky", DxcShaderStage.Vertex);
        var psSky = ShaderCompiler.Compile("World.hlsl", "PSWorldSky", DxcShaderStage.Pixel);
        var psPhysicalSky = ShaderCompiler.Compile("Sky.hlsl", "PSSky", DxcShaderStage.Pixel);
        var vsWater = ShaderCompiler.Compile("World.hlsl", "VSWater", DxcShaderStage.Vertex);
        var psWater = ShaderCompiler.Compile("World.hlsl", "PSWater", DxcShaderStage.Pixel);
        var psWaterMesh = ShaderCompiler.Compile("World.hlsl", "PSWorldWater", DxcShaderStage.Pixel);
        var vsSprite = ShaderCompiler.Compile("World.hlsl", "VSLightSprite", DxcShaderStage.Vertex);
        var psSprite = ShaderCompiler.Compile("World.hlsl", "PSLightSprite", DxcShaderStage.Pixel);
        var vsVolume = ShaderCompiler.Compile("World.hlsl", "VSLightVolume", DxcShaderStage.Vertex);
        var psVolume = ShaderCompiler.Compile("World.hlsl", "PSLightVolume", DxcShaderStage.Pixel);

        var shadowRaster = new RasterizerDescription(CullMode.None, FillMode.Solid, false, 0, 0f, 1f, true);
        var msRaster = new RasterizerDescription(CullMode.None, FillMode.Solid, false, 0, 0f, 0f, true, true);
        var decalRaster = new RasterizerDescription(CullMode.None, FillMode.Solid, false, 64, 0f, 1f, true, true);
        var frontRaster = new RasterizerDescription(CullMode.Front, FillMode.Solid, false, 0, 0f, 0f, true, true);
        var lessWrite = new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.LessEqual);
        var greaterWrite = new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.GreaterEqual);
        var greaterRead = new DepthStencilDescription(true, DepthWriteMask.Zero, ComparisonFunction.GreaterEqual);
        var noDepth = new DepthStencilDescription(false, DepthWriteMask.Zero, ComparisonFunction.Always);
        int s = Pipelines.Samples;

        Shadow = Track(d, Graphics(root, vsDepth, null, shadowRaster, lessWrite, BlendDescription.Opaque, [], 1));
        ShadowMasked = Track(d, Graphics(root, vsDepth, psDepth, shadowRaster, lessWrite, BlendDescription.Opaque, [], 1));
        Opaque = Track(d, Graphics(root, vs, ps, msRaster, greaterWrite, BlendDescription.Opaque, Targets, s));
        var coverage = AllTargets(BlendDescription.NonPremultiplied);
        coverage.AlphaToCoverageEnable = true;
        Coverage = Track(d, Graphics(root, vs, ps, msRaster, greaterWrite, coverage, Targets, s));
        Decal = Track(d, Graphics(root, vs, ps, decalRaster, greaterRead, AllTargets(BlendDescription.NonPremultiplied), Targets, s));
        Alpha = Track(d, Graphics(root, vs, ps, msRaster, greaterRead, FirstOnly(BlendDescription.NonPremultiplied), Targets, s));
        Sky = Track(d, Graphics(root, vsSky, psSky, msRaster, greaterRead, FirstOnly(BlendDescription.Opaque), Targets, s));
        PhysicalSky = Track(d, Graphics(root, vsSky, psPhysicalSky, msRaster, greaterRead, FirstOnly(BlendDescription.Opaque), Targets, s));
        Water = Track(d, Graphics(root, vsWater, psWater, msRaster, greaterWrite, FirstOnly(BlendDescription.NonPremultiplied), Targets, s));
        WaterMesh = Track(d, Graphics(root, vs, psWaterMesh, msRaster, greaterWrite, FirstOnly(BlendDescription.NonPremultiplied), Targets, s));
        Sprites = Track(d, Graphics(root, vsSprite, psSprite, msRaster, greaterRead, FirstOnly(BlendDescription.Additive), Targets, s));
        Volumes = Track(d, Graphics(root, vsVolume, psVolume, frontRaster, noDepth, BlendDescription.Additive, [Pipelines.SceneFormat], s, Format.Unknown));
    }

    public ID3D12PipelineState Shadow { get; }
    public ID3D12PipelineState ShadowMasked { get; }
    public ID3D12PipelineState Opaque { get; }
    public ID3D12PipelineState Coverage { get; }
    public ID3D12PipelineState Decal { get; }
    public ID3D12PipelineState Alpha { get; }
    public ID3D12PipelineState Sky { get; }
    public ID3D12PipelineState PhysicalSky { get; }
    public ID3D12PipelineState Water { get; }
    public ID3D12PipelineState WaterMesh { get; }
    public ID3D12PipelineState Sprites { get; }
    public ID3D12PipelineState Volumes { get; }

    private static BlendDescription AllTargets(BlendDescription source)
    {
        var b = source;
        b.IndependentBlendEnable = false;
        return b;
    }

    private static BlendDescription FirstOnly(BlendDescription source)
    {
        var b = source;
        b.IndependentBlendEnable = true;
        var first = source.RenderTarget[0];
        b.RenderTarget[0] = first;
        for (int i = 1; i < 8; i++)
        {
            var off = first;
            off.BlendEnable = false;
            off.RenderTargetWriteMask = ColorWriteEnable.None;
            b.RenderTarget[i] = off;
        }
        return b;
    }

    private ID3D12PipelineState Track(ID3D12Device device, GraphicsPipelineStateDescription description)
    {
        var pso = device.CreateGraphicsPipelineState(description);
        _all.Add(pso);
        return pso;
    }

    private static GraphicsPipelineStateDescription Graphics(ID3D12RootSignature root, ReadOnlyMemory<byte> vs, ReadOnlyMemory<byte>? ps,
        RasterizerDescription raster, DepthStencilDescription depth, BlendDescription blend, Format[] targets, int samples, Format? depthFormat = null) => new()
        {
            RootSignature = root,
            VertexShader = vs,
            PixelShader = ps ?? ReadOnlyMemory<byte>.Empty,
            RasterizerState = raster,
            DepthStencilState = depth,
            BlendState = blend,
            SampleMask = uint.MaxValue,
            PrimitiveTopologyType = PrimitiveTopologyType.Triangle,
            RenderTargetFormats = targets,
            DepthStencilFormat = depthFormat ?? Pipelines.DepthFormat,
            SampleDescription = new SampleDescription((uint)samples, 0),
        };

    public void Dispose()
    {
        foreach (var pso in _all) pso.Dispose();
        _all.Clear();
    }
}
