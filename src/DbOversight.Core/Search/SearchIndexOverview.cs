using DbOversight.Core.Metrics;
using DbOversight.Core.Models;

namespace DbOversight.Core.Search;

/// <summary>One line of the Search indexes table.</summary>
public sealed record SearchIndexRow(SearchIndexInfo Index, IndexMetrics? Metrics, string? DiskWarning)
{
    /// <summary>True when the status will not change again without the user doing something.</summary>
    public bool IsSettled => Index.Status switch
    {
        SearchIndexStatus.Ready => Index.Queryable,
        SearchIndexStatus.Failed or SearchIndexStatus.DoesNotExist => true,
        _ => false,
    };
}

/// <summary>Everything the Search indexes page shows, built in one pass.</summary>
public sealed record SearchIndexOverview(
    IReadOnlyList<SearchIndexRow> Rows,
    DiskAssessmentResult? Disk,
    MongotReadiness Readiness,
    string? Banner,
    IReadOnlyList<string> Problems,
    DateTimeOffset LoadedAt);

public static class SearchIndexOverviewBuilder
{
    public const string NotServingMessage =
        "mongot is not ready (its /ready check fails), so index builds are waiting. The usual cause is the disk being about 85% full.";

    public const string UnreachableMessage =
        "mongot is unreachable, so search index status and sizes may be out of date.";

    public static SearchIndexOverview Build(
        IReadOnlyList<SearchIndexInfo> indexes,
        IReadOnlyDictionary<string, IndexMetrics>? metrics,
        DiskAssessmentResult? disk,
        MongotReadiness readiness,
        IReadOnlyList<string> problems,
        DateTimeOffset loadedAt)
    {
        var diskTight = disk is { Status: DiskStatus.Warning or DiskStatus.Critical };
        string? waitingReason = diskTight ? disk!.Message : readiness == MongotReadiness.NotServing ? NotServingMessage : null;

        var rows = indexes
            .OrderBy(i => i.Database, StringComparer.Ordinal)
            .ThenBy(i => i.Collection, StringComparer.Ordinal)
            .ThenBy(i => i.Name, StringComparer.Ordinal)
            .Select(i => new SearchIndexRow(
                i,
                i.Id is not null && metrics is not null && metrics.TryGetValue(i.Id, out var m) ? m : null,
                i.Status is SearchIndexStatus.Pending or SearchIndexStatus.Building ? waitingReason : null))
            .ToList();

        var banner = waitingReason ?? (readiness == MongotReadiness.Unreachable ? UnreachableMessage : null);
        return new SearchIndexOverview(rows, disk, readiness, banner, problems, loadedAt);
    }
}

/// <summary>How often the page polls: quickly while something is changing, slowly once settled.</summary>
public static class SearchIndexRefreshPolicy
{
    public static readonly TimeSpan Fast = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan Slow = TimeSpan.FromSeconds(15);

    public static TimeSpan Interval(SearchIndexOverview overview)
    {
        ArgumentNullException.ThrowIfNull(overview);
        return overview.Readiness != MongotReadiness.Ready || overview.Rows.Any(r => !r.IsSettled) ? Fast : Slow;
    }
}
