using DbOversight.Core.Indexes;
using DbOversight.Core.Ports;

namespace DbOversight.Core.Tests.Indexes;

public class IndexChangerTests
{
    private readonly FakeMongoAdmin _mongo = new();
    private readonly IndexChanger _changer;

    public IndexChangerTests()
    {
        _mongo.AddIndexStats("shop", "orders", """{ "name": "status_1", "key": { "status": 1 }, "accesses": { "ops": 3 }, "spec": {} }""");
        _changer = new IndexChanger(_mongo);
    }

    private async Task<IndexInfo?> Find(string name) =>
        (await IndexCatalogReader.ReadAsync(_mongo, default)).Single().Indexes.SingleOrDefault(i => i.Name == name);

    [Fact]
    public async Task Creates_the_index()
    {
        var result = await _changer.CreateAsync("shop", "orders", "customer.id_1_createdAt_-1", Ix.Keys("customer.id", "-createdAt"), default);

        Assert.True(result.Succeeded);
        Assert.Contains("Created customer.id_1_createdAt_-1 on shop.orders", result.Message);
        Assert.Equal("customer.id:1, createdAt:-1", Ix.Text((await Find("customer.id_1_createdAt_-1"))!.Keys));
    }

    [Fact]
    public async Task Does_not_bring_back_a_collection_that_was_dropped()
    {
        var result = await _changer.CreateAsync("shop", "gone", "a_1", Ix.Keys("a"), default);

        Assert.False(result.Succeeded);
        Assert.Contains("shop.gone no longer exists", result.Message);
        Assert.DoesNotContain("shop.gone", _mongo.IndexStats.Keys);
    }

    [Fact]
    public async Task Hides_and_unhides()
    {
        var hidden = await _changer.HideAsync("shop", "orders", "status_1", default);
        Assert.True(hidden.Succeeded);
        Assert.True((await Find("status_1"))!.Hidden);

        var shown = await _changer.UnhideAsync("shop", "orders", "status_1", default);
        Assert.True(shown.Succeeded);
        Assert.False((await Find("status_1"))!.Hidden);
    }

    [Fact]
    public async Task Says_what_failed_and_why()
    {
        _mongo.ChangeFailure = new MongoAdminException(MongoAdminFailure.CommandFailed, "not enough disk");

        var create = await _changer.CreateAsync("shop", "orders", "a_1", Ix.Keys("a"), default);
        var hide = await _changer.HideAsync("shop", "orders", "status_1", default);
        var unhide = await _changer.UnhideAsync("shop", "orders", "status_1", default);

        Assert.Equal((false, "Could not create a_1: not enough disk"), (create.Succeeded, create.Message));
        Assert.Equal((false, "Could not hide status_1: not enough disk"), (hide.Succeeded, hide.Message));
        Assert.Equal((false, "Could not unhide status_1: not enough disk"), (unhide.Succeeded, unhide.Message));
    }
}
