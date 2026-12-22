using System.Text.RegularExpressions;
using DbOversight.Core.Navigation;
using Microsoft.Playwright;

namespace DbOversight.E2E.Tests;

public class NavigationTests : AppPageTest
{
    [E2EFact]
    public async Task Every_nav_link_opens_its_page()
    {
        await Page.GotoAsync("/");
        var menu = Page.GetByRole(AriaRole.Navigation, new() { Name = "Main" });
        foreach (var item in NavItems.All)
        {
            await menu.GetByRole(AriaRole.Link, new() { Name = item.Title }).ClickAsync();
            await Expect(Page).ToHaveURLAsync(new Regex(Regex.Escape(item.Href) + "$"));
            await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1, Name = item.Title })).ToBeVisibleAsync();
        }
    }

    [E2EFact]
    public async Task An_unknown_address_shows_the_not_found_page()
    {
        var response = await Page.GotoAsync("/no-such-page");
        Assert.Equal(404, response?.Status);
    }

    [E2EFact]
    public async Task Health_endpoints_answer()
    {
        foreach (var path in new[] { "/healthz", "/healthz/mongot", "/healthz/setup" })
        {
            var response = await Context.APIRequest.GetAsync(path);
            Assert.True(response.Ok, $"{path} returned {response.Status}");
        }
    }
}
