using LocalAtlas.Core.Models;
using MongoDB.Bson;

namespace LocalAtlas.Core.Ports;

/// <summary>
/// Runs searches for the Search tester. Failures are thrown as <see cref="MongoAdminException"/> with the
/// server's own message.
/// </summary>
public interface ISearchQueryRunner
{
    Task<SearchRun> RunAsync(SearchQueryRequest request, CancellationToken ct);

    /// <summary>The raw explain output with execution statistics. Runs the search again.</summary>
    Task<BsonDocument> ExplainAsync(SearchQueryRequest request, CancellationToken ct);

    /// <summary>
    /// The value of <paramref name="path"/> in the document whose _id is one of <paramref name="ids"/>, or in any
    /// document that has the field when ids is empty. Null when there is none.
    /// </summary>
    Task<SampleVector?> FindVectorAsync(string database, string collection, string path, IReadOnlyList<BsonValue> ids, CancellationToken ct);
}
