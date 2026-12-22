using DbOversight.Core.Ports;
using MongoDB.Bson;
using MongoDB.Bson.IO;

namespace DbOversight.Core.Queries;

/// <summary>When the profiler was last read, and the error text if the last read failed.</summary>
public sealed record SlowQueryMonitorStatus(DateTimeOffset? LastSuccess, string? LastError);

/// <summary>
/// Drains new profiler entries from every user database into the <see cref="SlowQueryLog"/>.
/// Call <see cref="PollAsync"/> every few seconds, from one caller at a time.
/// </summary>
public sealed class SlowQueryMonitor(IMongoAdmin admin, SlowQueryLog log, TimeProvider time, int batchSize = 1000)
{
    private const int MaxRoundsPerPoll = 20;
    private static readonly JsonWriterSettings RelaxedJson = new() { OutputMode = JsonOutputMode.RelaxedExtendedJson };

    /// <summary>How far one database's profiler has been read, and the entries already taken at that exact time.</summary>
    private sealed class Watermark
    {
        public DateTimeOffset? Newest;
        public HashSet<string> SeenAtNewest { get; } = [];
    }

    private readonly Dictionary<string, Watermark> _watermarks = [];

    public SlowQueryMonitorStatus Status { get; private set; } = new(null, null);

    public SlowQueryReport Snapshot(bool includeInternal = false) => log.Snapshot(includeInternal);

    /// <summary>Forgets the totals so far. Entries already read are not read again.</summary>
    public void Clear() => log.Clear();

    public async Task PollAsync(CancellationToken ct)
    {
        try
        {
            foreach (var database in await admin.ListDatabasesAsync(ct))
            {
                if (UserDatabases.IsSystem(database)) continue;
                await DrainAsync(database, ct);
            }
            Status = new SlowQueryMonitorStatus(time.GetUtcNow(), null);
        }
        catch (MongoAdminException ex)
        {
            // The database may be starting or stopped. The page shows this text and the next poll tries again.
            Status = Status with { LastError = ex.Message };
        }
    }

    private async Task DrainAsync(string database, CancellationToken ct)
    {
        if (!_watermarks.TryGetValue(database, out var mark)) _watermarks[database] = mark = new Watermark();

        for (var round = 0; round < MaxRoundsPerPoll; round++)
        {
            // The read includes the boundary time, because several entries can share one millisecond.
            var entries = await admin.ReadProfileAsync(database, mark.Newest, batchSize, ct);
            var added = 0;
            foreach (var entry in entries)
            {
                var json = entry.ToJson(RelaxedJson);
                DateTimeOffset? ts = entry.TryGetValue("ts", out var value) && value.IsValidDateTime ? value.ToUniversalTime() : null;
                if (ts is null) continue;
                if (ts == mark.Newest && !mark.SeenAtNewest.Add(json)) continue;
                if (mark.Newest is null || ts > mark.Newest)
                {
                    mark.Newest = ts;
                    mark.SeenAtNewest.Clear();
                    mark.SeenAtNewest.Add(json);
                }
                else if (ts < mark.Newest)
                {
                    continue;
                }

                added++;
                if (ProfileEntryParser.Parse(json) is { } op) log.Add(op);
            }
            if (entries.Count < batchSize || added == 0) return;
        }
    }
}
