namespace LocalAtlas.Core.Models;

public enum SearchIndexType { Search, VectorSearch }

public enum SearchIndexStatus { Pending, Building, Ready, Stale, Failed, DoesNotExist }

/// <summary>A search index as reported by mongod ($listSearchIndexes).</summary>
public sealed record SearchIndexInfo(
    string Database,
    string Collection,
    string Name,
    SearchIndexType Type,
    SearchIndexStatus Status,
    bool Queryable,
    string DefinitionJson);

/// <summary>What the user wants to create or change.</summary>
public sealed record SearchIndexSpec(string Name, SearchIndexType Type, string DefinitionJson);
