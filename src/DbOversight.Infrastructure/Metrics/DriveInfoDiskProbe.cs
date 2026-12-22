using DbOversight.Core.Metrics;
using DbOversight.Core.Ports;

namespace DbOversight.Infrastructure.Metrics;

/// <summary>Reads free space of the filesystem containing a path. Falls back to the app's own filesystem when the path is missing.</summary>
public sealed class DriveInfoDiskProbe : IDiskSpaceProbe
{
    private readonly string _path;

    public DriveInfoDiskProbe(MetricsOptions options)
    {
        _path = Directory.Exists(options.DataPath) ? options.DataPath : AppContext.BaseDirectory;
    }

    public Task<DiskUsage?> ReadAsync(CancellationToken ct) => Task.FromResult(Read());

    public DiskUsage? Read()
    {
        try
        {
            var drive = new DriveInfo(Path.GetFullPath(_path));
            return new DiskUsage(drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
