using System.Net;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Tests;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DbOversight.Web.Tests;

public class QueryCheckEndpointTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly FakeMongoAdmin _admin = new();

    private HttpClient Client(bool header = true)
    {
        var client = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IMongoAdmin>(_admin))).CreateClient();
        if (header) client.DefaultRequestHeaders.Add("X-DbOversight", "1");
        return client;
    }

    private void Query(string plan) => _admin.AddProfile("shop",
        $$"""{"op":"query","ns":"shop.orders","command":{"find":"orders","filter":{"c":1} },"docsExamined":9,"nreturned":1,"planSummary":"{{plan}}","ts":{"$date":"2026-12-21T05:00:00Z"} }""");

    [Theory]
    [InlineData("IXSCAN { c: 1 }", "", HttpStatusCode.OK, "PASSED")]
    [InlineData("COLLSCAN", "", HttpStatusCode.UnprocessableEntity, "FAILED")]
    [InlineData("COLLSCAN", "?allow=shop.orders&allow=shop.other", HttpStatusCode.OK, "PASSED")]
    [InlineData("COLLSCAN", "?format=json", HttpStatusCode.UnprocessableEntity, "\"verdict\":\"Failed\"")]
    public async Task Finish_status_carries_the_verdict(string plan, string query, HttpStatusCode status, string body)
    {
        var client = Client();
        var start = await client.PostAsync("/api/query-check/start?database=shop&database=crm", null);
        Assert.Equal("Query check started for crm, shop.\n", await start.Content.ReadAsStringAsync());
        Query(plan);
        _admin.AddProfile("crm", """{"op":"query","ns":"crm.a","command":{"find":"a","filter":{}},"planSummary":"EOF","ts":{"$date":"2026-12-21T05:00:00Z"} }""");

        var finish = await client.PostAsync("/api/query-check/finish" + query, null);
        Assert.Equal(status, finish.StatusCode);
        Assert.Contains(body, await finish.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("start?database=admin", HttpStatusCode.BadRequest)]
    [InlineData("start?database=a.b", HttpStatusCode.BadRequest)]
    [InlineData("finish?allow=orders", HttpStatusCode.BadRequest)]
    [InlineData("finish", HttpStatusCode.Conflict)]
    [InlineData("start", HttpStatusCode.OK)]
    public async Task Bad_requests_are_refused_in_words(string path, HttpStatusCode status)
    {
        var response = await Client().PostAsync("/api/query-check/" + path, null);
        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.False(string.IsNullOrWhiteSpace(body));
        Assert.DoesNotContain("<html", body);
    }

    [Fact]
    public async Task The_former_request_header_still_works()
    {
        var client = Client(header: false);
        client.DefaultRequestHeaders.Add("X-LocalAtlas", "1");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/query-check/start", null)).StatusCode);
    }

    [Fact]
    public async Task An_unreachable_database_and_a_missing_header_are_refused()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Client(header: false).PostAsync("/api/query-check/start", null)).StatusCode);
        _admin.Failure = new MongoAdminException(MongoAdminFailure.Unreachable, "no server");
        var response = await Client().PostAsync("/api/query-check/start?database=shop", null);
        // The fake fails its database list; a real outage does the same.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("no server", await response.Content.ReadAsStringAsync());
    }
}
