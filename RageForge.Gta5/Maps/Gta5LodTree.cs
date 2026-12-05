/* RAGEFORGE - GTA V LOD Tree */

using System.Numerics;

namespace RageForge.Gta5.Maps;

public readonly record struct Gta5LodNode(int Id, int Parent, Vector3 Position, float LodDistance, float ChildLodDistance, int ChildCount)
{
    public static Gta5LodNode From(int id, int parent, Gta5MapEntity e, float archetypeLodDistance) =>
        From(id, parent, e.Position, e.LodDistance, e.ChildLodDistance, e.ChildCount, archetypeLodDistance);

    public static Gta5LodNode From(int id, int parent, RageForge.Rage.World.Placement p, float archetypeLodDistance) =>
        From(id, parent, p.Position, p.LodDistance, p.ChildLodDistance, p.ChildCount, archetypeLodDistance);

    private static Gta5LodNode From(int id, int parent, Vector3 position, float lodDistance, float childLodDistance, int children, float archetypeLodDistance)
    {
        float lod = lodDistance > 0 ? lodDistance : archetypeLodDistance;
        float child = childLodDistance < 0 ? lod * 0.5f : childLodDistance;
        return new Gta5LodNode(id, parent, position, lod, child, children);
    }
}

public sealed class Gta5LodTree
{
    public const int Width = 4096;

    private readonly object _gate = new();
    private readonly byte[] _visible;
    private readonly Dictionary<int, (Gta5LodNode Node, int Refs)> _nodes = [];
    private readonly Dictionary<int, HashSet<int>> _children = [];
    private List<int> _shown = [];
    private List<int> _next = [];
    private int _dirtyFirst = int.MaxValue, _dirtyLast = -1;
    private bool _changed = true;
    private Vector3 _lastEye = new(float.NaN);

    public Gta5LodTree(int count)
    {
        Rows = Math.Max(1, (count + Width - 1) / Width);
        _visible = new byte[Rows * Width];
    }

    public int Rows { get; }

    public int Version { get; private set; }

    public bool AnyVisible(int[] ids)
    {
        foreach (int id in ids)
            if (id < 0 || id >= _visible.Length || _visible[id] != 0) return true;
        return false;
    }

    public byte[] Visible => _visible;

    public int Count
    {
        get
        {
            lock (_gate) return _nodes.Count;
        }
    }

    public int Shown
    {
        get
        {
            lock (_gate) return _shown.Count;
        }
    }

    public void Add(IEnumerable<Gta5LodNode> nodes)
    {
        lock (_gate)
        {
            foreach (var n in nodes)
            {
                if (n.Id < 0 || n.Id >= _visible.Length) continue;
                if (_nodes.TryGetValue(n.Id, out var known))
                {
                    _nodes[n.Id] = (known.Node, known.Refs + 1);
                    continue;
                }
                _nodes[n.Id] = (n, 1);
                if (n.Parent >= 0)
                {
                    if (!_children.TryGetValue(n.Parent, out var set))
                        _children[n.Parent] = set = [];
                    set.Add(n.Id);
                }
            }
            _changed = true;
        }
    }

    public void Remove(IEnumerable<int> ids)
    {
        lock (_gate)
        {
            foreach (int id in ids)
            {
                if (!_nodes.TryGetValue(id, out var known)) continue;
                if (known.Refs > 1)
                {
                    _nodes[id] = (known.Node, known.Refs - 1);
                    continue;
                }
                _nodes.Remove(id);
                if (known.Node.Parent >= 0 && _children.TryGetValue(known.Node.Parent, out var set))
                {
                    set.Remove(id);
                    if (set.Count == 0) _children.Remove(known.Node.Parent);
                }
            }
            _changed = true;
        }
    }

    public bool Update(Vector3 eye, float moveThreshold = 2f)
    {
        lock (_gate)
        {
            if (!_changed && Vector3.Distance(eye, _lastEye) < moveThreshold) return false;
            _changed = false;
            _lastEye = eye;
            _next.Clear();
            foreach (var (node, _) in _nodes.Values)
                if (node.Parent < 0 && Vector3.Distance(node.Position, eye) <= node.LodDistance)
                    Visit(node, eye);
            foreach (int id in _next)
                if (_visible[id] == 1) _visible[id] = 2;
            foreach (int id in _shown)
                if (_visible[id] == 1) Set(id, 0);
            foreach (int id in _next)
            {
                if (_visible[id] == 2) _visible[id] = 1;
                else Set(id, 1);
            }
            (_shown, _next) = (_next, _shown);
            if (_dirtyLast >= 0) Version++;
            return _dirtyLast >= 0;
        }
    }

    public (int FirstRow, int Rows)? TakeDirty()
    {
        lock (_gate)
        {
            if (_dirtyLast < 0) return null;
            int first = _dirtyFirst / Width, last = _dirtyLast / Width;
            _dirtyFirst = int.MaxValue;
            _dirtyLast = -1;
            return (first, last - first + 1);
        }
    }

    private void Visit(Gta5LodNode node, Vector3 eye)
    {
        if (SwitchToChildren(node, eye, out var children))
        {
            foreach (int child in children)
                Visit(_nodes[child].Node, eye);
            return;
        }
        _next.Add(node.Id);
    }

    private bool SwitchToChildren(Gta5LodNode node, Vector3 eye, out HashSet<int> children)
    {
        if (node.ChildCount <= 0 || !_children.TryGetValue(node.Id, out children!) || children.Count < node.ChildCount)
        {
            children = null!;
            return false;
        }
        if (Vector3.Distance(node.Position, eye) <= node.ChildLodDistance) return true;
        foreach (int child in children)
        {
            var c = _nodes[child].Node;
            if (Vector3.Distance(c.Position, eye) <= c.LodDistance) return true;
        }
        return false;
    }

    private void Set(int id, byte value)
    {
        if (_visible[id] == value) return;
        _visible[id] = value;
        if (id < _dirtyFirst) _dirtyFirst = id;
        if (id > _dirtyLast) _dirtyLast = id;
    }
}
