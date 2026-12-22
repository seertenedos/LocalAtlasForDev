using DbOversight.Core.Models;
using DbOversight.Core.Search;

namespace DbOversight.Core.Tests.Search;

public class SearchIndexStatusParserTests
{
    [Theory]
    [InlineData("PENDING", SearchIndexStatus.Pending)]
    [InlineData("BUILDING", SearchIndexStatus.Building)]
    [InlineData("READY", SearchIndexStatus.Ready)]
    [InlineData("STALE", SearchIndexStatus.Stale)]
    [InlineData("FAILED", SearchIndexStatus.Failed)]
    [InlineData("DELETING", SearchIndexStatus.Deleting)]
    [InlineData("DOES_NOT_EXIST", SearchIndexStatus.DoesNotExist)]
    [InlineData("ready", SearchIndexStatus.Ready)]
    public void Maps_documented_statuses(string raw, SearchIndexStatus expected) =>
        Assert.Equal(expected, SearchIndexStatusParser.Parse(raw));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("SOMETHING_NEW")]
    public void Unknown_or_missing_status_is_Unknown_not_an_exception(string? raw) =>
        Assert.Equal(SearchIndexStatus.Unknown, SearchIndexStatusParser.Parse(raw));

    [Theory]
    [InlineData("search", SearchIndexType.Search)]
    [InlineData("vectorSearch", SearchIndexType.VectorSearch)]
    [InlineData(null, SearchIndexType.Search)]
    public void Maps_index_type_with_search_as_the_server_default(string? raw, SearchIndexType expected) =>
        Assert.Equal(expected, SearchIndexStatusParser.ParseType(raw));

    [Theory]
    [InlineData(SearchIndexType.Search, "search")]
    [InlineData(SearchIndexType.VectorSearch, "vectorSearch")]
    public void Formats_index_type_as_the_server_spells_it(SearchIndexType type, string expected) =>
        Assert.Equal(expected, SearchIndexStatusParser.FormatType(type));
}
