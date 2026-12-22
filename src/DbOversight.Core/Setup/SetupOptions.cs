namespace DbOversight.Core.Setup;

/// <summary>Bound from "DbOversight:Setup". Compose sets these from the .env file.</summary>
public sealed class SetupOptions
{
    public const string SectionName = "DbOversight:Setup";

    /// <summary>Run setup at startup, retry until it passes, then keep profiling new databases. Off in tests.</summary>
    public bool RunInBackground { get; set; } = true;

    /// <summary>Wait between runs while a step is failing.</summary>
    public TimeSpan RetryInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Wait between profiling sweeps once setup has passed, to catch new databases.</summary>
    public TimeSpan ProfilingSweepInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The admin user atlas-local creates from MONGODB_INITDB_ROOT_USERNAME.</summary>
    public string AdminUser { get; set; } = "admin";

    /// <summary>The user atlas-local creates for mongot (searchCoordinator role).</summary>
    public string SearchUser { get; set; } = "mongotUser";

    public IReadOnlyList<string> RequiredUsers => [AdminUser, SearchUser];

    /// <summary>WiredTiger cache size to apply at runtime. Null or 0 leaves mongod's default.</summary>
    public int? CacheSizeMb { get; set; } = 512;

    /// <summary>Size of each database's capped system.profile collection. The server default of 1 MB wraps in seconds at level 2.</summary>
    public int ProfileSizeMb { get; set; } = 16;

    /// <summary>Scratch database for the search round-trip test. Dropped after each run and never profiled.</summary>
    public string ProbeDatabase { get; set; } = "db_oversight_setup";

    public TimeSpan ProbeTimeout { get; set; } = TimeSpan.FromMinutes(2);
    public TimeSpan ProbePollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>mongot stops building indexes around 85% disk used (see spike/README.md).</summary>
    public double DiskWarningRatio { get; set; } = 0.85;
}
