using DbOversight.Core.Backups;
using DbOversight.Core.Models;

namespace DbOversight.Core.Tests.Backups;

public class SearchIndexRestorePlannerTests
{
    private const string Dynamic = """{ "mappings": { "dynamic": true } }""";
    private static SavedSearchIndex Saved(string name, string json = Dynamic, SearchIndexType type = SearchIndexType.Search) =>
        new("app", "items", name, type, json);
    private static SearchIndexInfo Current(string name, string json = Dynamic, SearchIndexType type = SearchIndexType.Search) =>
        new("app", "items", name, type, SearchIndexStatus.Ready, true, json);

    [Fact]
    public void Missing_indexes_are_created()
    {
        var plan = SearchIndexRestorePlanner.Plan([Saved("default")], []);
        Assert.Equal(SearchIndexRestoreAction.Create, Assert.Single(plan).Action);
    }

    [Fact]
    public void An_identical_index_is_left_alone_even_when_key_order_and_spacing_differ()
    {
        var plan = SearchIndexRestorePlanner.Plan(
            [Saved("default", """{"mappings":{"dynamic":true,"fields":{}}}""")],
            [Current("default", """{ "mappings": { "fields": {}, "dynamic": true } }""")]);
        Assert.Equal(SearchIndexRestoreAction.Unchanged, Assert.Single(plan).Action);
    }

    [Fact]
    public void A_changed_definition_is_updated()
    {
        var plan = SearchIndexRestorePlanner.Plan([Saved("default")], [Current("default", """{ "mappings": { "dynamic": false } }""")]);
        Assert.Equal(SearchIndexRestoreAction.Update, Assert.Single(plan).Action);
    }

    [Fact]
    public void A_different_type_under_the_same_name_is_replaced_because_update_cannot_change_type()
    {
        var plan = SearchIndexRestorePlanner.Plan([Saved("default")], [Current("default", "{}", SearchIndexType.VectorSearch)]);
        Assert.Equal(SearchIndexRestoreAction.Replace, Assert.Single(plan).Action);
    }

    [Fact]
    public void Indexes_are_matched_by_namespace_and_name()
    {
        var other = new SearchIndexInfo("app", "other", "default", SearchIndexType.Search, SearchIndexStatus.Ready, true, Dynamic);
        var plan = SearchIndexRestorePlanner.Plan([Saved("default")], [other]);
        Assert.Equal(SearchIndexRestoreAction.Create, Assert.Single(plan).Action);
    }

    [Fact]
    public void Unparseable_definitions_fall_back_to_text_comparison()
    {
        Assert.True(SearchIndexRestorePlanner.SameDefinition("not json", "not json"));
        Assert.False(SearchIndexRestorePlanner.SameDefinition("not json", Dynamic));
    }
}
