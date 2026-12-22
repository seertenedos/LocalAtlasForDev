namespace DbOversight.Core.Resources;

/// <summary>
/// Memory and disk used by mongod and by mongot, side by side. Any part is null when it could not be read;
/// <see cref="Problems"/> says why.
/// </summary>
/// <param name="Databases">User databases only (not admin, local, config or mongot's internal "__" ones).</param>
public sealed record ResourceUsage(
    DateTimeOffset At,
    MongodMemory? MongodMemory,
    IReadOnlyList<DatabaseSize>? Databases,
    MongotResources? Mongot,
    IReadOnlyList<string> Problems)
{
    public long? UserDataBytes => Databases?.Sum(d => d.DataBytes);
    public long? UserOnDiskBytes => Databases?.Sum(d => d.OnDiskBytes);
    public long? UserIndexBytes => Databases?.Sum(d => d.IndexBytes);
    public long? UserDocuments => Databases?.Sum(d => d.Documents);
}

public sealed class ResourceUsageOptions
{
    /// <summary>How often to read sizes. dbStats runs once per user database, so this is slower than the metrics poll.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>History series the Overview charts.</summary>
public static class ResourceSeries
{
    public const string MongodResidentBytes = "resources:mongod_resident_bytes";
    public const string MongotResidentBytes = "resources:mongot_resident_bytes";
    public const string MongodOnDiskBytes = "resources:mongod_on_disk_bytes";
    public const string MongotIndexBytes = "resources:mongot_index_bytes";
}
