using DbOversight.Core.Metrics;
using DbOversight.Core.Ports;
using DbOversight.Core.Queries;

namespace DbOversight.Core.Resources;

/// <summary>
/// One pass reads mongod (serverStatus, dbStats per user database) and mongot (its Prometheus metrics).
/// Each source fails on its own: a down mongot never hides mongod's figures, and the reason is kept.
/// </summary>
public sealed class ResourceUsageMonitor(
    IMongoAdmin mongo,
    IMongotClient mongot,
    IMetricHistory history,
    TimeProvider clock)
{
    private volatile ResourceUsage? _latest;

    public ResourceUsage? Latest => _latest;

    public async Task CollectOnceAsync(CancellationToken ct)
    {
        var at = clock.GetUtcNow();
        var problems = new List<string>();

        MongodMemory? memory = null;
        try
        {
            memory = MongodMemoryReader.FromServerStatus(await mongo.GetServerStatusAsync(ct));
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            problems.Add($"Could not read MongoDB memory: {e.Message}");
        }

        List<DatabaseSize>? databases = null;
        try
        {
            var names = (await mongo.ListDatabasesAsync(ct)).Where(n => !UserDatabases.IsSystem(n)).Order(StringComparer.Ordinal);
            databases = [];
            foreach (var name in names)
            {
                try
                {
                    databases.Add(DatabaseSizeReader.FromDbStats(name, await mongo.GetDbStatsAsync(name, ct)));
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    // A database dropped since listDatabases, say. The others still count.
                    problems.Add($"Could not read the size of database {name}: {e.Message}");
                }
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            problems.Add($"Could not list MongoDB databases: {e.Message}");
        }

        MongotResources? search = null;
        try
        {
            search = MongotResourceReader.FromSamples(await mongot.GetMetricsAsync(ct));
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            problems.Add($"Could not read search (mongot) figures: {e.Message}");
        }

        var usage = new ResourceUsage(at, memory, databases, search, problems);
        Record(usage);
        _latest = usage;
    }

    private void Record(ResourceUsage u)
    {
        var batch = new Dictionary<string, double>();
        void Add(string series, long? value)
        {
            if (value is { } v) batch[series] = v;
        }
        Add(ResourceSeries.MongodResidentBytes, u.MongodMemory?.ResidentBytes);
        Add(ResourceSeries.MongotResidentBytes, u.Mongot?.Memory.ResidentBytes);
        Add(ResourceSeries.MongodOnDiskBytes, u.UserOnDiskBytes);
        Add(ResourceSeries.MongotIndexBytes, u.Mongot?.IndexFilesBytes);
        if (batch.Count > 0)
        {
            history.RecordBatch(batch);
        }
    }
}
