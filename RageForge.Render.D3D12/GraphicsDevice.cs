/* RAGEFORGE - Graphics Device */

using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace RageForge.Render.D3D12;

public sealed class GraphicsDevice : IDisposable
{
    public const int FrameCount = 3;
    public const uint DefaultMapping = 0x1688;
    public const int ShaderVisibleDescriptors = 500000;

    private readonly List<(ulong Fence, IDisposable Item)> _retired = [];
    private readonly Lock _retireLock = new();
    private readonly AutoResetEvent _fenceEvent = new(false);
    private ulong _graphicsValue;
    private ulong _computeValue;

    public GraphicsDevice()
    {
#if DEBUG
        if (Vortice.Direct3D12.D3D12.D3D12GetDebugInterface(out Vortice.Direct3D12.Debug.ID3D12Debug? debug).Success && debug is { })
        {
            debug.EnableDebugLayer();
            debug.Dispose();
            DebugLayer = true;
        }
#endif
        Factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(DebugLayer);
        Device = CreateDevice(Factory, out var adapterName);
        AdapterName = adapterName;
        if (Device.CheckHighestShaderModel(ShaderModel.Model6_6) < ShaderModel.Model6_6)
            throw new NotSupportedException("The graphics driver does not support shader model 6.6.");
        if (Device.Options.ResourceBindingTier < ResourceBindingTier.Tier3)
            throw new NotSupportedException("The graphics card does not support resource binding tier 3.");
        GraphicsQueue = Device.CreateCommandQueue(CommandListType.Direct);
        GraphicsQueue.Name = "RageForge graphics";
        ComputeQueue = Device.CreateCommandQueue(CommandListType.Compute);
        ComputeQueue.Name = "RageForge compute";
        GraphicsFence = Device.CreateFence();
        ComputeFence = Device.CreateFence();
        Resources = new DescriptorHeap(Device, DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView, ShaderVisibleDescriptors, true);
        Targets = new DescriptorHeap(Device, DescriptorHeapType.RenderTargetView, 256, false);
        Depths = new DescriptorHeap(Device, DescriptorHeapType.DepthStencilView, 64, false);
        RootSignature = CreateRootSignature(Device);
        TextureHeap = new TextureHeap(Device);
        if (DebugLayer) InfoQueue = Device.QueryInterfaceOrNull<Vortice.Direct3D12.Debug.ID3D12InfoQueue>();
    }

    public TextureHeap TextureHeap { get; }

    public Vortice.Direct3D12.Debug.ID3D12InfoQueue? InfoQueue { get; }

    public IReadOnlyList<string> DrainMessages()
    {
        if (InfoQueue is not { } queue) return [];
        var messages = new List<string>();
        ulong count = queue.NumStoredMessages;
        for (ulong i = 0; i < count; i++)
        {
            var message = queue.GetMessage(i);
            messages.Add($"{message.Severity} {message.Id}: {message.Description}");
        }
        queue.ClearStoredMessages();
        return messages;
    }

    public bool DebugLayer { get; }
    public string AdapterName { get; }
    public IDXGIFactory4 Factory { get; }
    public ID3D12Device Device { get; }
    public ID3D12CommandQueue GraphicsQueue { get; }
    public ID3D12CommandQueue ComputeQueue { get; }
    public ID3D12Fence GraphicsFence { get; }
    public ID3D12Fence ComputeFence { get; }
    public DescriptorHeap Resources { get; }
    public DescriptorHeap Targets { get; }
    public DescriptorHeap Depths { get; }
    public ID3D12RootSignature RootSignature { get; }

    public ulong CompletedGraphics => GraphicsFence.CompletedValue;

    public ulong LastSubmittedGraphics => _graphicsValue;

    private static ID3D12Device CreateDevice(IDXGIFactory4 factory, out string name)
    {
        using var preference = factory.QueryInterfaceOrNull<IDXGIFactory6>();
        for (uint i = 0; ; i++)
        {
            IDXGIAdapter1? adapter = null;
            if (preference is not null)
            {
                if (preference.EnumAdapterByGpuPreference(i, GpuPreference.HighPerformance, out IDXGIAdapter1? preferred).Failure) break;
                adapter = preferred;
            }
            else if (factory.EnumAdapters1(i, out adapter).Failure)
                break;
            if (adapter is null) break;
            var description = adapter.Description1;
            if ((description.Flags & AdapterFlags.Software) != 0)
            {
                adapter.Dispose();
                continue;
            }
            if (Vortice.Direct3D12.D3D12.D3D12CreateDevice(adapter, FeatureLevel.Level_12_0, out ID3D12Device? device).Success && device is not null)
            {
                name = description.Description;
                adapter.Dispose();
                return device;
            }
            adapter.Dispose();
        }
        throw new NotSupportedException("No Direct3D 12 hardware adapter with feature level 12_0 was found.");
    }

