using DbOversight.Core.Backups;

namespace DbOversight.Core.Tests.Backups;

public class MongoToolArgumentsTests
{
    [Fact]
    public void Dump_writes_one_database_as_gzipped_files_into_the_backup_folder()
    {
        Assert.Equal(["--db=app", "--out=/backups/x/dump", "--gzip"], MongoToolArguments.Dump("app", "/backups/x/dump"));
    }

    [Fact]
    public void Restore_replaces_collections_and_never_touches_system_or_internal_databases()
    {
        var args = MongoToolArguments.Restore("/backups/x/dump", ["app", "shop"]);

        Assert.Equal("--dir=/backups/x/dump", args[0]);
        Assert.Contains("--gzip", args);
        Assert.Contains("--drop", args);
        Assert.Contains("--nsExclude=admin.*", args);
        Assert.Contains("--nsExclude=config.*", args);
        Assert.Contains("--nsExclude=local.*", args);
        Assert.Contains("--nsExclude=__*.*", args);
        Assert.Contains("--nsInclude=app.*", args);
        Assert.Contains("--nsInclude=shop.*", args);
        Assert.DoesNotContain("--dryRun", args);
    }

    [Fact]
    public void A_dry_run_adds_only_the_dry_run_flag()
    {
        Assert.Equal([.. MongoToolArguments.Restore("/d", ["app"]), "--dryRun"], MongoToolArguments.Restore("/d", ["app"], dryRun: true));
    }
}
