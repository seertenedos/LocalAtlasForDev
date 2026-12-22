using DbOversight.Core.Indexes;

namespace DbOversight.Core.Tests.Indexes;

/// <summary>The $indexStats documents here were captured from MongoDB 9.0.9.</summary>
public class IndexCatalogReaderTests
{
    private const string Status = """{"name":"status_1","key":{"status":{"$numberInt":"1"}},"host":"vm:27017","accesses":{"ops":{"$numberLong":"2"},"since":{"$date":{"$numberLong":"1797828649310"}}},"spec":{"v":{"$numberInt":"2"},"key":{"status":{"$numberInt":"1"}},"name":"status_1"}}""";
    private const string PartialHidden = """{"name":"status_1_total_-1","key":{"status":{"$numberInt":"1"},"total":{"$numberInt":"-1"}},"host":"vm:27017","accesses":{"ops":{"$numberLong":"0"},"since":{"$date":{"$numberLong":"1797829155934"}}},"spec":{"v":{"$numberInt":"2"},"hidden":true,"key":{"status":{"$numberInt":"1"},"total":{"$numberInt":"-1"}},"name":"status_1_total_-1","partialFilterExpression":{"total":{"$gt":{"$numberInt":"5"}}}}}""";
    private const string Ttl = """{"name":"createdAt_-1","key":{"createdAt":{"$numberInt":"-1"}},"host":"vm:27017","accesses":{"ops":{"$numberLong":"0"},"since":{"$date":{"$numberLong":"1797829155825"}}},"spec":{"v":{"$numberInt":"2"},"key":{"createdAt":{"$numberInt":"-1"}},"name":"createdAt_-1","expireAfterSeconds":{"$numberInt":"999999999"}}}""";
    private const string Wildcard = """{"name":"$**_1","key":{"$**":{"$numberInt":"1"}},"host":"vm:27017","accesses":{"ops":{"$numberLong":"0"},"since":{"$date":{"$numberLong":"1797829156257"}}},"spec":{"v":{"$numberInt":"2"},"key":{"$**":{"$numberInt":"1"}},"name":"$**_1"}}""";
    private const string Text = """{"name":"name_text","key":{"_fts":"text","_ftsx":{"$numberInt":"1"}},"host":"vm:27017","accesses":{"ops":{"$numberLong":"0"},"since":{"$date":{"$numberLong":"1797829156148"}}},"spec":{"v":{"$numberInt":"2"},"key":{"_fts":"text","_ftsx":{"$numberInt":"1"}},"name":"name_text","weights":{"name":{"$numberInt":"1"}},"default_language":"english","language_override":"language","textIndexVersion":{"$numberInt":"3"}}}""";
    private const string Collated = """{"name":"name_1","key":{"name":{"$numberInt":"1"}},"host":"vm:27017","accesses":{"ops":{"$numberLong":"0"},"since":{"$date":{"$numberLong":"1797829156040"}}},"spec":{"v":{"$numberInt":"2"},"key":{"name":{"$numberInt":"1"}},"name":"name_1","collation":{"locale":"en","strength":{"$numberInt":"3"}}}}""";
    private const string UniqueSparse = """{"name":"email_1","key":{"email":{"$numberInt":"1"}},"host":"vm:27017","accesses":{"ops":{"$numberLong":"0"},"since":{"$date":{"$numberLong":"1797829155732"}}},"spec":{"v":{"$numberInt":"2"},"unique":true,"key":{"email":{"$numberInt":"1"}},"name":"email_1","sparse":true}}""";

    private static async Task<IndexInfo> Read(string stats)
    {
        var admin = new FakeMongoAdmin();
        admin.AddIndexStats("shop", "orders", stats);
        var collections = await IndexCatalogReader.ReadAsync(admin, CancellationToken.None);
        return Assert.Single(Assert.Single(collections).Indexes);
    }

    [Fact]
    public async Task Plain_index_has_name_keys_and_usage()
    {
        var index = await Read(Status);

        Assert.Equal("status_1", index.Name);
        Assert.Equal("status:1", Ix.Text(index.Keys));
        Assert.Equal(2, index.Ops);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1797828649310), index.Since);
        Assert.True(index.IsPlain);
        Assert.False(index.Unique);
        Assert.Null(index.TtlSeconds);
    }

    [Fact]
    public async Task Options_are_read_from_the_spec()
    {
        var partial = await Read(PartialHidden);
        Assert.True(partial.Partial);
        Assert.True(partial.Hidden);
        Assert.Equal("status:1, total:-1", Ix.Text(partial.Keys));

        Assert.Equal(999999999, (await Read(Ttl)).TtlSeconds);
        Assert.True((await Read(Collated)).HasCollation);

        var unique = await Read(UniqueSparse);
        Assert.True(unique.Unique);
        Assert.True(unique.Sparse);
    }

    [Fact]
    public async Task Special_key_types_are_kept_and_are_not_plain()
    {
        var text = await Read(Text);
        Assert.Equal("_fts:text, _ftsx:1", Ix.Text(text.Keys));
        Assert.False(text.IsPlain);

        Assert.False((await Read(Wildcard)).IsPlain);
    }

    [Fact]
    public async Task Every_collection_of_every_user_database_is_listed_in_name_order()
    {
        var admin = new FakeMongoAdmin();
        admin.AddIndexStats("shop", "orders", Status);
        admin.AddIndexStats("shop", "customers", UniqueSparse);
        admin.AddIndexStats("crm", "people", Ttl);
        admin.AddIndexStats("admin", "things", Status);
        admin.AddIndexStats("local", "things", Status);
        admin.AddIndexStats("config", "things", Status);
        admin.AddIndexStats("__mdb_internal_search", "things", Status);

        var collections = await IndexCatalogReader.ReadAsync(admin, CancellationToken.None);

        Assert.Equal(["crm.people", "shop.customers", "shop.orders"], collections.Select(c => $"{c.Database}.{c.Collection}"));
    }

    [Fact]
    public async Task A_document_without_usage_figures_gives_an_index_without_them()
    {
        var index = await Read("""{"name":"a_1","key":{"a":1}}""");

        Assert.Null(index.Ops);
        Assert.Null(index.Since);
        Assert.Equal("a:1", Ix.Text(index.Keys));
    }
}