    private static ID3D12RootSignature CreateRootSignature(ID3D12Device device)
    {
        var parameters = new[]
        {
            new RootParameter1(RootParameterType.ConstantBufferView, new RootDescriptor1(0, 0, RootDescriptorFlags.DataStaticWhileSetAtExecute), ShaderVisibility.All),
            new RootParameter1(new RootConstants(1, 0, 4), ShaderVisibility.All),
            new RootParameter1(RootParameterType.ConstantBufferView, new RootDescriptor1(2, 0, RootDescriptorFlags.DataStaticWhileSetAtExecute), ShaderVisibility.All),
            new RootParameter1(RootParameterType.ConstantBufferView, new RootDescriptor1(3, 0, RootDescriptorFlags.DataStaticWhileSetAtExecute), ShaderVisibility.All),
            new RootParameter1(RootParameterType.ConstantBufferView, new RootDescriptor1(4, 0, RootDescriptorFlags.DataStaticWhileSetAtExecute), ShaderVisibility.All),
        };
        var samplers = new[]
        {
            new StaticSamplerDescription(0, Filter.Anisotropic, TextureAddressMode.Wrap, TextureAddressMode.Wrap, TextureAddressMode.Wrap, 0f, 16, ComparisonFunction.Never, StaticBorderColor.OpaqueWhite, 0f, float.MaxValue),
            new StaticSamplerDescription(1, Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp, 0f, 1, ComparisonFunction.Never, StaticBorderColor.OpaqueWhite, 0f, float.MaxValue),
            new StaticSamplerDescription(2, Filter.MinMagMipPoint, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp, 0f, 1, ComparisonFunction.Never, StaticBorderColor.OpaqueWhite, 0f, float.MaxValue),
            new StaticSamplerDescription(3, Filter.ComparisonMinMagLinearMipPoint, TextureAddressMode.Border, TextureAddressMode.Border, TextureAddressMode.Border, 0f, 1, ComparisonFunction.LessEqual, StaticBorderColor.OpaqueWhite, 0f, float.MaxValue),
            new StaticSamplerDescription(4, Filter.MinMagMipLinear, TextureAddressMode.Wrap, TextureAddressMode.Wrap, TextureAddressMode.Wrap, 0f, 1, ComparisonFunction.Never, StaticBorderColor.OpaqueWhite, 0f, float.MaxValue),
        };
        var description = new RootSignatureDescription1(RootSignatureFlags.ConstantBufferViewShaderResourceViewUnorderedAccessViewHeapDirectlyIndexed, parameters, samplers);
        return device.CreateRootSignature(new VersionedRootSignatureDescription(description));
    }

    public ulong SignalGraphics()
    {
        GraphicsQueue.Signal(GraphicsFence, ++_graphicsValue);
        return _graphicsValue;
    }

    public ulong SignalCompute()
    {
        ComputeQueue.Signal(ComputeFence, ++_computeValue);
        return _computeValue;
    }

    public void WaitGraphics(ulong value)
    {
        if (GraphicsFence.CompletedValue >= value) return;
        GraphicsFence.SetEventOnCompletion(value, _fenceEvent);
        _fenceEvent.WaitOne();
    }

    public void WaitIdle()
    {
        WaitGraphics(SignalGraphics());
        ulong compute = SignalCompute();
        if (ComputeFence.CompletedValue < compute)
        {
            ComputeFence.SetEventOnCompletion(compute, _fenceEvent);
            _fenceEvent.WaitOne();
        }
        CollectRetired();
    }

    public int RetiredCount
    {
        get
        {
            lock (_retireLock) return _retired.Count;
        }
    }

    public void Retire(IDisposable? item)
    {
        if (item is null) return;
        lock (_retireLock)
            _retired.Add((_graphicsValue + 1, item));
    }

    public void CollectRetired()
    {
        ulong done = GraphicsFence.CompletedValue;
        lock (_retireLock)
        {
            for (int i = _retired.Count - 1; i >= 0; i--)
            {
                if (_retired[i].Fence > done) continue;
                _retired[i].Item.Dispose();
                _retired.RemoveAt(i);
            }
        }
    }

    public ID3D12Resource CreateBuffer(ulong size, HeapType heap, ResourceStates state, ResourceFlags flags = ResourceFlags.None) =>
        Device.CreateCommittedResource(new HeapProperties(heap), HeapFlags.None, ResourceDescription.Buffer(size, flags), state);

    public void Dispose()
    {
        try { WaitIdle(); } catch (SharpGen.Runtime.SharpGenException) { }
        lock (_retireLock)
        {
            foreach (var (_, item) in _retired) item.Dispose();
            _retired.Clear();
        }
        TextureHeap.Dispose();
        InfoQueue?.Dispose();
        RootSignature.Dispose();
        Resources.Dispose();
        Targets.Dispose();
        Depths.Dispose();
        GraphicsFence.Dispose();
        ComputeFence.Dispose();
        GraphicsQueue.Dispose();
        ComputeQueue.Dispose();
        Device.Dispose();
        Factory.Dispose();
        _fenceEvent.Dispose();
    }
}
