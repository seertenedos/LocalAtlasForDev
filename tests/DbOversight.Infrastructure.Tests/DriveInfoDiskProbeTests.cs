using DbOversight.Infrastructure.Metrics;

namespace DbOversight.Infrastructure.Tests;

public class DriveInfoDiskProbeTests
{
    [Fact]
    public async Task Reads_total_and_free_for_an_existing_path()
    {
        var probe = new DriveInfoDiskProbe(new MetricsOptions { DataPath = Path.GetTempPath() });
        var usage = await probe.ReadAsync(default);
        Assert.NotNull(usage);
        Assert.True(usage.Value.TotalBytes > 0);
        Assert.InRange(usage.Value.FreeBytes, 0, usage.Value.TotalBytes);
    }

    [Fact]
    public async Task Missing_path_falls_back_to_the_apps_own_filesystem()
    {
        var probe = new DriveInfoDiskProbe(new MetricsOptions { DataPath = "/definitely/not/here" });
        Assert.NotNull(await probe.ReadAsync(default));
    }
}
