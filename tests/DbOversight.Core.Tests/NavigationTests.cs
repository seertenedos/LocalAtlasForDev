using DbOversight.Core.Navigation;

namespace DbOversight.Core.Tests;

public class NavigationTests
{
    [Fact]
    public void Lists_every_planned_page_in_display_order()
    {
        Assert.Equal(
            ["Overview", "Setup", "Search indexes", "Search tester", "Slow queries", "Index advice", "Backups"],
            NavItems.All.Select(i => i.Title));
    }

    [Fact]
    public void Overview_is_the_root_and_the_only_exact_match()
    {
        var overview = NavItems.All[0];
        Assert.Equal("/", overview.Href);
        Assert.True(overview.ExactMatch);
        Assert.All(NavItems.All.Skip(1), i => Assert.False(i.ExactMatch));
    }

    [Fact]
    public void Hrefs_are_unique_and_rooted()
    {
        Assert.Equal(NavItems.All.Count, NavItems.All.Select(i => i.Href).Distinct().Count());
        Assert.All(NavItems.All, i => Assert.StartsWith("/", i.Href));
    }

    [Fact]
    public void No_page_is_marked_as_coming_soon()
    {
        Assert.DoesNotContain(NavItems.All, i => i.ComingSoon);
    }
}
