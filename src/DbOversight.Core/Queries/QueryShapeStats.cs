namespace DbOversight.Core.Queries;

/// <summary>One profiled run kept to show what a shape looks like with real values.</summary>
public sealed record QueryExample(
    string CommandJson, long DocsExamined, long KeysExamined, long Returned, double Millis, string? PlanSummary, DateTimeOffset Timestamp);

/// <summary>Totals for every profiled run of one query shape.</summary>
public sealed record QueryShapeStats
{
    public required QueryShape Shape { get; init; }
    /// <summary>Made by mongot or the backup tools, not by an application.</summary>
    public bool IsInternal { get; init; }
    public long Executions { get; init; }
    public long DocsExamined { get; init; }
    public long KeysExamined { get; init; }
    public long Returned { get; init; }
    public double TotalMillis { get; init; }
    public double MaxMillis { get; init; }
    public bool CollectionScan { get; init; }
    /// <summary>The newest run read the whole collection. False again once the query runs with an index.</summary>
    public bool LatestRunScanned { get; init; }
    public bool InMemorySort { get; init; }
    public IReadOnlyList<string> PlanSummaries { get; init; } = [];
    public DateTimeOffset FirstSeen { get; init; }
    public DateTimeOffset LastSeen { get; init; }
    public IReadOnlyList<QueryExample> Examples { get; init; } = [];

    public double AverageMillis => Executions == 0 ? 0 : TotalMillis / Executions;

    /// <summary>
    /// Documents read for each document returned. 1 is ideal. A query that returned nothing counts as returning one,
    /// so it still ranks by how much it read.
    /// </summary>
    public double ExaminedPerReturned => (double)DocsExamined / Math.Max(Returned, 1);

    /// <summary>
    /// True when the query returns a summary (a count, distinct values, groups), so reading many documents
    /// per result is expected and the ratio alone does not mean it is wasteful.
    /// </summary>
    public bool ReturnsSummary { get; init; }
}

/// <summary>Ranked queries, with search queries apart because mongot answers them and they have no plan.</summary>
public sealed record SlowQueryReport(IReadOnlyList<QueryShapeStats> Queries, IReadOnlyList<QueryShapeStats> SearchQueries);
