/* RAGEFORGE - Free List */

namespace RageForge.Render.D3D12;

internal sealed class FreeList(ulong size)
{
    private readonly List<(ulong Offset, ulong Size)> _free = [(0, size)];

    public ulong Size { get; } = size;
    public ulong Used { get; private set; }

    public bool TryPlace(ulong size, ulong alignment, out ulong offset)
    {
        for (int i = 0; i < _free.Count; i++)
        {
            var (start, length) = _free[i];
            ulong aligned = (start + alignment - 1) / alignment * alignment;
            ulong pad = aligned - start;
            if (length < pad + size) continue;
            _free.RemoveAt(i);
            if (pad > 0) _free.Insert(i++, (start, pad));
            ulong tail = length - pad - size;
            if (tail > 0) _free.Insert(i, (aligned + size, tail));
            Used += size;
            offset = aligned;
            return true;
        }
        offset = 0;
        return false;
    }

    public void Release(ulong offset, ulong size)
    {
        int at = 0;
        while (at < _free.Count && _free[at].Offset < offset) at++;
        _free.Insert(at, (offset, size));
        if (at + 1 < _free.Count && _free[at].Offset + _free[at].Size == _free[at + 1].Offset)
        {
            _free[at] = (_free[at].Offset, _free[at].Size + _free[at + 1].Size);
            _free.RemoveAt(at + 1);
        }
        if (at > 0 && _free[at - 1].Offset + _free[at - 1].Size == _free[at].Offset)
        {
            _free[at - 1] = (_free[at - 1].Offset, _free[at - 1].Size + _free[at].Size);
            _free.RemoveAt(at);
        }
        Used -= size;
    }
}
