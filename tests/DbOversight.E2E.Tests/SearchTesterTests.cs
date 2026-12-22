using MongoDB.Bson;
using MongoDB.Driver;

namespace DbOversight.E2E.Tests;

public sealed class SearchableDatabase() : DatabaseFixture(Name)
{
    public const string Name = "e2e_tester";
    private const int Dimensions = 1536;

    protected override async Task SeedAsync()
    {
        var items = Database.GetCollection<BsonDocument>("items");
        await items.InsertManyAsync(Enumerable.Range(0, 30).Select(i => new BsonDocument
        {
            { "_id", $"item-{i}" },
            { "title", i % 3 == 0 ? $"red gadget {i}" : $"blue widget {i}" },
            { "embedding", new BsonArray(Enumerable.Range(0, Dimensions).Select(d => Math.Sin(i * 7 + d))) },
        }));
        await items.SearchIndexes.CreateOneAsync(
            new CreateSearchIndexModel("text", BsonDocument.Parse("{ mappings: { dynamic: true } }")));
        await items.SearchIndexes.CreateOneAsync(new CreateSearchIndexModel("vec", SearchIndexType.VectorSearch, BsonDocument.Parse(
            $$"""{ fields: [{ type: "vector", path: "embedding", numDimensions: {{Dimensions}}, similarity: "cosine" }] }""")));
        await Stack.WaitUntilAsync("both search indexes answer queries", TimeSpan.FromSeconds(90), async () =>
            (await (await items.SearchIndexes.ListAsync()).ToListAsync()).Count(i => i.GetValue("queryable", false).ToBoolean()) == 2);
    }
}

public class SearchTesterTests : AppPageTest, IClassFixture<SearchableDatabase>
{
    [E2EFact]
    public async Task Test_a_text_index_from_the_Search_indexes_page()
    {
        await Page.GotoAsync("/search-indexes");
        await Page.Locator($"tr[data-index='{SearchableDatabase.Name}.items/text'] [data-action='test']").ClickAsync();
        await Expect(Page.Locator("#st-index")).ToHaveValueAsync($"{SearchableDatabase.Name}.items/text");

        await Page.Locator("#st-text").FillAsync("gadgt");
        await Page.Locator("#st-fuzzy").CheckAsync();
        await Page.Locator("#st-text").PressAsync("Enter");
        await Expect(Page.Locator("#st-summary")).ToContainTextAsync("10 matches");
        await Expect(Page.Locator("#st-hits mark").First).ToHaveTextAsync("gadget");
        await Expect(Page.Locator("#st-timing")).ToBeVisibleAsync();
    }

    [E2EFact]
    public async Task Find_similar_documents_then_edit_the_long_vector_query_as_JSON()
    {
        await Page.GotoAsync($"/search-tester?index={Uri.EscapeDataString($"{SearchableDatabase.Name}.items/vec")}");
        await Expect(Page.Locator("#st-vector-path")).ToHaveValueAsync("embedding");
        await Page.Locator("#st-similar").FillAsync("item-4");
        await Page.Locator("#st-run").ClickAsync();
        await Expect(Page.Locator("#st-hits tbody tr").First).ToContainTextAsync("item-4");

        // About 30 KB of JSON goes back to the server here, which the default SignalR limit would refuse.
        await Page.Locator("#st-toggle-json").ClickAsync();
        var json = await Page.Locator("#st-json").InputValueAsync();
        Assert.True(json.Length > 25_000, $"The query is only {json.Length} characters long.");
        await Page.Locator("#st-json").FillAsync(json + new string(' ', 40_000));
        await Page.Locator("#st-run").ClickAsync();
        await Expect(Page.Locator("#st-summary")).ToContainTextAsync("10 results");

        await Page.Locator("#st-json").FillAsync("""{ "queryVector": [1], "path": "embedding", "numCandidates": 10, "limit": 1 }""");
        await Page.Locator("#st-run").ClickAsync();
        await Expect(Page.Locator("#st-errors")).ToContainTextAsync("1536 dimensions");
    }
}
