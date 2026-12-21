namespace LocalAtlas.Core.Metrics;

public readonly record struct DiskUsage(long TotalBytes, long FreeBytes)
{
    public long UsedBytes => TotalBytes - FreeBytes;
    public double UsedPercent => TotalBytes <= 0 ? 0 : 100.0 * UsedBytes / TotalBytes;
}

public enum DiskStatus { Unknown, Ok, Warning, Critical }

public sealed record DiskAssessmentResult(DiskUsage Usage, DiskStatus Status, string Message);

/// <summary>
/// Thresholds come from the compose spike: mongot paused index builds at about 85% disk used,
/// leaving indexes PENDING. Warn a little earlier.
/// </summary>
public static class DiskAssessment
{
    public const double WarningPercent = 80;
    public const double CriticalPercent = 85;

    public const string Caveat =
        "Disk figures come from the filesystem holding the MongoDB data volume. On Docker Desktop and similar " +
        "setups that is a virtual disk, which can be smaller than your machine's disk.";

    public static DiskAssessmentResult Evaluate(DiskUsage usage)
    {
        if (usage.TotalBytes <= 0)
        {
            return new(usage, DiskStatus.Unknown, "Disk size could not be determined.");
        }
        var pct = Math.Clamp(usage.UsedPercent, 0, 100);
        var shown = Math.Floor(pct * 10) / 10; // truncate so the text never rounds across a threshold
        if (pct >= CriticalPercent)
        {
            return new(usage, DiskStatus.Critical,
                $"Disk is {shown:0.#}% full. mongot stops building search indexes at about {CriticalPercent:0}%; new indexes stay PENDING until space is freed.");
        }
        if (pct >= WarningPercent)
        {
            return new(usage, DiskStatus.Warning,
                $"Disk is {shown:0.#}% full. mongot stops building search indexes at about {CriticalPercent:0}%.");
        }
        return new(usage, DiskStatus.Ok, $"Disk is {shown:0.#}% full.");
    }
}
