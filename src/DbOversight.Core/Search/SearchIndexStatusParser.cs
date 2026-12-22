using DbOversight.Core.Models;

namespace DbOversight.Core.Search;

/// <summary>Maps the strings $listSearchIndexes returns. Tolerant: a newer mongot may add values.</summary>
public static class SearchIndexStatusParser
{
    public static SearchIndexStatus Parse(string? raw) => raw?.ToUpperInvariant() switch
    {
        "PENDING" => SearchIndexStatus.Pending,
        "BUILDING" => SearchIndexStatus.Building,
        "READY" => SearchIndexStatus.Ready,
        "STALE" => SearchIndexStatus.Stale,
        "FAILED" => SearchIndexStatus.Failed,
        "DELETING" => SearchIndexStatus.Deleting,
        "DOES_NOT_EXIST" => SearchIndexStatus.DoesNotExist,
        _ => SearchIndexStatus.Unknown,
    };

    /// <summary>The server treats a missing type as "search".</summary>
    public static SearchIndexType ParseType(string? raw) =>
        string.Equals(raw, "vectorSearch", StringComparison.OrdinalIgnoreCase) ? SearchIndexType.VectorSearch : SearchIndexType.Search;

    public static string FormatType(SearchIndexType type) => type == SearchIndexType.VectorSearch ? "vectorSearch" : "search";
}
