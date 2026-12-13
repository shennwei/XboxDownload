namespace XboxDownload.Web;

public sealed class LogEntry
{
    public long Id { get; init; }
    public DateTime Time { get; init; }
    public string Category { get; init; } = "";
    public string Message { get; init; } = "";
    public string Client { get; init; } = "";
}

public sealed class LogStore
{
    private const int MaxEntries = 2000;
    private readonly object _gate = new();
    private readonly Queue<LogEntry> _items = new();
    private long _nextId;

    public long LastId
    {
        get { lock (_gate) return _nextId; }
    }

    public void Add(string category, string message, string? client = null)
    {
        var entry = new LogEntry
        {
            Id = Interlocked.Increment(ref _nextId),
            Time = DateTime.Now,
            Category = category,
            Message = message,
            Client = client ?? ""
        };

        lock (_gate)
        {
            _items.Enqueue(entry);
            while (_items.Count > MaxEntries) _items.Dequeue();
        }

        Console.WriteLine($"[{entry.Time:HH:mm:ss}] [{category}] {message}{(string.IsNullOrEmpty(entry.Client) ? "" : $" ({entry.Client})")}");
    }

    public List<LogEntry> GetAfter(long afterId, int limit = 300)
    {
        lock (_gate)
            return _items.Where(x => x.Id > afterId).TakeLast(limit).ToList();
    }

    public void Clear()
    {
        lock (_gate) _items.Clear();
    }
}

public sealed class LinkEntry
{
    public string Url { get; set; } = "";
    public int Hits { get; set; } = 1;
    public DateTime FirstSeen { get; set; } = DateTime.Now;
    public DateTime LastSeen { get; set; } = DateTime.Now;
}

public sealed class LinkStore
{
    private const int MaxEntries = 500;
    private readonly object _gate = new();
    private readonly Dictionary<string, LinkEntry> _map = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _order = [];

    public int Count
    {
        get { lock (_gate) return _map.Count; }
    }

    public void Add(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;

        lock (_gate)
        {
            if (_map.TryGetValue(url, out var existing))
            {
                existing.Hits++;
                existing.LastSeen = DateTime.Now;
                return;
            }

            _map[url] = new LinkEntry { Url = url };
            _order.Add(url);

            while (_order.Count > MaxEntries)
            {
                var oldest = _order[0];
                _order.RemoveAt(0);
                _map.Remove(oldest);
            }
        }
    }

    public List<LinkEntry> Snapshot()
    {
        lock (_gate)
            return _order.Select(x => _map[x]).Reverse().ToList();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _order.Clear();
        }
    }
}
