/* RAGEFORGE - GPU Profiler */

using System.Runtime.InteropServices;
using Vortice.Direct3D12;

namespace RageForge.Render.D3D12;

public readonly record struct PassTime(string Name, double Milliseconds);

public sealed unsafe class GpuProfiler : IDisposable
{
    private const int MaxScopes = 48;
    private const int QueriesPerFrame = MaxScopes * 2;

    private readonly ID3D12QueryHeap _heap;
    private readonly ID3D12Resource _readback;
    private readonly double _ticksToMs;
    private readonly List<(string Name, int Begin, int End)>[] _scopes = new List<(string, int, int)>[GraphicsDevice.FrameCount];
    private readonly int[] _used = new int[GraphicsDevice.FrameCount];
    private readonly bool[] _resolved = new bool[GraphicsDevice.FrameCount];
    private readonly Stack<int> _open = new();
    private int _slot;

    public GpuProfiler(GraphicsDevice device)
    {
        _heap = device.Device.CreateQueryHeap<ID3D12QueryHeap>(new QueryHeapDescription(QueryHeapType.Timestamp, QueriesPerFrame * GraphicsDevice.FrameCount));
        _heap.Name = "RageForge timestamps";
        _readback = device.CreateBuffer((ulong)QueriesPerFrame * GraphicsDevice.FrameCount * sizeof(ulong), HeapType.Readback, ResourceStates.CopyDest);
        _readback.Name = "RageForge timestamp readback";
        device.GraphicsQueue.GetTimestampFrequency(out ulong frequency);
        _ticksToMs = frequency == 0 ? 0 : 1000.0 / frequency;
        for (int i = 0; i < _scopes.Length; i++) _scopes[i] = [];
    }

    public double FrameMilliseconds { get; private set; }

    public IReadOnlyList<PassTime> Passes { get; private set; } = [];

    public void Collect(int slot)
    {
        if (!_resolved[slot]) return;
        _resolved[slot] = false;
        var scopes = _scopes[slot];
        if (scopes.Count == 0 || _ticksToMs == 0) return;
        void* mapped;
        var range = new Vortice.Direct3D12.Range((nuint)(slot * QueriesPerFrame * sizeof(ulong)), (nuint)((slot + 1) * QueriesPerFrame * sizeof(ulong)));
        _readback.Map(0, range, &mapped).CheckError();
        var stamps = new ReadOnlySpan<ulong>((ulong*)mapped + slot * QueriesPerFrame, QueriesPerFrame);
        var passes = new List<PassTime>(scopes.Count);
        ulong first = ulong.MaxValue, last = 0;
        foreach (var (name, begin, end) in scopes)
        {
            if (end < 0) continue;
            ulong a = stamps[begin], b = stamps[end];
            if (b < a) continue;
            first = Math.Min(first, a);
            last = Math.Max(last, b);
            passes.Add(new PassTime(name, (b - a) * _ticksToMs));
        }
        _readback.Unmap(0, new Vortice.Direct3D12.Range(0, 0));
        Passes = passes;
        FrameMilliseconds = last > first ? (last - first) * _ticksToMs : 0;
    }

    public void Begin(int slot)
    {
        _slot = slot;
        _scopes[slot].Clear();
        _used[slot] = 0;
        _open.Clear();
    }

    public void Push(ID3D12GraphicsCommandList list, string name)
    {
        Marker.Begin(list, name);
        if (_used[_slot] + 2 > QueriesPerFrame)
        {
            _open.Push(-1);
            return;
        }
        int index = _used[_slot]++;
        list.EndQuery(_heap, QueryType.Timestamp, (uint)(_slot * QueriesPerFrame + index));
        _scopes[_slot].Add((name, index, -1));
        _open.Push(_scopes[_slot].Count - 1);
    }

    public void Pop(ID3D12GraphicsCommandList list)
    {
        Marker.End(list);
        if (_open.Count == 0) return;
        int scope = _open.Pop();
        if (scope < 0) return;
        int index = _used[_slot]++;
        list.EndQuery(_heap, QueryType.Timestamp, (uint)(_slot * QueriesPerFrame + index));
        var s = _scopes[_slot][scope];
        _scopes[_slot][scope] = (s.Name, s.Begin, index);
    }

    public void Resolve(ID3D12GraphicsCommandList list)
    {
        while (_open.Count > 0) Pop(list);
        int count = _used[_slot];
        if (count == 0) return;
        list.ResolveQueryData(_heap, QueryType.Timestamp, (uint)(_slot * QueriesPerFrame), (uint)count, _readback, (ulong)(_slot * QueriesPerFrame * sizeof(ulong)));
        _resolved[_slot] = true;
    }

    public void Dispose()
    {
        _heap.Dispose();
        _readback.Dispose();
    }
}

public static class Marker
{
    public static void Begin(ID3D12GraphicsCommandList list, string name) => list.BeginEvent(name);

    public static void End(ID3D12GraphicsCommandList list) => list.EndEvent();

    public static void Set(ID3D12GraphicsCommandList list, string name) => list.SetMarker(name);
}
