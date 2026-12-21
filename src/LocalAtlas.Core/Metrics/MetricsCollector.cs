using LocalAtlas.Core.Models;
using LocalAtlas.Core.Ports;

namespace LocalAtlas.Core.Metrics;

public sealed record MetricsSnapshot(DateTimeOffset At, MongotReadiness Readiness, DiskAssessmentResult? Disk);

/// <summary>One polling pass: reads mongot and disk, turns counters into rates, appends to history.</summary>
public sealed class MetricsCollector
{
    /// <summary>Upper bound on mongot series kept, so a chatty exporter cannot grow memory without limit.</summary>
    public const int MaxMongotSeries = 300;

    private readonly IMongotClient _mongot;
    private readonly IDiskSpaceProbe _disk;
    private readonly IMetricHistory _history;
    private readonly TimeProvider _clock;
    private readonly CounterRateTracker _rates = new();
    private readonly HashSet<string> _admitted = new();
    private volatile MetricsSnapshot? _latest;

    /// <summary>Metric names the Overview charts; recorded before anything else so the cap never drops them.</summary>
    public static readonly string[] PriorityNames =
        ["jvm_memory_used_bytes", "process_cpu_usage", "jvm_threads_live", "jvm_gc_pause_seconds_count"];

    public MetricsCollector(IMongotClient mongot, IDiskSpaceProbe disk, IMetricHistory history, TimeProvider clock)
    {
        _mongot = mongot;
        _disk = disk;
        _history = history;
        _clock = clock;
    }

    public MetricsSnapshot? Latest => _latest;

    public async Task CollectOnceAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var readiness = await _mongot.GetReadinessAsync(ct);
        var batch = new Dictionary<string, double>
        {
            [MetricNames.MongotReady] = readiness == MongotReadiness.Ready ? 1 : 0
        };

        DiskAssessmentResult? assessment = null;
        if (await _disk.ReadAsync(ct) is { } usage)
        {
            batch[MetricNames.DiskFreeBytes] = usage.FreeBytes;
            batch[MetricNames.DiskUsedPercent] = usage.UsedPercent;
            assessment = DiskAssessment.Evaluate(usage);
        }

        if (readiness != MongotReadiness.Unreachable)
        {
            await AddMongotMetricsAsync(batch, now, ct);
        }
        _history.RecordBatch(batch);
        _latest = new MetricsSnapshot(now, readiness, assessment);
    }

    private async Task AddMongotMetricsAsync(Dictionary<string, double> batch, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<MetricSample> samples;
        try
        {
            samples = await _mongot.GetMetricsAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return; // Metrics are best effort; readiness and disk are already recorded.
        }

        // Priority names first; a series, once admitted, keeps being recorded, and new ones are
        // admitted only while there is room. This bounds history and rate-tracker memory.
        foreach (var sample in samples.OrderBy(s => Array.IndexOf(PriorityNames, s.Name) is var i && i < 0 ? int.MaxValue : i))
        {
            if (!double.IsFinite(sample.Value))
            {
                continue;
            }
            var key = MetricNames.MongotPrefix + SeriesNaming.KeyFor(sample);
            if (!_admitted.Contains(key))
            {
                if (_admitted.Count >= MaxMongotSeries)
                {
                    continue;
                }
                _admitted.Add(key);
            }
            if (SeriesNaming.IsCounter(sample.Name))
            {
                if (_rates.Observe(key, now, sample.Value) is { } rate)
                {
                    batch[key + "/s"] = rate;
                }
            }
            else
            {
                batch[key] = sample.Value;
            }
        }
    }
}
