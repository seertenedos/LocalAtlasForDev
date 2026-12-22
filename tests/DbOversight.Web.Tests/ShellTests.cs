using System.Net;
using DbOversight.Core.Navigation;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DbOversight.Web.Tests;

public class ShellTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    public static TheoryData<string> Routes => new(NavItems.All.Select(i => i.Href));

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Every_nav_destination_renders_inside_the_shell(string href)
    {
        var response = await factory.CreateClient().GetAsync(href);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        foreach (var item in NavItems.All)
            Assert.Contains($"href=\"{item.Href}\"", html);
    }

    [Fact]
    public async Task Current_page_is_highlighted_in_the_nav()
    {
        var html = await factory.CreateClient().GetStringAsync("/slow-queries");
        Assert.Matches("<a[^>]*href=\"/slow-queries\"[^>]*aria-current=\"page\"", html);
        Assert.DoesNotMatch("<a[^>]*href=\"/setup\"[^>]*aria-current=\"page\"", html);
    }

    [Fact]
    public async Task Backups_page_is_live_rather_than_coming_soon()
    {
        var html = await factory.CreateClient().GetStringAsync("/backups");
        Assert.Contains("<h1>Backups</h1>", html);
        Assert.DoesNotContain("Coming soon", html);
    }

    [Fact]
    public async Task Unknown_route_shows_not_found_page()
    {
        var response = await factory.CreateClient().GetAsync("/nope");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
