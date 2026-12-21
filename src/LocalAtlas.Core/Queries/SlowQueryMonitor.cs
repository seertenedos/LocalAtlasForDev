using System.Text.Json;
using System.Text.Json.Nodes;
using LocalAtlas.Core.Ports;

namespace LocalAtlas.Core.Queries;

/// <summary>When the profiler was last read, and the error text if the last read failed.</summary>
public sealed record SlowQueryMonitorStatus(DateTimeOffset? LastSuccess, string? LastError);

/// <summary>Drains new profiler entries into the <see cref="SlowQueryLog"/>. Call <see cref="PollAsync"/> every few seconds.</summary>
public sealed class SlowQueryMonitor(IQueryProfileSource source, SlowQueryLog log, TimeProvider time)
{
    private DateTimeOffset? _newestSeen;

    public SlowQueryMonitorStatus Status { get; private set; } = new(null, null);

    public SlowQueryLog Log => log;

    public async Task PollAsync(CancellationToken ct)
    {
        IReadOnlyList<string> entries;
        try
        {
            entries = await source.ReadEntriesAsync(_newestSeen, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The database may be starting or stopped. The page shows this text and the next poll tries again.
            Status = Status with { LastError = ex.Message };
            return;
        }

        foreach (var json in entries)
        {
            var op = ProfileEntryParser.Parse(json);
            if (op is not null) log.Add(op);
            var ts = op?.Timestamp ?? TimestampOf(json);
            if (ts is not null && (_newestSeen is null || ts > _newestSeen)) _newestSeen = ts;
        }
        Status = new SlowQueryMonitorStatus(time.GetUtcNow(), null);
    }

    /// <summary>The time of an entry the parser ignored, so the next poll does not read it again.</summary>
    private static DateTimeOffset? TimestampOf(string json)
    {
        try
        {
            var iso = (JsonNode.Parse(json)?["ts"] as JsonObject)?["$date"];
            return iso is JsonValue v && v.TryGetValue<string>(out var s) && DateTimeOffset.TryParse(
                s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var parsed)
                ? parsed
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
