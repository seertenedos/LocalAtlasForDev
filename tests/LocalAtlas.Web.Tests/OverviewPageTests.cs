using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LocalAtlas.Web.Tests;

public class OverviewPageTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Overview_renders_charts_and_the_disk_caveat()
    {
        var response = await factory.CreateClient().GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Overview", html);
        Assert.Contains("data-series=\"disk:used_percent\"", html);
        Assert.Contains("data-series=\"disk:free_bytes\"", html);
        Assert.Contains("virtual disk", html);
        Assert.Contains("id=\"resources\"", html);
    }

    [Fact]
    public async Task Overview_is_interactive_so_charts_refresh()
    {
        var html = await factory.CreateClient().GetStringAsync("/");
        Assert.Contains("<!--Blazor:", html);
    }
}
