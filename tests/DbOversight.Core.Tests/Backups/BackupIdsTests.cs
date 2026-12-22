using DbOversight.Core.Backups;

namespace DbOversight.Core.Tests.Backups;

public class BackupIdsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 5, 47, 42, TimeSpan.FromHours(11));

    [Fact]
    public void Id_is_the_utc_time_to_the_second()
    {
        Assert.Equal("20261220-184742", BackupIds.Next(Now, []));
    }

    [Fact]
    public void A_second_backup_in_the_same_second_gets_a_suffix()
    {
        Assert.Equal("20261220-184742-2", BackupIds.Next(Now, ["20261220-184742"]));
        Assert.Equal("20261220-184742-3", BackupIds.Next(Now, ["20261220-184742", "20261220-184742-2"]));
    }

    [Theory]
    [InlineData("20261220-184742", true)]
    [InlineData("20261220-184742-12", true)]
    [InlineData("../etc", false)]
    [InlineData("20261220-184742/..", false)]
    [InlineData("20261220184742", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_ids_the_app_makes_are_valid(string? id, bool valid)
    {
        Assert.Equal(valid, BackupIds.IsValid(id));
    }

    [Fact]
    public void Created_time_is_read_back_from_the_id()
    {
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 18, 47, 42, TimeSpan.Zero), BackupIds.TryParseTime("20261220-184742-2"));
        Assert.Null(BackupIds.TryParseTime("nonsense"));
    }
}
