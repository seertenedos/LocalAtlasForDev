using LocalAtlas.Core.Ports;

namespace LocalAtlas.Core.Metrics;

/// <summary>Thread-safe in-memory history with time-based retention.</summary>
public sealed class InMemoryMetricHistory : IMetricHistory
{
    private readonly TimeSpan _retention;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, LinkedList<MetricPoint>> _series = new();

    public InMemoryMetricHistory(TimeSpan retention, TimeProvider clock)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(retention, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(clock);
        _retention = retention;
        _clock = clock;
    }

    public IReadOnlyCollection<string> SeriesNames
    {
        get
        {
            lock (_gate)
            {
                Prune(_clock.GetUtcNow() - _retention);
                return _series.Keys.Order(StringComparer.Ordinal).ToArray();
            }
        }
    }

    public void Record(string series, double value) => RecordBatch([new(series, value)]);

    public void RecordBatch(IEnumerable<KeyValuePair<string, double>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var batch = values.ToArray();
        foreach (var (series, _) in batch)
        {
            ArgumentException.ThrowIfNullOrEmpty(series, nameof(values));
        }
        var now = _clock.GetUtcNow();
        var cutoff = now - _retention;
        lock (_gate)
        {
            foreach (var (series, value) in batch)
            {
                if (!_series.TryGetValue(series, out var list))
                {
                    _series[series] = list = new LinkedList<MetricPoint>();
                }
                list.AddLast(new MetricPoint(now, value));
                while (list.First is { } first && first.Value.Timestamp < cutoff)
                {
                    list.RemoveFirst();
                }
            }
        }
    }

    public IReadOnlyList<MetricPoint> Query(string series, DateTimeOffset since)
    {
        lock (_gate)
        {
            Prune(_clock.GetUtcNow() - _retention);
            return _series.TryGetValue(series, out var list)
                ? list.Where(p => p.Timestamp >= since).ToArray()
                : [];
        }
    }

    // Caller holds the gate. Drops expired points, and series left with none.
    private void Prune(DateTimeOffset cutoff)
    {
        foreach (var (name, list) in _series.ToArray())
        {
            while (list.First is { } first && first.Value.Timestamp < cutoff)
            {
                list.RemoveFirst();
            }
            if (list.Count == 0)
            {
                _series.Remove(name);
            }
        }
    }
}
