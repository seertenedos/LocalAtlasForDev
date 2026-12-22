using DbOversight.Core.Metrics;

namespace DbOversight.Core.Tests;

public class DiskAssessmentTests
{
    private const long Gb = 1024L * 1024 * 1024;

    [Theory]
    [InlineData(50, DiskStatus.Ok)]
    [InlineData(79.9, DiskStatus.Ok)]
    [InlineData(80, DiskStatus.Warning)]
    [InlineData(84.9, DiskStatus.Warning)]
    [InlineData(85, DiskStatus.Critical)]
    [InlineData(99, DiskStatus.Critical)]
    public void Status_follows_used_percent(double usedPercent, DiskStatus expected)
    {
        var total = 1000L * Gb;
        var free = (long)(total * (1 - usedPercent / 100));
        Assert.Equal(expected, DiskAssessment.Evaluate(new DiskUsage(total, free)).Status);
    }

    [Fact]
    public void Used_percent_and_bytes_are_computed()
    {
        var u = new DiskUsage(100 * Gb, 25 * Gb);
        Assert.Equal(75 * Gb, u.UsedBytes);
        Assert.Equal(75.0, u.UsedPercent, 6);
    }

    [Fact]
    public void Zero_total_is_treated_as_unknown_not_a_crash()
    {
        var a = DiskAssessment.Evaluate(new DiskUsage(0, 0));
        Assert.Equal(DiskStatus.Unknown, a.Status);
    }

    [Fact]
    public void Critical_message_explains_mongot_stops_building_indexes()
    {
        var a = DiskAssessment.Evaluate(new DiskUsage(100 * Gb, 10 * Gb));
        Assert.Contains("mongot", a.Message);
        Assert.Contains("index", a.Message);
    }

    [Fact]
    public void Caveat_says_numbers_are_for_the_host_filesystem()
        => Assert.Contains("filesystem", DiskAssessment.Caveat);

    [Fact]
    public void Message_never_rounds_up_across_the_critical_threshold()
    {
        var a = DiskAssessment.Evaluate(new DiskUsage(10000, 1504)); // 84.96% used
        Assert.Equal(DiskStatus.Warning, a.Status);
        Assert.Contains("84.9%", a.Message);
    }

    [Theory]
    [InlineData(87, "resume only below 80%")]
    [InlineData(92, "stopped replicating")]
    [InlineData(96, "exits")]
    public void Critical_message_escalates_with_usage(double usedPercent, string expected)
    {
        var a = DiskAssessment.Evaluate(new DiskUsage(10000, (long)(10000 * (1 - usedPercent / 100))));
        Assert.Equal(DiskStatus.Critical, a.Status);
        Assert.Contains(expected, a.Message.Replace("builds resume only below 80%", "resume only below 80%"));
    }
}
