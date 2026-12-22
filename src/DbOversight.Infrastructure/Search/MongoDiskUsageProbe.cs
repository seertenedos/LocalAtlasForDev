using DbOversight.Core.Metrics;
using DbOversight.Core.Ports;
using MongoDB.Bson;
using MongoDB.Driver;

namespace DbOversight.Infrastructure.Search;

/// <summary>
/// Disk usage of the filesystem holding mongod's data, from dbStats fsUsedSize and fsTotalSize.
/// In atlas-local the mongot data volume sits on the same Docker disk, which is what fills up.
/// </summary>
public sealed class MongoDiskUsageProbe(IMongoClient client) : IDiskSpaceProbe
{
    public async Task<DiskUsage?> ReadAsync(CancellationToken ct)
    {
        var stats = await client.GetDatabase("admin")
            .RunCommandAsync<BsonDocument>(new BsonDocument("dbStats", 1), cancellationToken: ct);
        return FromDbStats(stats);
    }

    public static DiskUsage? FromDbStats(BsonDocument stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        if (!stats.TryGetValue("fsUsedSize", out var used) || !used.IsNumeric
            || !stats.TryGetValue("fsTotalSize", out var total) || !total.IsNumeric)
        {
            return null;
        }
        var totalBytes = total.ToInt64();
        if (totalBytes <= 0)
        {
            return null;
        }
        return new DiskUsage(totalBytes, totalBytes - used.ToInt64());
    }
}
