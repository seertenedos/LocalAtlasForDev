namespace DbOversight.Core.Metrics;

/// <summary>Turns cumulative counters into per-second rates, following the Prometheus reset convention.</summary>
public sealed class CounterRateTracker
{
    private readonly Dictionary<string, (DateTimeOffset At, double Value)> _last = new();

    /// <summary>Returns the rate since the previous observation of this series, or null when there is none yet.</summary>
    public double? Observe(string series, DateTimeOffset at, double value)
    {
        if (!double.IsFinite(value))
        {
            return null;
        }
        if (!_last.TryGetValue(series, out var prev))
        {
            _last[series] = (at, value);
            return null;
        }
        var seconds = (at - prev.At).TotalSeconds;
        if (seconds <= 0)
        {
            return null;
        }
        // A drop means the counter restarted (mongot restarted), so everything counted so far is new.
        var increase = value >= prev.Value ? value - prev.Value : value;
        _last[series] = (at, value);
        return increase / seconds;
    }
}
