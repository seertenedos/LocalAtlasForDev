namespace DbOversight.Core.Models;

public enum SearchIndexType { Search, VectorSearch }

/// <summary>
/// Status as reported by $listSearchIndexes. Unknown covers values a newer mongot may add.
/// DoesNotExist is what Atlas reports for an index whose collection is gone.
/// </summary>
public enum SearchIndexStatus { Pending, Building, Ready, Stale, Failed, Deleting, DoesNotExist, Unknown }

/// <summary>
/// A search index as reported by mongod ($listSearchIndexes). Id joins it to mongot's per-index
/// metrics (label indexId_logString). StatusMessage carries mongot's reason when a build fails.
/// </summary>
public sealed record SearchIndexInfo(
    string Database,
    string Collection,
    string Name,
    SearchIndexType Type,
    SearchIndexStatus Status,
    bool Queryable,
    string DefinitionJson,
    string? Id = null,
    string? StatusMessage = null);

/// <summary>All search indexes, plus a message for each namespace that could not be listed.</summary>
public sealed record SearchIndexListing(IReadOnlyList<SearchIndexInfo> Indexes, IReadOnlyList<string> Failures);

/// <summary>A database and collection pair.</summary>
public sealed record MongoNamespace(string Database, string Collection)
{
    public override string ToString() => $"{Database}.{Collection}";
}

/// <summary>What the user wants to create or change.</summary>
public sealed record SearchIndexSpec(string Name, SearchIndexType Type, string DefinitionJson);
