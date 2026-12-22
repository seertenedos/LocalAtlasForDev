using MongoDB.Bson;

namespace DbOversight.Core.Models;

/// <summary>
/// One search to run. Stage is the body of $search or $vectorSearch, depending on Type; nothing else of the
/// pipeline comes from the user, so a test search can only read. At most Limit documents come back.
/// </summary>
public sealed record SearchQueryRequest(string Database, string Collection, SearchIndexType Type, BsonDocument Stage, int Limit);

/// <summary>A matching document. Highlights and score details are there only when the stage asked for them.</summary>
public sealed record SearchHit(BsonDocument Document, double? Score, BsonArray? Highlights = null, BsonDocument? ScoreDetails = null);

/// <summary>Hits in rank order. Meta is $$SEARCH_META (counts and facets); null for vector searches and when nothing matched.</summary>
public sealed record SearchRun(IReadOnlyList<SearchHit> Hits, BsonDocument? Meta, TimeSpan RoundTrip);

/// <summary>A vector read from a stored document, to search for similar ones.</summary>
public sealed record SampleVector(BsonValue DocumentId, BsonValue Vector);
