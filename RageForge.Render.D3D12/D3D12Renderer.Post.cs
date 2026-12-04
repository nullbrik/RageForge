/* RAGEFORGE - D3D12 Renderer Post */

using System.Numerics;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace RageForge.Render.D3D12;

public sealed class RawBuffer : IDisposable
{
    private readonly GraphicsDevice _device;

    public RawBuffer(GraphicsDevice device, int words, string name)
    {
        _device = device;
        Resource = device.CreateBuffer((ulong)words * 4, HeapType.Default, ResourceStates.Common, ResourceFlags.AllowUnorderedAccess);
        Resource.Name = name;
        State = ResourceStates.Common;
        Srv = device.Resources.Allocate();
        device.Device.CreateShaderResourceView(Resource, new ShaderResourceViewDescription
        {
            Format = Format.R32_Typeless,
            ViewDimension = ShaderResourceViewDimension.Buffer,
            Shader4ComponentMapping = GraphicsDevice.DefaultMapping,
            Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)words, Flags = BufferShaderResourceViewFlags.Raw },
        }, device.Resources.Cpu(Srv));
        Uav = device.Resources.Allocate();
        device.Device.CreateUnorderedAccessView(Resource, null, new UnorderedAccessViewDescription
        {
            Format = Format.R32_Typeless,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)words, Flags = BufferUnorderedAccessViewFlags.Raw },
        }, device.Resources.Cpu(Uav));
    }

    public ID3D12Resource Resource { get; }
    public ResourceStates State { get; private set; }
    public int Srv { get; }
    public int Uav { get; }

    public void Transition(ID3D12GraphicsCommandList list, ResourceStates to)
    {
        if (State == to) return;
        list.ResourceBarrierTransition(Resource, State, to);
        State = to;
    }

    public void Dispose()
    {
        _device.Resources.Free(Srv);
        _device.Resources.Free(Uav);
        Resource.Dispose();
    }
}

public sealed partial class D3D12Renderer
{
    private const float LumBlendSpeed = 2f;
    private const float BloomThreshold = 50f;
    private const float BloomGain = 1.42f / ScreenTargets.BloomLevels;
    private const double AdaptSeconds = 3;

    private RawBuffer? _lumBins;
    private RawBuffer? _lumAdaptedBuffer;
    private bool _adaptValid;
    private double _adaptUntil;
    private bool _strandsDrawn;
    private bool _encodeOutput;
    private Vector3 _eye;
    private PaintOverrideLook? _paint;

    private RawBuffer _lumAdapted => _lumAdaptedBuffer ??= new RawBuffer(_device, 4, "RageForge adapted luminance");

    private static (float Far, float Near) HairBlurSigmas(float height)
    {
        float near = Math.Clamp(1f, 0.1f, 2f);
        float k = 0.3f + 0.2f * Math.Clamp(height / 720f - 1f, 0f, 1f);
        return (Math.Clamp(k, 0.1f, near), near);
    }

    private Vector4 HairBlurParams(FrameRequest frame, ScreenTargets t)
    {
        var (far, near) = HairBlurSigmas(t.Height);
        return new Vector4(frame.Camera.Near, far, near, t.Height);
    }

    private Vector4 ExposureParameters(FrameRequest frame) =>
        new(_adaptValid ? MathF.Min((float)frame.DeltaTime * LumBlendSpeed, 1f) : 1f, frame.View.Exposure, BloomGain, BloomThreshold);

    private bool ExposurePass(ID3D12GraphicsCommandList list, FrameRequest frame, ScreenTargets t, int sceneSrv, bool reset)
    {
        _profiler.Push(list, "Exposure and bloom");
        _lumBins ??= new RawBuffer(_device, 128, "RageForge luminance histogram");
        var adapted = _lumAdapted;
        _lumBins.Transition(list, ResourceStates.UnorderedAccess);
        adapted.Transition(list, ResourceStates.UnorderedAccess);
        list.SetPipelineState(_pipelines.LumHistogram);
        uint[] pass = [(uint)sceneSrv, (uint)_lumBins.Uav, (uint)adapted.Uav, 0];
        list.SetComputeRoot32BitConstants(1, pass.AsSpan());
        list.Dispatch((uint)(t.Width + 31) / 32, (uint)(t.Height + 31) / 32, 1);
        list.ResourceBarrierUnorderedAccessView(_lumBins.Resource);
        list.SetPipelineState(_pipelines.LumAdapt);
        list.SetComputeRoot32BitConstants(1, pass.AsSpan());
        list.Dispatch(1, 1, 1);
        list.ResourceBarrierUnorderedAccessView(adapted.Resource);
        _adaptValid = true;
        adapted.Transition(list, ShaderRead);

        var bloom = t.Bloom;
        bloom[0].Transition(list, ResourceStates.UnorderedAccess);
        list.SetPipelineState(_pipelines.BloomPrefilter);
        uint[] prefilter = [(uint)sceneSrv, (uint)bloom[0].Uav, (uint)adapted.Srv, 0];
        list.SetComputeRoot32BitConstants(1, prefilter.AsSpan());
        Dispatch(list, bloom[0]);
        list.SetPipelineState(_pipelines.BloomDown);
        for (int i = 1; i < bloom.Count; i++)
        {
            bloom[i - 1].Transition(list, ResourceStates.NonPixelShaderResource);
            bloom[i].Transition(list, ResourceStates.UnorderedAccess);
            uint[] down = [(uint)bloom[i - 1].Srv, (uint)bloom[i].Uav, 0, 0];
            list.SetComputeRoot32BitConstants(1, down.AsSpan());
            Dispatch(list, bloom[i]);
        }
        list.SetPipelineState(_pipelines.BloomUp);
        for (int i = bloom.Count - 1; i > 0; i--)
        {
            bloom[i].Transition(list, ResourceStates.NonPixelShaderResource);
            bloom[i - 1].Transition(list, ResourceStates.UnorderedAccess);
            uint[] up = [(uint)bloom[i].Srv, (uint)bloom[i - 1].Uav, BitConverter.SingleToUInt32Bits(1f), 0];
            list.SetComputeRoot32BitConstants(1, up.AsSpan());
            Dispatch(list, bloom[i - 1]);
        }
        bloom[0].Transition(list, ShaderRead);
        _encodeOutput = frame.View.LinearAlbedo;
        _profiler.Pop(list);
        double now = frame.Time;
        if (frame.Moving || reset) _adaptUntil = now + AdaptSeconds;
        return now < _adaptUntil;
    }

    private static void Dispatch(ID3D12GraphicsCommandList list, TargetTexture target)
    {
        var desc = target.Resource.Description;
        list.Dispatch(((uint)desc.Width + 7) / 8, (desc.Height + 7) / 8, 1);
    }

    private void DisposePost()
    {
        _lumBins?.Dispose();
        _lumAdaptedBuffer?.Dispose();
    }
}
