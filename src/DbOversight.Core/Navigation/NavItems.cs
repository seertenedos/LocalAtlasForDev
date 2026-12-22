namespace DbOversight.Core.Navigation;

/// <summary>One entry in the app's side navigation.</summary>
public sealed record NavItem(string Title, string Href, bool ExactMatch = false, bool ComingSoon = false);

/// <summary>The pages of the app, in display order. Each page lives in Web/Components/Pages.</summary>
public static class NavItems
{
    public static IReadOnlyList<NavItem> All { get; } =
    [
        new("Overview", "/", ExactMatch: true),
        new("Setup", "/setup"),
        new("Search indexes", "/search-indexes"),
        new("Search tester", "/search-tester"),
        new("Slow queries", "/slow-queries"),
        new("Index advice", "/index-advice"),
        new("Backups", "/backups"),
    ];
}
