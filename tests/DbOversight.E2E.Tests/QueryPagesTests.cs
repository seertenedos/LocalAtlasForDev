using System.Text.RegularExpressions;
using Microsoft.Playwright;
using MongoDB.Bson;
using MongoDB.Driver;

namespace DbOversight.E2E.Tests;

public sealed class ProfiledDatabase() : DatabaseFixture(Name)
{
    public const string Name = "e2e_queries";

    protected override async Task SeedAsync()
    {
        await Database.GetCollection<BsonDocument>("orders").InsertManyAsync(
            Enumerable.Range(0, 500).Select(i => new BsonDocument { { "customerId", i % 25 }, { "total", i } }));
        await Stack.WaitForProfilingAsync(Database);
    }
}

/// <summary>Slow queries and Index advice, fed by real queries that the profiler records.</summary>
public class QueryPagesTests : AppPageTest, IClassFixture<ProfiledDatabase>
{
    private static readonly BsonDocument CustomerSeven = new("customerId", 7);

    private static IMongoCollection<BsonDocument> Collection(string name) =>
        Stack.Mongo.GetDatabase(ProfiledDatabase.Name).GetCollection<BsonDocument>(name);

    [E2EFact(Timeout = 120_000)]
    public async Task A_collection_scan_shows_on_Slow_queries_and_gets_an_index_suggestion()
    {
        await Collection("orders").Find(CustomerSeven).Sort(new BsonDocument("total", -1)).ToListAsync();

        await Page.GotoAsync("/slow-queries");
        var query = Page.GetByRole(AriaRole.Row)
            .Filter(new() { HasText = $"{ProfiledDatabase.Name}.orders" })
            .Filter(new() { HasText = "customerId" }).First;
        await Expect(query).ToBeVisibleAsync(new() { Timeout = 40_000 });
        await Expect(query).ToContainTextAsync("Collection scan");

        await Page.GotoAsync("/index-advice");
        var card = Page.Locator("section.card").Filter(new() { HasText = $"on {ProfiledDatabase.Name}.orders" });
        await Expect(card).ToContainTextAsync("customerId: 1, total: -1");

        await Page.GotoAsync("/");
        var scan = Page.Locator("#why-slow li", new() { HasText = "without an index" });
        await Expect(scan).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await scan.GetByRole(AriaRole.Link, new() { Name = "Index advice" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("index-advice$"));
    }

    [E2EFact(Timeout = 90_000)]
    public async Task An_index_can_be_created_hidden_and_unhidden_from_Index_advice()
    {
        var name = $"buttons_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
        var collection = Collection(name);
        await collection.InsertManyAsync(
            Enumerable.Range(0, 200).Select(i => new BsonDocument { { "customerId", i % 20 }, { "total", i } }));
        await collection.Find(CustomerSeven).ToListAsync();

        var row = Page.Locator($"tr[data-index='{ProfiledDatabase.Name}.{name}/customerId_1']");
        var message = Page.Locator("#ix-message");

        // The profiler is read every few seconds, so reload until the suggestion is there.
        var card = Page.Locator("section.card").Filter(new() { HasText = $"{ProfiledDatabase.Name}.{name}" });
        await Expect(async () =>
        {
            await Page.GotoAsync("/index-advice");
            await Expect(card).ToBeVisibleAsync(new() { Timeout = 2000 });
        }).ToPassAsync(new() { Timeout = 30_000 });

        // The page is readable before it is connected, and a click in that moment is lost, so click until it takes.
        await Expect(async () =>
        {
            if (await card.IsVisibleAsync())
            {
                await card.GetByRole(AriaRole.Button, new() { Name = "Create index" }).ClickAsync(new() { Timeout = 1000 });
            }
            await Expect(message).ToContainTextAsync("Created customerId_1", new() { Timeout = 2000 });
        }).ToPassAsync(new() { Timeout = 20_000 });
        await Expect(card).ToHaveCountAsync(0);
        await Expect(Page.Locator("#ix-status")).ToBeFocusedAsync();
        Assert.Contains("IXSCAN", await WinningPlanAsync(name));

        // The new index has not been used yet, so it is listed as unused and can be hidden.
        await row.GetByRole(AriaRole.Button, new() { Name = "Hide" }).ClickAsync();
        await Expect(message).ToContainTextAsync("Hid customerId_1");
        await Expect(Page.Locator("#ix-hidden").Locator(row)).ToContainTextAsync("Needed");
        Assert.Contains("COLLSCAN", await WinningPlanAsync(name));

        await row.GetByRole(AriaRole.Button, new() { Name = "Unhide" }).ClickAsync();
        await Expect(message).ToContainTextAsync("back in use");
        Assert.Contains("IXSCAN", await WinningPlanAsync(name));
    }

    [E2EFact]
    public async Task Traffic_from_the_search_engine_and_backup_tools_is_hidden_until_asked_for()
    {
        var name = $"internal_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
        await Collection(name).InsertOneAsync(new BsonDocument("a", 1));
        using var mongodump = Stack.Connect("mongodump");
        await mongodump.GetDatabase(ProfiledDatabase.Name).GetCollection<BsonDocument>(name).Find(new BsonDocument()).ToListAsync();

        await Page.GotoAsync("/slow-queries");
        var toggle = Page.Locator("#sq-internal");
        var query = Page.GetByText($"{ProfiledDatabase.Name}.{name}");
        await Expect(async () =>
        {
            await toggle.SetCheckedAsync(false);
            await toggle.SetCheckedAsync(true);
            await Expect(query).ToBeVisibleAsync(new() { Timeout = 6000 });
        }).ToPassAsync(new() { Timeout = 30_000 });
        await toggle.UncheckAsync();
        await Expect(query).ToHaveCountAsync(0);
    }

    [E2EFact(Timeout = 75_000)]
    public async Task Clearing_the_slow_query_log_empties_it()
    {
        // A query of its own, so there is something to clear whichever test runs first.
        var name = $"cleared_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
        await Collection(name).InsertOneAsync(new BsonDocument("customerId", 7));
        await Collection(name).Find(CustomerSeven).ToListAsync();

        await Page.GotoAsync("/slow-queries");
        var query = Page.GetByRole(AriaRole.Row).Filter(new() { HasText = $"{ProfiledDatabase.Name}.{name}" }).First;
        await Expect(query).ToBeVisibleAsync(new() { Timeout = 40_000 });
        // The page is readable before it is connected, and a click in that moment is lost, so click until it takes.
        await Expect(async () =>
        {
            await Page.GetByRole(AriaRole.Button, new() { Name = "Clear and start again" }).ClickAsync();
            await Expect(Page.GetByText("No queries have been profiled yet").First).ToBeVisibleAsync(new() { Timeout = 1000 });
        }).ToPassAsync(new() { Timeout = 15_000 });
        await Expect(query).ToHaveCountAsync(0);
    }

    private static async Task<string> WinningPlanAsync(string collection)
    {
        var explained = await Stack.Mongo.GetDatabase(ProfiledDatabase.Name).RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "explain", new BsonDocument { { "find", collection }, { "filter", CustomerSeven } } },
            { "verbosity", "queryPlanner" },
        });
        return explained["queryPlanner"]["winningPlan"].ToString()!;
    }
}
