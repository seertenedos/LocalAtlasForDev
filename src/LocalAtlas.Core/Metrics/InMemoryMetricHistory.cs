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

    public void Record(string series, double value)
    {
        ArgumentException.ThrowIfNullOrEmpty(series);
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            if (!_series.TryGetValue(series, out var list))
            {
                _series[series] = list = new LinkedList<MetricPoint>();
            }
            list.AddLast(new MetricPoint(now, value));
            var cutoff = now - _retention;
            while (list.First is { } first && first.Value.Timestamp < cutoff)
            {
                list.RemoveFirst();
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
