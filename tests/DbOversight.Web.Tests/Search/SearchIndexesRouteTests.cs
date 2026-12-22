using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DbOversight.Web.Tests.Search;

public class SearchIndexesRouteTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Page_is_served_and_interactive_without_touching_mongo_during_prerender()
    {
        var response = await factory.CreateClient().GetAsync("/search-indexes");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Search indexes", html);
        Assert.Contains("<!--Blazor:", html);
    }
}
