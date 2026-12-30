namespace App.Ui.Logic;

/// <summary>
/// Decides what stays in a cache of limited size. Used for textures: every entry has a cost in bytes, the least
/// recently used ones go first, and pinned entries (what is on screen right now) never go.
/// </summary>
public sealed class LruBudget<TKey>(long capacity) where TKey : notnull
{
    private readonly LinkedList<(TKey Key, long Cost)> _order = new();
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, long Cost)>> _nodes = [];

    public long Capacity { get; set; } = capacity;
    public long Used { get; private set; }
    public int Count => _nodes.Count;

    public bool Contains(TKey key) => _nodes.ContainsKey(key);

    /// <summary>Marks an entry as just used. False when it is not in the cache.</summary>
    public bool Touch(TKey key)
    {
        if (!_nodes.TryGetValue(key, out var node)) return false;
        _order.Remove(node);
        _order.AddFirst(node);
        return true;
    }

    /// <summary>Adds or replaces an entry and returns what has to go to make room for it.</summary>
    public IReadOnlyList<TKey> Add(TKey key, long cost, Func<TKey, bool>? pinned = null)
    {
        Remove(key);
        _nodes[key] = _order.AddFirst((key, cost));
        Used += cost;
        return Trim(pinned, keep: key);
    }

    public bool Remove(TKey key)
    {
        if (!_nodes.Remove(key, out var node)) return false;
        Used -= node.Value.Cost;
        _order.Remove(node);
        return true;
    }

    /// <summary>Evicts down to the capacity, oldest first. Pinned entries stay even if that leaves the cache over its size.</summary>
    public IReadOnlyList<TKey> Trim(Func<TKey, bool>? pinned = null, TKey? keep = default)
    {
        List<TKey>? evicted = null;
        var node = _order.Last;
        while (Used > Capacity && node is not null)
        {
            var previous = node.Previous;
            var key = node.Value.Key;
            if (!(keep is not null && EqualityComparer<TKey>.Default.Equals(key, keep)) && pinned?.Invoke(key) != true)
            {
                Remove(key);
                (evicted ??= []).Add(key);
            }
            node = previous;
        }
        return (IReadOnlyList<TKey>?)evicted ?? [];
    }

    /// <summary>Removes everything that matches, whatever its age. Used to give memory back while a game runs.</summary>
    public IReadOnlyList<TKey> RemoveWhere(Func<TKey, bool> match)
    {
        var gone = _nodes.Keys.Where(match).ToList();
        foreach (var key in gone) Remove(key);
        return gone;
    }
}
