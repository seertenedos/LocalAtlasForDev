using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LocalAtlas.Web.Tests;

public class WebSmokeTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Healthz_returns_ok_without_touching_mongo_or_mongot()
    {
        var response = await factory.CreateClient().GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Home_page_renders()
    {
        var response = await factory.CreateClient().GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("LocalAtlas", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Home_page_is_interactive_so_the_mongot_check_can_run()
    {
        var html = await factory.CreateClient().GetStringAsync("/");
        Assert.Contains("<!--Blazor:", html);
    }
}
