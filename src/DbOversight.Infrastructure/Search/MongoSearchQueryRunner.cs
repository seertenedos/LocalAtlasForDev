using System.Diagnostics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Search;
using MongoDB.Bson;
using MongoDB.Driver;
using static DbOversight.Infrastructure.Mongo.MongoErrors;
using SearchIndexType = DbOversight.Core.Models.SearchIndexType;

namespace DbOversight.Infrastructure.Search;

/// <summary>Runs test searches through mongod, which hands the search stage to mongot.</summary>
public sealed class MongoSearchQueryRunner(IMongoClient client) : ISearchQueryRunner
{
    private const int MaxTimeMs = 15_000;

    public Task<SearchRun> RunAsync(SearchQueryRequest request, CancellationToken ct) => Guard(async () =>
    {
        // Wrapped, so that the added values cannot collide with the document's own fields.
        var isVector = request.Type == SearchIndexType.VectorSearch;
        var wrapper = new BsonDocument
        {
            { "doc", "$$ROOT" },
            { "score", new BsonDocument("$meta", isVector ? "vectorSearchScore" : "searchScore") },
        };
        if (!isVector)
        {
            wrapper["highlights"] = new BsonDocument("$meta", "searchHighlights");
            wrapper["details"] = new BsonDocument("$meta", "searchScoreDetails");
            wrapper["meta"] = "$$SEARCH_META";
        }
        var pipeline = PipelineDefinition<BsonDocument, BsonDocument>.Create(
            [.. SearchStages(request), new BsonDocument("$replaceWith", wrapper)]);

        var started = Stopwatch.GetTimestamp();
        using var cursor = await Collection(request.Database, request.Collection)
            .AggregateAsync(pipeline, new AggregateOptions { MaxTime = TimeSpan.FromMilliseconds(MaxTimeMs) }, ct);
        var rows = await cursor.ToListAsync(ct);
        var elapsed = Stopwatch.GetElapsedTime(started);

        var hits = rows.Select(r => new SearchHit(
            r["doc"].AsBsonDocument,
            r.TryGetValue("score", out var s) && s.IsNumeric ? s.ToDouble() : null,
            r.TryGetValue("highlights", out var h) && h.IsBsonArray ? h.AsBsonArray : null,
            r.TryGetValue("details", out var d) && d.IsBsonDocument ? d.AsBsonDocument : null)).ToList();
        var meta = rows.Count > 0 && rows[0].TryGetValue("meta", out var m) && m.IsBsonDocument ? m.AsBsonDocument : null;
        return new SearchRun(hits, meta, elapsed);
    });

    public Task<BsonDocument> ExplainAsync(SearchQueryRequest request, CancellationToken ct) => Guard(() =>
        client.GetDatabase(request.Database).RunCommandAsync<BsonDocument>(new BsonDocument
        {
            {
                "explain", new BsonDocument
                {
                    { "aggregate", request.Collection },
                    { "pipeline", new BsonArray(SearchStages(request)) },
                    { "cursor", new BsonDocument() },
                }
            },
            { "verbosity", "executionStats" },
            { "maxTimeMS", MaxTimeMs },
        }, cancellationToken: ct));

    public Task<SampleVector?> FindVectorAsync(
        string database, string collection, string path, int? dimensions, IReadOnlyList<BsonValue> ids, CancellationToken ct) => Guard(async () =>
    {
        var list = dimensions is { } n ? new BsonDocument("$size", n) : new BsonDocument("$type", "array");
        var filter = new BsonDocument("$or", new BsonArray
        {
            new BsonDocument(path, list),
            new BsonDocument(path, new BsonDocument("$type", "binData")),
        });
        if (ids.Count > 0)
        {
            filter["_id"] = new BsonDocument("$in", new BsonArray(ids));
        }
        var doc = await Collection(database, collection)
            .Find(filter, new FindOptions { MaxTime = TimeSpan.FromMilliseconds(MaxTimeMs) })
            .Project(new BsonDocument(path, 1))
            .FirstOrDefaultAsync(ct);
        BsonValue? value = doc;
        foreach (var part in path.Split('.'))
        {
            value = value is { IsBsonDocument: true } && value.AsBsonDocument.TryGetValue(part, out var next) ? next : null;
        }
        return value is { IsBsonArray: true } or { IsBsonBinaryData: true } ? new SampleVector(doc["_id"], value) : null;
    });

    private static BsonDocument[] SearchStages(SearchQueryRequest request) =>
    [
        new(SearchStageBuilder.StageName(request.Type), request.Stage),
        new("$limit", request.Limit),
    ];

    private IMongoCollection<BsonDocument> Collection(string database, string collection) =>
        client.GetDatabase(database).GetCollection<BsonDocument>(collection);
}
