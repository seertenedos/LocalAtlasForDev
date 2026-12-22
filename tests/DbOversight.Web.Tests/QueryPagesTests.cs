using System.Net;
using DbOversight.Core.Ports;
using DbOversight.Core.Queries;
using DbOversight.Core.Tests;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace DbOversight.Web.Tests;

/// <summary>Renders the Slow queries and Index advice pages over a fake database and reads the HTML.</summary>
public class QueryPagesTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Ts = "\"ts\":{\"$date\":\"2026-12-21T05:00:00.000Z\"}";
    private const string Scan = """{"op":"query","ns":"shop.orders","command":{"find":"orders","filter":{"customerId":7},"sort":{"createdAt":-1}},"keysExamined":0,"docsExamined":2000,"nreturned":40,"hasSortStage":true,"micros":2500,"planSummary":"COLLSCAN",TS,"appName":"orders-api"}""";
    private const string Efficient = """{"op":"query","ns":"shop.orders","command":{"find":"orders","filter":{"status":"paid"}},"keysExamined":10,"docsExamined":10,"nreturned":10,"micros":300,"planSummary":"IXSCAN { status: 1 }",TS}""";
    private const string Regex = """{"op":"query","ns":"shop.orders","command":{"find":"orders","filter":{"name":{"$regularExpression":{"pattern":"^n1","options":""}}}},"docsExamined":2000,"nreturned":110,"micros":900,"planSummary":"COLLSCAN",TS}""";
    private const string Search = """{"op":"command","ns":"shop.orders","command":{"aggregate":"orders","pipeline":[{"$search":{"text":{"query":"red","path":"name"}}},{"$limit":5}],"cursor":{}},"docsExamined":0,"nreturned":5,"micros":4100,"queryShapeHash":"AB12",TS}""";

    private const string IdIndex = """{"name":"_id_","key":{"_id":1},"accesses":{"ops":{"$numberLong":"9"},"since":{"$date":"2026-12-21T01:00:00Z"}},"spec":{"v":2,"key":{"_id":1},"name":"_id_"}}""";
    private const string StatusIndex = """{"name":"status_1","key":{"status":1},"accesses":{"ops":{"$numberLong":"0"},"since":{"$date":"2026-12-21T01:00:00Z"}},"spec":{"v":2,"key":{"status":1},"name":"status_1"}}""";
    private const string StatusTotalIndex = """{"name":"status_1_total_-1","key":{"status":1,"total":-1},"accesses":{"ops":{"$numberLong":"3"},"since":{"$date":"2026-12-21T01:00:00Z"}},"spec":{"v":2,"key":{"status":1,"total":-1},"name":"status_1_total_-1"}}""";

    private async Task<string> Page(string path, FakeMongoAdmin admin)
    {
        var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IMongoAdmin>();
            services.AddSingleton<IMongoAdmin>(admin);
            // The test polls once itself, so the page content does not depend on timing.
            services.RemoveAll<IHostedService>();
        }));
        await app.Services.GetRequiredService<SlowQueryMonitor>().PollAsync(CancellationToken.None);
        var response = await app.CreateClient().GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static FakeMongoAdmin Admin(params string[] profile)
    {
        var admin = new FakeMongoAdmin();
        admin.AddProfile("shop", profile.Select(p => p.Replace("TS", Ts)).ToArray());
        admin.AddIndexStats("shop", "orders", IdIndex, StatusIndex, StatusTotalIndex);
        return admin;
    }

    // Slow queries

    [Fact]
    public async Task Slow_queries_lists_shapes_with_the_worst_ratio_first()
    {
        var html = await Page("/slow-queries", Admin(Efficient, Scan, Regex));

        var scan = html.IndexOf("""find {"customerId":"?"} sort {"createdAt":-1}""", StringComparison.Ordinal);
        var regex = html.IndexOf("""find {"name":{"$regex":"?"}}""", StringComparison.Ordinal);
        var efficient = html.IndexOf("""find {"status":"?"}""", StringComparison.Ordinal);
        Assert.True(scan > 0 && regex > scan && efficient > regex, "expected ratio order 50, 18.2, 1");
        Assert.Contains("shop.orders", html);
        Assert.Contains(">50<", html);
        Assert.Contains("Collection scan", html);
        Assert.Contains("In-memory sort", html);
    }

    [Fact]
    public async Task Slow_queries_shows_an_example_with_real_values()
    {
        var html = await Page("/slow-queries", Admin(Scan));

        Assert.Contains("""{"find":"orders","filter":{"customerId":7},"sort":{"createdAt":-1}}""", html);
    }

    [Fact]
    public async Task Search_queries_have_their_own_section_and_no_plan()
    {
        var html = await Page("/slow-queries", Admin(Search, Scan));

        var heading = html.IndexOf("Search queries", StringComparison.Ordinal);
        var row = html.IndexOf("""aggregate [{"$search":""", StringComparison.Ordinal);
        Assert.True(heading > 0 && row > heading);
        Assert.Contains("answered by the search engine", html);
    }

    [Fact]
    public async Task Slow_queries_explains_itself_when_nothing_has_been_profiled()
    {
        var html = await Page("/slow-queries", Admin());

        Assert.Contains("No queries have been profiled yet", html);
        Assert.Contains("href=\"/setup\"", html);
    }

    [Fact]
    public async Task Slow_queries_shows_the_database_error_when_the_profiler_cannot_be_read()
    {
        var admin = Admin();
        admin.Failure = new MongoAdminException(MongoAdminFailure.Unreachable, "No server at localhost:27017");

        var html = await Page("/slow-queries", admin);

        Assert.Contains("No server at localhost:27017", html);
    }

    // Index advice

    [Fact]
    public async Task Index_advice_suggests_an_index_with_its_reason_its_queries_and_a_command()
    {
        var html = await Page("/index-advice", Admin(Scan));

        Assert.Contains("""{ customerId: 1, createdAt: -1 }""", html);
        Assert.Contains("equality on customerId; sort on createdAt", html);
        Assert.Contains("""db.getSiblingDB("shop").getCollection("orders").createIndex({ "customerId": 1, "createdAt": -1 })""", html);
        Assert.Contains("""find {"customerId":"?"} sort {"createdAt":-1}""", html);
        Assert.Contains("suggestion", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Index_advice_says_why_it_declined()
    {
        var html = await Page("/index-advice", Admin(Regex));

        Assert.Contains("No suggestion for these", html);
        Assert.Contains("regular expression", html);
    }

    [Fact]
    public async Task Index_advice_lists_unused_indexes_with_how_long_they_were_watched()
    {
        var html = await Page("/index-advice", Admin());

        var section = html[html.IndexOf("Unused indexes", StringComparison.Ordinal)..];
        Assert.Contains("status_1", section);
        Assert.Contains("2026-12-21 01:00 UTC", section);
        Assert.Contains("development traffic", section);
    }

    [Fact]
    public async Task Index_advice_lists_redundant_indexes_with_the_index_that_covers_them()
    {
        var html = await Page("/index-advice", Admin());

        var section = html[html.IndexOf("Redundant indexes", StringComparison.Ordinal)..];
        Assert.Contains("status_1", section);
        Assert.Contains("status_1_total_-1", section);
    }

    [Fact]
    public async Task Index_advice_shows_the_database_error_when_indexes_cannot_be_read()
    {
        var admin = Admin();
        admin.Failure = new MongoAdminException(MongoAdminFailure.Unauthorized, "not authorized on shop");

        var html = await Page("/index-advice", admin);

        Assert.Contains("not authorized on shop", html);
    }

    [Fact]
    public async Task Index_advice_with_nothing_to_report_says_so()
    {
        var admin = new FakeMongoAdmin();
        admin.AddIndexStats("shop", "orders", IdIndex);

        var html = await Page("/index-advice", admin);

        Assert.Contains("No index suggestions", html);
        Assert.Contains("No unused indexes", html);
        Assert.Contains("No redundant indexes", html);
    }
}
