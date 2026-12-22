using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using MongoDB.Bson;
using MongoDB.Driver;

namespace DbOversight.E2E.Tests;

/// <summary>Runs only with DB_OVERSIGHT_SCREENSHOTS=1.</summary>
public sealed class ScreenshotsFactAttribute : FactAttribute
{
    public ScreenshotsFactAttribute([CallerFilePath] string? file = null, [CallerLineNumber] int line = -1)
        : base(file, line)
    {
        Timeout = 180_000;
        if (!ShopDatabase.Wanted)
        {
            Skip = "Set DB_OVERSIGHT_E2E=1 and DB_OVERSIGHT_SCREENSHOTS=1 to take screenshots of every page.";
        }
    }
}

public sealed class ShopDatabase() : DatabaseFixture(Name)
{
    public const string Name = "shop_demo";

    public static bool Wanted => Stack.Enabled && Environment.GetEnvironmentVariable("DB_OVERSIGHT_SCREENSHOTS") == "1";

    protected override async Task SeedAsync()
    {
        if (!Wanted)
        {
            return;
        }
        var products = Database.GetCollection<BsonDocument>("products");
        var orders = Database.GetCollection<BsonDocument>("orders");
        await products.InsertManyAsync(Enumerable.Range(0, 300).Select(i => new BsonDocument
        {
            { "name", $"Widget {i}" }, { "description", $"A useful widget number {i}" }, { "category", i % 6 },
        }));
        await orders.InsertManyAsync(Enumerable.Range(0, 800).Select(i => new BsonDocument
        {
            { "customerId", i % 40 }, { "status", i % 3 == 0 ? "open" : "paid" }, { "total", i },
        }));
        await products.SearchIndexes.CreateOneAsync(
            new CreateSearchIndexModel("products_text", BsonDocument.Parse("{ mappings: { dynamic: true } }")));
        await products.SearchIndexes.CreateOneAsync(new CreateSearchIndexModel(
            "products_name", BsonDocument.Parse("""{ mappings: { dynamic: false, fields: { name: { type: "string" } } } }""")));
        await Stack.WaitForProfilingAsync(Database);
        await orders.Find(BsonDocument.Parse("""{ customerId: 7, status: "paid" }""")).Sort(new BsonDocument("total", -1)).ToListAsync();
        await orders.Find(BsonDocument.Parse("""{ status: "open" }""")).Sort(new BsonDocument("total", 1)).Limit(20).ToListAsync();
    }
}

/// <summary>Takes a screenshot of every page with sample data, for the documentation. Images go to ./screenshots.</summary>
[Trait("Category", "Screenshots")]
public class Screenshots : AppPageTest, IClassFixture<ShopDatabase>
{
    public override BrowserNewContextOptions ContextOptions() =>
        new(base.ContextOptions()) { ViewportSize = new() { Width = 1280, Height = 900 } };

    [ScreenshotsFact]
    public async Task Capture_every_page()
    {
        await Page.GotoAsync("/search-indexes");
        var badges = Page.Locator($"tr[data-index^='{ShopDatabase.Name}.'] .si-badge");
        await Expect(badges).ToHaveTextAsync(["READY", "READY"], new() { Timeout = 60_000 });
        await Page.WaitForTimeoutAsync(6000);
        await ShootAsync("search-indexes");
        await Page.Locator("#si-new").ClickAsync();
        await Page.Locator("#si-db").FillAsync(ShopDatabase.Name);
        await Page.Locator("#si-coll").FillAsync("products");
        await Page.Locator("#si-name").FillAsync("new_index");
        await ShootAsync("search-indexes-editor");

        await Page.GotoAsync($"/search-tester?index={Uri.EscapeDataString($"{ShopDatabase.Name}.products/products_text")}");
        await Page.Locator("#st-text").FillAsync("useful widget 42");
        await Page.Locator("#st-run").ClickAsync();
        await Expect(Page.Locator("#st-timing")).ToBeVisibleAsync();
        await ShootAsync("search-tester");

        await Page.GotoAsync("/slow-queries");
        await Expect(Page.GetByText("customerId").First).ToBeVisibleAsync(new() { Timeout = 60_000 });
        await ShootAsync("slow-queries");

        await Page.GotoAsync("/index-advice");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Suggested indexes" })).ToBeVisibleAsync();
        await Expect(Page.Locator("section.card").First).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await ShootAsync("index-advice");

        await Page.GotoAsync("/setup");
        await Expect(Page.GetByText("Everything is set up.")).ToBeVisibleAsync(new() { Timeout = 60_000 });
        await ShootAsync("setup");

        await Page.GotoAsync("/");
        await Expect(Page.Locator("figure[data-series='mongot:heap_used_bytes'] svg")).ToBeVisibleAsync(new() { Timeout = 60_000 });
        await Page.WaitForTimeoutAsync(20_000); // a few polls so the charts have lines
        await ShootAsync("overview");

        await Page.GotoAsync("/backups");
        await ShootAsync("backups");
    }

    private Task ShootAsync(string name) => Page.ScreenshotAsync(new()
    {
        Path = Path.Combine(Stack.ProjectFolder, "screenshots", $"{name}.png"),
        FullPage = true,
    });
}
