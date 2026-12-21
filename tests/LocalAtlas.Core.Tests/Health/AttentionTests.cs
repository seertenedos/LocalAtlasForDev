using LocalAtlas.Core.Health;
using LocalAtlas.Core.Models;
using LocalAtlas.Core.Queries;
using LocalAtlas.Core.Setup;
using LocalAtlas.Core.Tests.Queries;

namespace LocalAtlas.Core.Tests.Health;

public class AttentionTests
{
    private static SlowQueryReport Report(params string[] filters)
    {
        var log = new SlowQueryLog();
        foreach (var filter in filters) log.Add(ProfileFixtures.Find(filter) with { PlanSummary = "COLLSCAN" });
        return log.Snapshot();
    }

    [Fact]
    public void Nothing_when_all_is_well()
        => Assert.Empty(Attention.From([new(SetupSteps.Connect, StepState.Done)], Report()));

    [Fact]
    public void Failed_checks_come_before_queries()
    {
        var items = Attention.From([new(SetupSteps.Connect, StepState.Failed)], Report("""{"a":1}""", """{"b":1}"""));
        Assert.Equal(["1 setup check fails", "2 queries scan a whole collection"], items.Select(i => i.Text));
        Assert.Equal(["/setup", "/slow-queries"], items.Select(i => i.Href));
    }

    [Fact]
    public void Reading_everything_on_purpose_is_not_a_problem()
        => Assert.Empty(Attention.From([], Report("{}")));

    [Theory]
    [InlineData("""[{"$match":{"status":"x"}},{"$count":"n"}]""", 1)]
    [InlineData("""[{"$match":{}},{"$count":"n"}]""", 0)]
    [InlineData("""[{"$group":{"_id":"$status"}}]""", 0)]
    public void Aggregations_count_when_they_start_with_a_filter(string pipeline, int expected)
    {
        var log = new SlowQueryLog();
        log.Add(ProfileFixtures.Aggregate(pipeline));
        Assert.Equal(expected, Attention.From([], log.Snapshot()).Count);
    }
}
