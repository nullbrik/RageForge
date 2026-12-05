/* RAGEFORGE - Pipeline States */

using Vortice.Direct3D12;
using Vortice.Dxc;
using Vortice.DXGI;

namespace RageForge.Render.D3D12;

public sealed class Pipelines : IDisposable
{
    public const Format SceneFormat = Format.R16G16B16A16_Float;
    public const Format DepthFormat = Format.D32_Float;
    public const Format OutputFormat = Format.R8G8B8A8_UNorm;
    public const Format StrandMaskFormat = Format.R8_UNorm;
    public const int Samples = 4;

    private readonly List<ID3D12PipelineState> _all = [];

    public Pipelines(GraphicsDevice device)
    {
        var root = device.RootSignature;
        var d = device.Device;
        var vsMain = ShaderCompiler.Compile("Mesh.hlsl", "VSMain", DxcShaderStage.Vertex);
        var vsDepth = ShaderCompiler.Compile("Mesh.hlsl", "VSDepthOnly", DxcShaderStage.Vertex);
        var psDepthMasked = ShaderCompiler.Compile("Mesh.hlsl", "PSDepthMasked", DxcShaderStage.Pixel);
        var psPrepassMasked = ShaderCompiler.Compile("Mesh.hlsl", "PSPrepassMasked", DxcShaderStage.Pixel);
        var psForward = ShaderCompiler.Compile("Mesh.hlsl", "PSForward", DxcShaderStage.Pixel);
        var psStrand = ShaderCompiler.Compile("Mesh.hlsl", "PSStrand", DxcShaderStage.Pixel);
        var psOverdraw = ShaderCompiler.Compile("Mesh.hlsl", "PSOverdraw", DxcShaderStage.Pixel);
        var vsWire = ShaderCompiler.Compile("Mesh.hlsl", "VSWire", DxcShaderStage.Vertex);
        var psWire = ShaderCompiler.Compile("Mesh.hlsl", "PSWire", DxcShaderStage.Pixel);
        var vsGrid = ShaderCompiler.Compile("Mesh.hlsl", "VSGrid", DxcShaderStage.Vertex);
        var psGrid = ShaderCompiler.Compile("Mesh.hlsl", "PSGrid", DxcShaderStage.Pixel);
        var vsSky = ShaderCompiler.Compile("Sky.hlsl", "VSSky", DxcShaderStage.Vertex);
        var psSky = ShaderCompiler.Compile("Sky.hlsl", "PSSky", DxcShaderStage.Pixel);
        var vsFull = ShaderCompiler.Compile("Post.hlsl", "VSFullscreen", DxcShaderStage.Vertex);
        var psTone = ShaderCompiler.Compile("Post.hlsl", "PSTonemap", DxcShaderStage.Pixel);
        var psExposure = ShaderCompiler.Compile("Post.hlsl", "PSExposure", DxcShaderStage.Pixel);
        var psGradient = ShaderCompiler.Compile("Sky.hlsl", "PSGradientSky", DxcShaderStage.Pixel);
        Format[] main = [SceneFormat, StrandMaskFormat];

        var noCull = RasterizerDescription.CullNone;
        var shadowRaster = new RasterizerDescription(CullMode.None, FillMode.Solid, false, 2, 0f, 2f, true);
        var decalRaster = new RasterizerDescription(CullMode.None, FillMode.Solid, false, 64, 0f, 1f, true, true);
        var wireRaster = new RasterizerDescription(CullMode.None, FillMode.Wireframe, false, 256, 0f, 1f, true, true);
        var msRaster = new RasterizerDescription(CullMode.None, FillMode.Solid, false, 0, 0f, 0f, true, true);
        var lessWrite = new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.LessEqual);
        var greaterWrite = new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.GreaterEqual);
        var greaterRead = new DepthStencilDescription(true, DepthWriteMask.Zero, ComparisonFunction.GreaterEqual);
        var noDepth = new DepthStencilDescription(false, DepthWriteMask.Zero, ComparisonFunction.Always);

        Shadow = Track(d, Graphics(root, vsDepth, null, shadowRaster, lessWrite, BlendDescription.Opaque, [], DepthFormat, 1));
        OcclusionOpaque = Track(d, Graphics(root, vsDepth, null, noCull, greaterWrite, BlendDescription.Opaque, [], DepthFormat, 1));
        OcclusionMasked = Track(d, Graphics(root, vsDepth, psDepthMasked, noCull, greaterWrite, BlendDescription.Opaque, [], DepthFormat, 1));
        PrepassOpaque = Track(d, Graphics(root, vsMain, null, msRaster, greaterWrite, BlendDescription.Opaque, [], DepthFormat, Samples));
        PrepassMasked = Track(d, Graphics(root, vsMain, psPrepassMasked, msRaster, greaterWrite, BlendDescription.Opaque, [], DepthFormat, Samples));
        Opaque = Track(d, Graphics(root, vsMain, psForward, msRaster, greaterRead, MainBlend(BlendDescription.Opaque, false), main, DepthFormat, Samples));
        var coverageBlend = MainBlend(BlendDescription.NonPremultiplied, false);
        coverageBlend.AlphaToCoverageEnable = true;
        Coverage = Track(d, Graphics(root, vsMain, psForward, msRaster, greaterWrite, coverageBlend, main, DepthFormat, Samples));
        Strand = Track(d, Graphics(root, vsMain, psStrand, msRaster, greaterWrite, MainBlend(BlendDescription.Opaque, true), main, DepthFormat, Samples));
        Blend = Track(d, Graphics(root, vsMain, psForward, msRaster, greaterRead, MainBlend(BlendDescription.NonPremultiplied, false), main, DepthFormat, Samples));
        Decal = Track(d, Graphics(root, vsMain, psForward, decalRaster, greaterRead, MainBlend(BlendDescription.NonPremultiplied, false), main, DepthFormat, Samples));
        Overdraw = Track(d, Graphics(root, vsMain, psOverdraw, msRaster, noDepth, MainBlend(BlendDescription.Additive, false), main, DepthFormat, Samples));
        Wire = Track(d, Graphics(root, vsWire, psWire, wireRaster, greaterRead, MainBlend(BlendDescription.Opaque, false), main, DepthFormat, Samples));
        Grid = Track(d, Graphics(root, vsGrid, psGrid, msRaster, greaterRead, MainBlend(BlendDescription.Opaque, false), main, DepthFormat, Samples, PrimitiveTopologyType.Line));
        Sky = Track(d, Graphics(root, vsSky, psSky, msRaster, greaterRead, MainBlend(BlendDescription.Opaque, false), main, DepthFormat, Samples));
        GradientSky = Track(d, Graphics(root, vsSky, psGradient, msRaster, greaterRead, MainBlend(BlendDescription.Opaque, false), main, DepthFormat, Samples));
        Tonemap = Track(d, Graphics(root, vsFull, psTone, noCull, noDepth, BlendDescription.Opaque, [OutputFormat], Format.Unknown, 1));
        Exposure = Track(d, Graphics(root, vsFull, psExposure, noCull, noDepth, BlendDescription.Opaque, [OutputFormat], Format.Unknown, 1));
        var vsOverlay = ShaderCompiler.Compile("Post.hlsl", "VSOverlay", DxcShaderStage.Vertex);
        var psOverlay = ShaderCompiler.Compile("Post.hlsl", "PSOverlay", DxcShaderStage.Pixel);
        Overlay = Track(d, Graphics(root, vsOverlay, psOverlay, noCull, noDepth, BlendDescription.AlphaBlend, [OutputFormat], Format.Unknown, 1));
        HairBlur = Track(d, Compute(root, ShaderCompiler.Compile("Post.hlsl", "CSHairBlur", DxcShaderStage.Compute)));
        LumHistogram = Track(d, Compute(root, ShaderCompiler.Compile("Post.hlsl", "CSLumHistogram", DxcShaderStage.Compute)));
        LumAdapt = Track(d, Compute(root, ShaderCompiler.Compile("Post.hlsl", "CSLumAdapt", DxcShaderStage.Compute)));
        BloomPrefilter = Track(d, Compute(root, ShaderCompiler.Compile("Post.hlsl", "CSBloomPrefilter", DxcShaderStage.Compute)));
        BloomDown = Track(d, Compute(root, ShaderCompiler.Compile("Post.hlsl", "CSBloomDown", DxcShaderStage.Compute)));
        BloomUp = Track(d, Compute(root, ShaderCompiler.Compile("Post.hlsl", "CSBloomUp", DxcShaderStage.Compute)));
        SkyView = Track(d, Compute(root, ShaderCompiler.Compile("Sky.hlsl", "CSSkyView", DxcShaderStage.Compute)));
        Accumulate = Track(d, Compute(root, ShaderCompiler.Compile("Post.hlsl", "CSAccumulate", DxcShaderStage.Compute)));
        Mips = Track(d, Compute(root, ShaderCompiler.Compile("Post.hlsl", "CSMips", DxcShaderStage.Compute)));
    }

    public ID3D12PipelineState Shadow { get; }
    public ID3D12PipelineState OcclusionOpaque { get; }
    public ID3D12PipelineState OcclusionMasked { get; }
    public ID3D12PipelineState PrepassOpaque { get; }
    public ID3D12PipelineState PrepassMasked { get; }
    public ID3D12PipelineState Opaque { get; }
    public ID3D12PipelineState Coverage { get; }
    public ID3D12PipelineState Strand { get; }
    public ID3D12PipelineState Blend { get; }
    public ID3D12PipelineState Decal { get; }
    public ID3D12PipelineState Overdraw { get; }
    public ID3D12PipelineState Wire { get; }
    public ID3D12PipelineState Grid { get; }
    public ID3D12PipelineState Sky { get; }
    public ID3D12PipelineState Tonemap { get; }
    public ID3D12PipelineState GradientSky { get; }
    public ID3D12PipelineState Exposure { get; }
    public ID3D12PipelineState Overlay { get; }
    public ID3D12PipelineState HairBlur { get; }
    public ID3D12PipelineState LumHistogram { get; }
    public ID3D12PipelineState LumAdapt { get; }
    public ID3D12PipelineState BloomPrefilter { get; }
    public ID3D12PipelineState BloomDown { get; }
    public ID3D12PipelineState BloomUp { get; }
    public ID3D12PipelineState SkyView { get; }
    public ID3D12PipelineState Accumulate { get; }
    public ID3D12PipelineState Mips { get; }

    private static BlendDescription MainBlend(BlendDescription colour, bool strandMask)
    {
        var blend = colour;
        blend.IndependentBlendEnable = true;
        var mask = BlendDescription.Opaque.RenderTarget[0];
        mask.RenderTargetWriteMask = strandMask ? ColorWriteEnable.All : ColorWriteEnable.None;
        blend.RenderTarget[1] = mask;
        return blend;
    }

    private ID3D12PipelineState Track(ID3D12Device device, GraphicsPipelineStateDescription description)
    {
        var pso = device.CreateGraphicsPipelineState(description);
        _all.Add(pso);
        return pso;
    }

    private ID3D12PipelineState Track(ID3D12Device device, ComputePipelineStateDescription description)
    {
        var pso = device.CreateComputePipelineState(description);
        _all.Add(pso);
        return pso;
    }

    private static GraphicsPipelineStateDescription Graphics(ID3D12RootSignature root, ReadOnlyMemory<byte> vs, ReadOnlyMemory<byte>? ps,
        RasterizerDescription raster, DepthStencilDescription depth, BlendDescription blend, Format[] targets, Format depthFormat, int samples,
        PrimitiveTopologyType topology = PrimitiveTopologyType.Triangle) => new()
        {
            RootSignature = root,
            VertexShader = vs,
            PixelShader = ps ?? ReadOnlyMemory<byte>.Empty,
            RasterizerState = raster,
            DepthStencilState = depth,
            BlendState = blend,
            SampleMask = uint.MaxValue,
            PrimitiveTopologyType = topology,
            RenderTargetFormats = targets,
            DepthStencilFormat = depthFormat,
            SampleDescription = new SampleDescription((uint)samples, 0),
        };

    private static ComputePipelineStateDescription Compute(ID3D12RootSignature root, ReadOnlyMemory<byte> cs) => new()
    {
        RootSignature = root,
        ComputeShader = cs,
    };

    public void Dispose()
    {
        foreach (var pso in _all) pso.Dispose();
        _all.Clear();
    }
}
