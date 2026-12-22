using System.Text.Json.Nodes;

namespace DbOversight.Core.Queries;

public enum QueryKind { Find, Aggregate, Count, Distinct, Update, Delete, FindAndModify }

/// <summary>One query-like entry from a database's system.profile collection, reduced to what the app uses.</summary>
public sealed record ProfiledOperation
{
    public required string Database { get; init; }
    public required string Collection { get; init; }
    public required QueryKind Kind { get; init; }
    /// <summary>True for a later batch of a cursor. Its counts add to the query that opened the cursor.</summary>
    public bool IsGetMore { get; init; }
    public JsonObject? Filter { get; init; }
    public JsonObject? Sort { get; init; }
    public JsonArray? Pipeline { get; init; }
    public bool HasCollation { get; init; }
    /// <summary>The caller named the index to use, so the planner had no choice.</summary>
    public bool HasHint { get; init; }
    /// <summary>The field a distinct command collects values of.</summary>
    public string? DistinctKey { get; init; }
    /// <summary>True when the pipeline starts with $search, $searchMeta or $vectorSearch. mongot answers these.</summary>
    public bool IsSearch { get; init; }
    /// <summary>For example "COLLSCAN" or "IXSCAN { status: 1 }". Search queries have none.</summary>
    public string? PlanSummary { get; init; }
    public long KeysExamined { get; init; }
    public long DocsExamined { get; init; }
    /// <summary>Documents returned, or documents matched or deleted for writes.</summary>
    public long Returned { get; init; }
    public double Millis { get; init; }
    /// <summary>The server sorted in memory because no index gave the order.</summary>
    public bool HasSortStage { get; init; }
    public string? AppName { get; init; }
    public DateTimeOffset Timestamp { get; init; }
    /// <summary>The server's own queryShapeHash, which links to $queryStats. Not every operation has one.</summary>
    public string? ServerShapeHash { get; init; }
    /// <summary>The command as it was sent, as JSON, for showing an example.</summary>
    public required string CommandJson { get; init; }
}
