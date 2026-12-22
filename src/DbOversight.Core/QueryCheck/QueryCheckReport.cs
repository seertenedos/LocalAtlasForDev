using System.Globalization;
using System.Text;
using DbOversight.Core.Indexes;
using DbOversight.Core.Queries;

namespace DbOversight.Core.QueryCheck;

public enum QueryCheckVerdict
{
    Passed,
    /// <summary>At least one collection scan that is not allowed.</summary>
    Failed,
    /// <summary>No scan was seen, but some queries may have been missed, so it is not a pass.</summary>
    Incomplete,
}

/// <summary>All runs of one query shape that scanned.</summary>
public sealed record ScannedQuery
{
    public required string Database { get; init; }
    public required string Collection { get; init; }
    /// <summary>The query with its values removed.</summary>
    public required string Query { get; init; }
    public long Runs { get; init; }
    /// <summary>The most documents one run read, and what that run returned.</summary>
    public long DocsExamined { get; init; }
    public long Returned { get; init; }
    public string? AppName { get; init; }
    public string? Note { get; init; }
    /// <summary>For example "{ customerId: 1, total: -1 }", or null when the advisor has none.</summary>
    public string? SuggestedIndex { get; init; }

    public string Namespace => $"{Database}.{Collection}";
}

public sealed record QueryCheckReport
{
    public required QueryCheckVerdict Verdict { get; init; }
    public required IReadOnlyList<string> Databases { get; init; }
    public long QueriesChecked { get; init; }
    public IReadOnlyList<ScannedQuery> Scans { get; init; } = [];
    /// <summary>Scans of collections the caller allowed.</summary>
    public IReadOnlyList<ScannedQuery> Allowed { get; init; } = [];
    /// <summary>Queries with no filter and no sort, which read everything by design.</summary>
    public IReadOnlyList<ScannedQuery> WholeCollectionReads { get; init; } = [];
    /// <summary>Why some queries may have been missed.</summary>
    public IReadOnlyList<string> Gaps { get; init; } = [];
    /// <summary>Databases that appeared during the run and were outside the ones named.</summary>
    public IReadOnlyList<string> NotChecked { get; init; } = [];

    /// <summary>The report as plain text for a build log.</summary>
    public string ToText()
    {
        var text = new StringBuilder();
        text.Append("Query check: ").AppendLine(Verdict.ToString().ToUpperInvariant());
        text.AppendLine(CultureInfo.InvariantCulture,
            $"{QueriesChecked:N0} {(QueriesChecked == 1 ? "query" : "queries")} checked in {(Databases.Count == 0 ? "no databases" : string.Join(", ", Databases))}.");

        Section(text, "Collection scans", Scans);
        if (Gaps.Count > 0)
        {
            text.AppendLine().AppendLine("Some queries may have been missed:");
            foreach (var gap in Gaps) text.Append("  ").AppendLine(gap);
        }
        Section(text, "Allowed collection scans", Allowed);
        Section(text, "Read whole collections, with no filter or sort (these do not fail the check)", WholeCollectionReads);
        if (NotChecked.Count > 0)
            text.AppendLine().AppendLine($"New databases that were not checked: {string.Join(", ", NotChecked)}");
        return text.ToString();
    }

    private static void Section(StringBuilder text, string title, IReadOnlyList<ScannedQuery> queries)
    {
        if (queries.Count == 0) return;
        text.AppendLine().Append(title).AppendLine(":");
        foreach (var q in queries)
        {
            text.AppendLine($"  {q.Namespace}  {q.Query}");
            text.Append(CultureInfo.InvariantCulture,
                $"    {q.Runs:N0} {(q.Runs == 1 ? "run" : "runs")}, reading up to {q.DocsExamined:N0} documents to return {q.Returned:N0}.");
            text.AppendLine(q.AppName is null ? "" : $" App: {q.AppName}.");
            if (q.Note is not null) text.AppendLine($"    {q.Note}");
            if (q.SuggestedIndex is not null) text.AppendLine($"    Try an index on {q.SuggestedIndex}");
        }
    }

    internal static string? SuggestIndex(QueryShape shape) =>
        // No existing indexes are passed: the server scanned, so none of them served this query.
        IndexAdvisor.Advise(shape, []) is IndexAdvice.Suggest suggest
            ? "{ " + string.Join(", ", suggest.Keys.Select(k => $"{(k.Field.Contains('.') ? $"\"{k.Field}\"" : k.Field)}: {k.Kind}")) + " }"
            : null;
}
