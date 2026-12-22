using DbOversight.Core.Indexes;

namespace DbOversight.Core.Tests.Indexes;

public class IndexPlanTests
{
    /// <summary>Fields written as "a b": a leading minus is a descending sort.</summary>
    private static IndexPlan Plan(string equality = "", string sort = "", string range = "")
    {
        static IEnumerable<IndexKey> Keys(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(f => f[0] == '-' ? new IndexKey(f[1..], "-1") : new IndexKey(f, "1"));
        return IndexPlan.From(Keys(equality), Keys(sort), Keys(range));
    }

    private static string? Serve(IndexPlan index, IndexPlan need) => index.ServeAlso(need) is { } p ? Ix.Text(p.Keys) : null;

    [Fact]
    public void Equality_fields_can_come_in_any_order() =>
        Assert.Equal("a:1, b:1", Serve(Plan("a b"), Plan("b a")));

    [Fact]
    public void A_shorter_need_moves_its_fields_to_the_front() =>
        Assert.Equal("c:1, a:1, b:1, s:1", Serve(Plan("a b c", "s"), Plan("c")));

    [Fact]
    public void A_need_can_span_blocks() =>
        Assert.Equal("a:1, s:1, r:1", Serve(Plan("a", "s", "r"), Plan("a s")));

    [Fact]
    public void A_need_cannot_skip_a_sort_field() =>
        Assert.Null(Serve(Plan("a", "s t"), Plan("a t")));

    [Fact]
    public void A_need_cannot_use_part_of_a_block_and_then_a_later_one() =>
        Assert.Null(Serve(Plan("a b", "s"), Plan("a s")));

    [Fact]
    public void A_need_with_more_fields_than_the_index_is_not_served() =>
        Assert.Null(Serve(Plan("a"), Plan("a b")));

    [Theory]
    [InlineData("s -t", "s -t", true)]
    [InlineData("s -t", "-s t", true)]
    [InlineData("s -t", "s t", false)]
    public void Sort_directions_must_all_match_or_all_be_reversed(string index, string need, bool served) =>
        Assert.Equal(served, Serve(Plan("a", index), Plan("a", need)) is not null);

    [Fact]
    public void Directions_do_not_matter_for_an_equality_need() =>
        Assert.NotNull(Serve(Plan("", "s -t"), Plan("s t")));

    [Fact]
    public void Narrowing_twice_keeps_both_promises()
    {
        var plan = Plan("a b c").ServeAlso(Plan("b"))!;
        Assert.Equal("b:1, c:1, a:1", Serve(plan, Plan("b c")));
        Assert.Null(Serve(plan, Plan("a")));
    }
}
