using DbOversight.Core.Models;

namespace DbOversight.Core.Ports;

/// <summary>Search index commands, issued through mongod to mongot.</summary>
public interface ISearchIndexCatalog
{
    Task<IReadOnlyList<SearchIndexInfo>> ListAsync(string database, string collection, CancellationToken ct);

    /// <summary>
    /// Every search index on every user collection and view, system databases skipped. A namespace that
    /// fails to list is reported in Failures rather than hiding everything else.
    /// </summary>
    Task<SearchIndexListing> ListAllAsync(CancellationToken ct);

    /// <summary>User collections and views that can hold a search index, for the editor's picker.</summary>
    Task<IReadOnlyList<MongoNamespace>> ListCollectionsAsync(CancellationToken ct);

    /// <summary>Creates the collection first if it does not exist, so indexes can be set up before data arrives.</summary>
    Task CreateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct);
    Task UpdateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct);
    Task DropAsync(string database, string collection, string name, CancellationToken ct);
}
