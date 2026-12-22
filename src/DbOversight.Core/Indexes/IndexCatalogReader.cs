using DbOversight.Core.Ports;
using DbOversight.Core.Queries;
using MongoDB.Bson;

namespace DbOversight.Core.Indexes;

/// <summary>Reads the indexes of every user collection, with usage figures, from $indexStats.</summary>
public static class IndexCatalogReader
{
    public static async Task<IReadOnlyList<CollectionIndexes>> ReadAsync(IMongoAdmin admin, CancellationToken ct)
    {
        var result = new List<CollectionIndexes>();
        foreach (var database in (await admin.ListDatabasesAsync(ct)).Where(d => !UserDatabases.IsSystem(d)).Order(StringComparer.Ordinal))
        {
            foreach (var collection in (await admin.ListCollectionsAsync(database, ct)).Order(StringComparer.Ordinal))
            {
                var stats = await admin.GetIndexStatsAsync(database, collection, ct);
                result.Add(new CollectionIndexes(database, collection, stats.Select(Parse).OrderBy(i => i.Name, StringComparer.Ordinal).ToList()));
            }
        }
        return result;
    }

    /// <summary>One $indexStats document: name, key, accesses { ops, since } and the full index spec.</summary>
    public static IndexInfo Parse(BsonDocument stats)
    {
        var spec = stats.GetValue("spec", new BsonDocument()).AsBsonDocument;
        var key = stats.GetValue("key", spec.GetValue("key", new BsonDocument())).AsBsonDocument;
        var accesses = stats.GetValue("accesses", BsonNull.Value) as BsonDocument;
        return new IndexInfo
        {
            Name = stats.GetValue("name", spec.GetValue("name", "")).AsString,
            // A key's value is 1 or -1, or a type name such as "text", "hashed" or "2dsphere".
            Keys = key.Select(e => new IndexKey(e.Name, e.Value.IsNumeric ? (e.Value.ToDouble() < 0 ? "-1" : "1") : e.Value.ToString()!)).ToList(),
            Unique = Flag(spec, "unique"),
            Sparse = Flag(spec, "sparse"),
            Hidden = Flag(spec, "hidden"),
            Partial = spec.Contains("partialFilterExpression"),
            HasCollation = spec.Contains("collation"),
            TtlSeconds = spec.TryGetValue("expireAfterSeconds", out var ttl) && ttl.IsNumeric ? ttl.ToInt64() : null,
            Ops = accesses is not null && accesses.TryGetValue("ops", out var ops) && ops.IsNumeric ? ops.ToInt64() : null,
            Since = accesses is not null && accesses.TryGetValue("since", out var since) && since.IsValidDateTime ? since.ToUniversalTime() : null,
        };
    }

    private static bool Flag(BsonDocument spec, string name) =>
        spec.TryGetValue(name, out var value) && value.IsBoolean && value.AsBoolean;
}
