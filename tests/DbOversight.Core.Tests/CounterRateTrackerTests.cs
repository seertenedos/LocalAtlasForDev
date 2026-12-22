using DbOversight.Core.Metrics;

namespace DbOversight.Core.Tests;

public class CounterRateTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void First_observation_has_no_rate()
    {
        var t = new CounterRateTracker();
        Assert.Null(t.Observe("c", T0, 100));
    }

    [Fact]
    public void Rate_is_increase_per_second()
    {
        var t = new CounterRateTracker();
        t.Observe("c", T0, 100);
        Assert.Equal(5.0, t.Observe("c", T0.AddSeconds(10), 150));
    }

    [Fact]
    public void Counter_reset_uses_new_value_as_the_increase()
    {
        var t = new CounterRateTracker();
        t.Observe("c", T0, 1000);
        Assert.Equal(2.0, t.Observe("c", T0.AddSeconds(5), 10));
    }

    [Fact]
    public void Non_advancing_time_gives_no_rate_and_keeps_baseline()
    {
        var t = new CounterRateTracker();
        t.Observe("c", T0, 10);
        Assert.Null(t.Observe("c", T0, 20));
        Assert.Equal(1.0, t.Observe("c", T0.AddSeconds(10), 20));
    }

    [Fact]
    public void Non_finite_values_are_ignored()
    {
        var t = new CounterRateTracker();
        t.Observe("c", T0, 10);
        Assert.Null(t.Observe("c", T0.AddSeconds(1), double.NaN));
        Assert.Equal(1.0, t.Observe("c", T0.AddSeconds(10), 20));
    }

    [Fact]
    public void Series_are_tracked_independently()
    {
        var t = new CounterRateTracker();
        t.Observe("a", T0, 0);
        t.Observe("b", T0, 0);
        Assert.Equal(1.0, t.Observe("a", T0.AddSeconds(10), 10));
        Assert.Equal(2.0, t.Observe("b", T0.AddSeconds(10), 20));
    }
}
