using LocalAtlas.Core.Models;

namespace LocalAtlas.Core.Ports;

/// <summary>Search index commands, issued through mongod to mongot.</summary>
public interface ISearchIndexCatalog
{
    Task<IReadOnlyList<SearchIndexInfo>> ListAsync(string database, string collection, CancellationToken ct);

    /// <summary>Every search index on every user collection. System databases and views are skipped.</summary>
    Task<IReadOnlyList<SearchIndexInfo>> ListAllAsync(CancellationToken ct);

    /// <summary>User collections that can hold a search index, for the editor's picker.</summary>
    Task<IReadOnlyList<MongoNamespace>> ListCollectionsAsync(CancellationToken ct);

    /// <summary>Creates the collection first if it does not exist, so indexes can be set up before data arrives.</summary>
    Task CreateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct);
    Task UpdateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct);
    Task DropAsync(string database, string collection, string name, CancellationToken ct);
}
