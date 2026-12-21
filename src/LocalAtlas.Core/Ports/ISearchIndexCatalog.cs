using LocalAtlas.Core.Models;

namespace LocalAtlas.Core.Ports;

/// <summary>Search index commands, issued through mongod to mongot.</summary>
public interface ISearchIndexCatalog
{
    Task<IReadOnlyList<SearchIndexInfo>> ListAsync(string database, string collection, CancellationToken ct);
    Task CreateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct);
    Task UpdateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct);
    Task DropAsync(string database, string collection, string name, CancellationToken ct);
}
