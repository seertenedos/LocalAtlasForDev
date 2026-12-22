using DbOversight.Core.Indexes;

namespace DbOversight.Core.Tests.Indexes;

public class IndexUsageAnalyzerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<CollectionIndexes> Orders(params IndexInfo[] indexes) =>
        [new CollectionIndexes("shop", "orders", [Ix.Id with { Ops = 0, Since = Now.AddHours(-3) }, .. indexes])];

    private static IndexInfo Used(IndexInfo index, long ops) => index with { Ops = ops, Since = Now.AddHours(-3) };

    // Unused

    [Fact]
    public void An_index_with_no_recorded_use_is_unused()
    {
        var unused = Assert.Single(IndexUsageAnalyzer.FindUnused(Orders(Used(Ix.Index("status_1", "status"), 0)), Now));

        Assert.Equal("shop", unused.Database);
        Assert.Equal("orders", unused.Collection);
        Assert.Equal("status_1", unused.Index.Name);
        Assert.Equal(TimeSpan.FromHours(3), unused.TrackedFor);
        Assert.Null(unused.Caution);
    }

    [Fact]
    public void A_used_index_is_not_reported()
    {
        Assert.Empty(IndexUsageAnalyzer.FindUnused(Orders(Used(Ix.Index("status_1", "status"), 12)), Now));
    }

    [Fact]
    public void A_hidden_index_is_not_reported_because_nothing_can_use_it()
    {
        Assert.Empty(IndexUsageAnalyzer.FindUnused(Orders(Used(Ix.Index("status_1", "status") with { Hidden = true }, 0)), Now));
    }

    [Fact]
    public void The_id_index_is_never_reported()
    {
        Assert.Empty(IndexUsageAnalyzer.FindUnused(Orders(), Now));
    }

    [Fact]
    public void An_index_without_usage_figures_is_not_reported()
    {
        Assert.Empty(IndexUsageAnalyzer.FindUnused(Orders(Ix.Index("status_1", "status")), Now));
    }

    [Fact]
    public void Unique_and_ttl_indexes_carry_a_caution_because_they_do_more_than_speed_up_queries()
    {
        var unused = IndexUsageAnalyzer.FindUnused(Orders(
            Used(Ix.Index("email_1", "email") with { Unique = true }, 0),
            Used(Ix.Index("expires_1", "expires") with { TtlSeconds = 3600 }, 0)), Now);

        Assert.Contains("unique", unused.Single(u => u.Index.Name == "email_1").Caution);
        Assert.Contains("expire", unused.Single(u => u.Index.Name == "expires_1").Caution);
    }

    // Redundant

    [Fact]
    public void An_index_that_is_a_prefix_of_another_is_redundant()
    {
        var redundant = Assert.Single(IndexUsageAnalyzer.FindRedundant(Orders(
            Ix.Index("a_1", "a"), Ix.Index("a_1_b_1", "a", "b"))));

        Assert.Equal("a_1", redundant.Index.Name);
        Assert.Equal("a_1_b_1", redundant.CoveredBy.Name);
    }

    [Fact]
    public void A_two_field_prefix_is_redundant_when_directions_match_or_are_all_reversed()
    {
        Assert.Single(IndexUsageAnalyzer.FindRedundant(Orders(Ix.Index("p", "a", "-b"), Ix.Index("full", "a", "-b", "c"))));
        Assert.Single(IndexUsageAnalyzer.FindRedundant(Orders(Ix.Index("p", "-a", "b"), Ix.Index("full", "a", "-b", "c"))));
        Assert.Empty(IndexUsageAnalyzer.FindRedundant(Orders(Ix.Index("p", "a", "b"), Ix.Index("full", "a", "-b", "c"))));
    }

    [Fact]
    public void Indexes_that_share_fields_but_not_a_prefix_are_not_redundant()
    {
        Assert.Empty(IndexUsageAnalyzer.FindRedundant(Orders(Ix.Index("b_1", "b"), Ix.Index("a_1_b_1", "a", "b"))));
    }

    public static TheoryData<IndexInfo> PrefixIndexesWithTheirOwnJob => new()
    {
        Ix.Index("a_1", "a") with { Unique = true },
        Ix.Index("a_1", "a") with { Sparse = true },
        Ix.Index("a_1", "a") with { Partial = true },
        Ix.Index("a_1", "a") with { TtlSeconds = 60 },
        Ix.Index("a_1", "a") with { HasCollation = true },
        Ix.Index("a_1", "a") with { Hidden = true },
        new IndexInfo { Name = "a_hashed", Keys = [new IndexKey("a", "hashed")] },
    };

    [Theory]
    [MemberData(nameof(PrefixIndexesWithTheirOwnJob))]
    public void A_prefix_index_with_its_own_job_is_not_redundant(IndexInfo prefix)
    {
        Assert.Empty(IndexUsageAnalyzer.FindRedundant(Orders(prefix, Ix.Index("a_1_b_1", "a", "b"))));
    }

    public static TheoryData<IndexInfo> LongerIndexesThatCannotStandIn => new()
    {
        Ix.Index("a_1_b_1", "a", "b") with { Partial = true },
        Ix.Index("a_1_b_1", "a", "b") with { Sparse = true },
        Ix.Index("a_1_b_1", "a", "b") with { Hidden = true },
        Ix.Index("a_1_b_1", "a", "b") with { HasCollation = true },
        new IndexInfo { Name = "a_1_b_text", Keys = [new IndexKey("a", "1"), new IndexKey("b", "text")] },
    };

    [Theory]
    [MemberData(nameof(LongerIndexesThatCannotStandIn))]
    public void A_longer_index_that_cannot_serve_every_query_does_not_make_the_prefix_redundant(IndexInfo longer)
    {
        Assert.Empty(IndexUsageAnalyzer.FindRedundant(Orders(Ix.Index("a_1", "a"), longer)));
    }

    [Fact]
    public void The_id_index_is_never_redundant()
    {
        Assert.Empty(IndexUsageAnalyzer.FindRedundant(Orders(Ix.Index("id_a", "_id", "a"))));
    }

    [Fact]
    public void Each_redundant_index_is_reported_once_against_the_shortest_index_that_covers_it()
    {
        var redundant = IndexUsageAnalyzer.FindRedundant(Orders(
            Ix.Index("a", "a"), Ix.Index("abc", "a", "b", "c"), Ix.Index("ab", "a", "b")));

        Assert.Equal(["a -> ab", "ab -> abc"], redundant.Select(r => $"{r.Index.Name} -> {r.CoveredBy.Name}").Order());
    }

    // The two lists together

    [Fact]
    public void A_used_index_covered_only_by_an_unused_one_says_to_keep_one_in_both_lists()
    {
        var orders = Orders(Used(Ix.Index("a_1", "a"), 9), Used(Ix.Index("a_1_b_1", "a", "b"), 0));

        Assert.Contains("Keep one", Assert.Single(IndexUsageAnalyzer.FindRedundant(orders)).Note);
        var caution = Assert.Single(IndexUsageAnalyzer.FindUnused(orders, Now)).Caution;
        Assert.Contains("a_1 is listed as redundant", caution);
        Assert.Contains("Keep one", caution);
    }

    [Fact]
    public void A_unique_unused_index_keeps_its_own_caution_beside_the_keep_one_note()
    {
        var orders = Orders(Used(Ix.Index("a_1", "a"), 9), Used(Ix.Index("a_1_b_1", "a", "b") with { Unique = true }, 0));

        var caution = Assert.Single(IndexUsageAnalyzer.FindUnused(orders, Now)).Caution;
        Assert.Contains("unique", caution);
        Assert.Contains("Keep one", caution);
    }

    [Fact]
    public void An_index_in_use_is_named_as_the_cover_before_an_unused_shorter_one()
    {
        var redundant = IndexUsageAnalyzer.FindRedundant(Orders(
            Used(Ix.Index("a", "a"), 9), Used(Ix.Index("ab", "a", "b"), 0), Used(Ix.Index("acd", "a", "c", "d"), 5)));

        Assert.Equal("acd", Assert.Single(redundant).CoveredBy.Name);
        Assert.Null(redundant[0].Note);
    }

    [Fact]
    public void When_neither_index_is_used_there_is_nothing_to_warn_about()
    {
        var orders = Orders(Used(Ix.Index("a_1", "a"), 0), Used(Ix.Index("a_1_b_1", "a", "b"), 0));

        Assert.Null(Assert.Single(IndexUsageAnalyzer.FindRedundant(orders)).Note);
        Assert.All(IndexUsageAnalyzer.FindUnused(orders, Now), u => Assert.Null(u.Caution));
    }
}
