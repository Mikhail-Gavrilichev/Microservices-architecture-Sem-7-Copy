namespace GameFormsService.Services;

/// <summary>Потокобезопасный LRU-кэш документов печати. Ключ — идентификатор комплекта.</summary>
public sealed class BoundedPrintCache<T> where T : class
{
    private readonly int capacity;
    private readonly object sync = new();
    private readonly Dictionary<int, LinkedListNode<(int Key, T Value)>> entries = new();
    private readonly LinkedList<(int Key, T Value)> order = new();
    private readonly Dictionary<int, long> versions = new();
    private long nextVersion = 1;
    private long clearVersion;

    public BoundedPrintCache(int capacity = 128)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        this.capacity = capacity;
    }

    public int Count
    {
        get { lock (sync) return entries.Count; }
    }

    private long CurrentVersionUnsafe(int key) =>
        versions.TryGetValue(key, out var version) ? version : clearVersion;

    public bool TryGet(int key, out T? value) => TryGet(key, out value, out _);

    public bool TryGet(int key, out T? value, out long version)
    {
        lock (sync)
        {
            version = CurrentVersionUnsafe(key);
            if (!entries.TryGetValue(key, out var node))
            {
                value = null;
                return false;
            }
            order.Remove(node);
            order.AddFirst(node);
            value = node.Value.Value;
            return true;
        }
    }

    public void Set(int key, T value)
    {
        lock (sync)
        {
            SetUnsafe(key, value);
        }
    }

    public bool TrySet(int key, long expectedVersion, T value)
    {
        lock (sync)
        {
            if (CurrentVersionUnsafe(key) != expectedVersion)
                return false;
            SetUnsafe(key, value);
            return true;
        }
    }

    private void SetUnsafe(int key, T value)
    {
        if (entries.TryGetValue(key, out var existing))
        {
            order.Remove(existing);
            entries.Remove(key);
        }
        var node = new LinkedListNode<(int Key, T Value)>((key, value));
        order.AddFirst(node);
        entries[key] = node;
        while (entries.Count > capacity && order.Last is { } last)
        {
            order.RemoveLast();
            entries.Remove(last.Value.Key);
        }
    }

    public void Invalidate(int key)
    {
        lock (sync)
        {
            versions[key] = nextVersion++;
            if (!entries.Remove(key, out var node)) return;
            order.Remove(node);
        }
    }

    public void Clear()
    {
        lock (sync)
        {
            clearVersion = nextVersion++;
            versions.Clear();
            entries.Clear();
            order.Clear();
        }
    }
}
