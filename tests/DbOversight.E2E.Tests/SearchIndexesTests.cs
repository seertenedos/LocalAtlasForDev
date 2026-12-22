using MongoDB.Bson;
using MongoDB.Driver;

namespace DbOversight.E2E.Tests;

public sealed class ArticlesDatabase() : DatabaseFixture(Name)
{
    public const string Name = "e2e_ui";

    protected override Task SeedAsync() => Database.GetCollection<BsonDocument>("articles").InsertManyAsync(
        [new BsonDocument("title", "hello atlas search"), new BsonDocument("title", "something else")]);
}

public class SearchIndexesTests : AppPageTest, IClassFixture<ArticlesDatabase>
{
    private const string Index = "e2e_default";

    [E2EFact(Timeout = 180_000)]
    public async Task Create_wait_for_READY_edit_and_delete_a_search_index()
    {
        await Page.GotoAsync("/search-indexes");
        await Expect(Page.Locator("#si-loading")).ToBeHiddenAsync();
        var save = Page.Locator("#si-save");
        var message = Page.Locator("#si-message");

        // Create from the first template.
        await Page.Locator("#si-new").ClickAsync();
        await Page.Locator("#si-db").FillAsync(ArticlesDatabase.Name);
        await Page.Locator("#si-coll").FillAsync("articles");
        await Page.Locator("#si-name").FillAsync(Index);
        await Expect(save).ToBeEnabledAsync();
        await save.ClickAsync();
        await Expect(message).ToContainTextAsync($"Created {Index}");

        var row = Page.Locator($"tr[data-index='{ArticlesDatabase.Name}.articles/{Index}']");
        await Expect(row).ToBeVisibleAsync();
        // mongot builds it, the page refreshes on its own.
        await Expect(row.Locator(".si-badge")).ToHaveTextAsync("READY", new() { Timeout = 60_000 });
        await Expect(row).ToContainTextAsync("Yes");

        // The index really answers $search.
        var search = BsonDocument.Parse($$"""{ $search: { index: "{{Index}}", text: { query: "hello", path: "title" } } }""");
        var hits = await Stack.Mongo.GetDatabase(ArticlesDatabase.Name).GetCollection<BsonDocument>("articles")
            .Aggregate<BsonDocument>(new[] { search }).ToListAsync();
        Assert.Single(hits);

        // Edit: an invalid definition is refused in the editor, a valid one is saved.
        await row.Locator("[data-action='edit']").ClickAsync();
        await Page.Locator("#si-json").FillAsync("{ not json");
        await Expect(Page.Locator("#si-errors")).ToBeVisibleAsync();
        await Expect(save).ToBeDisabledAsync();
        await Page.Locator("#si-json").FillAsync(
            """{ "mappings": { "dynamic": false, "fields": { "title": { "type": "string" } } } }""");
        await Expect(save).ToBeEnabledAsync();
        await save.ClickAsync();
        await Expect(message).ToContainTextAsync($"Saved {Index}");
        await Expect(row.Locator(".si-badge")).ToHaveTextAsync("READY", new() { Timeout = 60_000 });

        // Delete asks first.
        await row.Locator("[data-action='delete']").ClickAsync();
        await row.Locator("[data-action='cancel-delete']").ClickAsync();
        await Expect(row).ToBeVisibleAsync();
        await row.Locator("[data-action='delete']").ClickAsync();
        await row.Locator("[data-action='confirm-delete']").ClickAsync();
        await Expect(row).ToHaveCountAsync(0, new() { Timeout = 60_000 });
    }
}
