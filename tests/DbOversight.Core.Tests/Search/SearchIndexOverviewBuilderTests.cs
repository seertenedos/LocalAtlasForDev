using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Search;

namespace DbOversight.Core.Tests.Search;

public class SearchIndexOverviewBuilderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 5, 0, 0, TimeSpan.Zero);

    private static SearchIndexInfo Index(string name, SearchIndexStatus status, bool queryable = false, string? id = null,
        string db = "app", string coll = "items") =>
        new(db, coll, name, SearchIndexType.Search, status, queryable, "{}", id ?? name);

    private static DiskAssessmentResult Disk(double usedPercent) =>
        DiskAssessment.Evaluate(new DiskUsage(1000, (long)(1000 - usedPercent * 10)));

    [Fact]
    public void Rows_are_sorted_by_namespace_then_name_and_joined_to_metrics()
    {
        var o = SearchIndexOverviewBuilder.Build(
            [Index("b", SearchIndexStatus.Ready, true, coll: "z"), Index("a", SearchIndexStatus.Ready, true, id: "x1", coll: "z"), Index("c", SearchIndexStatus.Ready, true, db: "aaa")],
            new Dictionary<string, IndexMetrics> { ["x1"] = new(10, 2, 0) },
            Disk(50), MongotReadiness.Ready, [], Now);

        Assert.Equal(["c", "a", "b"], o.Rows.Select(r => r.Index.Name));
        Assert.Equal(new IndexMetrics(10, 2, 0), o.Rows[1].Metrics);
        Assert.Null(o.Rows[2].Metrics);
        Assert.Null(o.Banner);
        Assert.All(o.Rows, r => Assert.Null(r.DiskWarning));
        Assert.Equal(Now, o.LoadedAt);
    }

    [Theory]
    [InlineData(SearchIndexStatus.Pending)]
    [InlineData(SearchIndexStatus.Building)]
    public void Pending_or_building_index_gets_a_disk_warning_when_disk_is_nearly_full(SearchIndexStatus status)
    {
        var o = SearchIndexOverviewBuilder.Build([Index("a", status), Index("b", SearchIndexStatus.Ready, true)],
            null, Disk(86), MongotReadiness.Ready, [], Now);

        Assert.Contains("85%", o.Rows[0].DiskWarning);
        Assert.Null(o.Rows[1].DiskWarning);
        Assert.Contains("85%", o.Banner);
    }

    [Fact]
    public void Warning_level_disk_also_flags_pending_indexes()
    {
        var o = SearchIndexOverviewBuilder.Build([Index("a", SearchIndexStatus.Pending)], null, Disk(81), MongotReadiness.Ready, [], Now);
        Assert.NotNull(o.Rows[0].DiskWarning);
        Assert.NotNull(o.Banner);
    }

    [Fact]
    public void Mongot_not_serving_flags_pending_indexes_even_when_disk_looks_fine()
    {
        var o = SearchIndexOverviewBuilder.Build([Index("a", SearchIndexStatus.Pending)], null, Disk(40), MongotReadiness.NotServing, [], Now);
        Assert.Contains("not ready", o.Rows[0].DiskWarning);
        Assert.Contains("not ready", o.Banner);
    }

    [Fact]
    public void Unknown_disk_with_ready_mongot_raises_no_warning()
    {
        var o = SearchIndexOverviewBuilder.Build([Index("a", SearchIndexStatus.Pending)], null, null, MongotReadiness.Ready, [], Now);
        Assert.Null(o.Rows[0].DiskWarning);
        Assert.Null(o.Banner);
    }

    [Fact]
    public void Mongot_unreachable_shows_a_banner()
    {
        var o = SearchIndexOverviewBuilder.Build([], null, null, MongotReadiness.Unreachable, [], Now);
        Assert.Contains("unreachable", o.Banner);
    }

    [Fact]
    public void Problems_are_carried_through()
    {
        var o = SearchIndexOverviewBuilder.Build([], null, null, MongotReadiness.Ready, ["metrics failed"], Now);
        Assert.Equal(["metrics failed"], o.Problems);
    }

    [Theory]
    [InlineData(SearchIndexStatus.Ready, true, true)]
    [InlineData(SearchIndexStatus.Failed, false, true)]
    [InlineData(SearchIndexStatus.DoesNotExist, false, true)]
    [InlineData(SearchIndexStatus.Pending, false, false)]
    [InlineData(SearchIndexStatus.Building, false, false)]
    [InlineData(SearchIndexStatus.Deleting, false, false)]
    [InlineData(SearchIndexStatus.Stale, true, false)]
    [InlineData(SearchIndexStatus.Unknown, false, false)]
    public void Settled_means_nothing_more_will_change_without_user_action(SearchIndexStatus status, bool queryable, bool settled) =>
        Assert.Equal(settled, new SearchIndexRow(Index("a", status, queryable), null, null).IsSettled);

    [Fact]
    public void Refreshes_fast_while_anything_is_moving_and_slowly_when_settled()
    {
        var settled = SearchIndexOverviewBuilder.Build([Index("a", SearchIndexStatus.Ready, true)], null, null, MongotReadiness.Ready, [], Now);
        var moving = SearchIndexOverviewBuilder.Build([Index("a", SearchIndexStatus.Building)], null, null, MongotReadiness.Ready, [], Now);
        var notReady = SearchIndexOverviewBuilder.Build([], null, null, MongotReadiness.NotServing, [], Now);

        Assert.Equal(SearchIndexRefreshPolicy.Slow, SearchIndexRefreshPolicy.Interval(settled));
        Assert.Equal(SearchIndexRefreshPolicy.Fast, SearchIndexRefreshPolicy.Interval(moving));
        Assert.Equal(SearchIndexRefreshPolicy.Fast, SearchIndexRefreshPolicy.Interval(notReady));
        Assert.True(SearchIndexRefreshPolicy.Fast < SearchIndexRefreshPolicy.Slow);
    }
}
