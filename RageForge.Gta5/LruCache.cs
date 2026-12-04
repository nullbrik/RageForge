/* RAGEFORGE - LRU Cache */

namespace RageForge.Gta5;

public sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private sealed class Entry(TKey key, Lazy<TValue> value)
    {
        public TKey Key { get; } = key;
        public Lazy<TValue> Value { get; } = value;
        public long Weight { get; set; }
    }

    private readonly long _capacity;
    private readonly Func<TValue, long> _weight;
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map;
    private readonly LinkedList<Entry> _order = new();
    private readonly Lock _gate = new();
    private long _total;

    public LruCache(long capacity, Func<TValue, long>? weight = null, IEqualityComparer<TKey>? comparer = null)
    {
        _capacity = Math.Max(1, capacity);
        _weight = weight ?? (_ => 1);
        _map = new Dictionary<TKey, LinkedListNode<Entry>>(comparer);
    }

    public int Count
    {
        get
        {
            lock (_gate)
                return _map.Count;
        }
    }

    public long Weight
    {
        get
        {
            lock (_gate)
                return _total;
        }
    }

    public TValue GetOrAdd(TKey key, Func<TKey, TValue> factory)
    {
        LinkedListNode<Entry> node;
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var found))
            {
                node = found;
                _order.Remove(node);
                _order.AddFirst(node);
            }
            else
            {
                node = new LinkedListNode<Entry>(new Entry(key, new Lazy<TValue>(() => factory(key))));
                _map[key] = node;
                _order.AddFirst(node);
            }
        }
        TValue value;
        try
        {
            value = node.Value.Value.Value;
        }
        catch
        {
            lock (_gate)
            {
                if (node.List is not null && node.Value.Weight == 0)
                {
                    _order.Remove(node);
                    _map.Remove(key);
                }
            }
            throw;
        }
        if (node.Value.Weight != 0) return value;
        long weight = Math.Max(1, _weight(value));
        lock (_gate)
        {
            if (node.Value.Weight == 0 && node.List is not null)
            {
                node.Value.Weight = weight;
                _total += weight;
                Trim(node);
            }
        }
        return value;
    }

    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _order.Clear();
            _total = 0;
        }
    }

    private void Trim(LinkedListNode<Entry> keep)
    {
        var node = _order.Last;
        while (_total > _capacity && node is not null)
        {
            var previous = node.Previous;
            if (node != keep && node.Value.Weight > 0)
            {
                _order.Remove(node);
                _map.Remove(node.Value.Key);
                _total -= node.Value.Weight;
            }
            node = previous;
        }
    }
}
