using LocalAtlas.Core.Indexes;

namespace LocalAtlas.Core.Ports;

/// <summary>Lists the ordinary (not search) indexes of every user collection, with usage figures.</summary>
public interface IIndexCatalog
{
    Task<IReadOnlyList<CollectionIndexes>> ListAsync(CancellationToken ct);
}
