using DbOversight.Core.Backups;

namespace DbOversight.Core.Tests.Backups;

public class BackupZipLayoutTests
{
    [Fact]
    public void The_app_s_own_download_has_one_top_folder()
    {
        Assert.Equal("20261220-100000", BackupZipLayout.FindTopFolder(["20261220-100000/backup.json", "20261220-100000/dump/app/items.bson.gz"]));
    }

    [Fact]
    public void A_zip_of_the_folder_contents_has_no_top_folder()
    {
        Assert.Equal("", BackupZipLayout.FindTopFolder(["backup.json", "dump/app/items.bson.gz"]));
    }

    [Theory]
    [InlineData("dump/app/items.bson.gz")]
    [InlineData("a/b/backup.json")]
    [InlineData("a/backup.json|b/backup.json")]
    public void A_zip_without_exactly_one_backup_json_at_the_top_is_refused(string names)
    {
        Assert.Throws<BackupImportException>(() => BackupZipLayout.FindTopFolder(names.Split('|')));
    }

    [Theory]
    [InlineData("x/backup.json", "backup.json")]
    [InlineData("x/dump/app/items.bson.gz", "dump/app/items.bson.gz")]
    [InlineData("x/dump/app/items.metadata.json.gz", "dump/app/items.metadata.json.gz")]
    [InlineData("x\\dump\\app\\prelude.json.gz", "dump/app/prelude.json.gz")]
    [InlineData("x/dump/my-db/a.b.c.bson.gz", "dump/my-db/a.b.c.bson.gz")]
    public void Files_map_into_the_backup_folder(string entry, string expected)
    {
        Assert.Equal(expected, BackupZipLayout.Map(entry, "x"));
    }

    [Theory]
    [InlineData("x/")]
    [InlineData("x/dump/")]
    [InlineData("x/dump/app/")]
    public void Folder_entries_are_skipped(string entry)
    {
        Assert.Null(BackupZipLayout.Map(entry, "x"));
    }

    [Theory]
    [InlineData("x/../etc/passwd")]
    [InlineData("x/dump/../../evil.gz")]
    [InlineData("x/dump/app/../../../evil.gz")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/evil.gz")]
    [InlineData("x/dump/app/sub/deep.bson.gz")]
    [InlineData("x/dump/app/run.sh")]
    [InlineData("x/other.txt")]
    [InlineData("y/backup.json")]
    [InlineData("x/dump/a:b/c.bson.gz")]
    [InlineData("x/dump/./c.bson.gz")]
    [InlineData("x/dump/app/.bson.gz/..")]
    public void Anything_outside_the_expected_layout_is_refused(string entry)
    {
        Assert.Throws<BackupImportException>(() => BackupZipLayout.Map(entry, "x"));
    }

    [Fact]
    public void Root_layout_maps_without_a_prefix()
    {
        Assert.Equal("dump/app/items.bson.gz", BackupZipLayout.Map("dump/app/items.bson.gz", ""));
        Assert.Throws<BackupImportException>(() => BackupZipLayout.Map("../dump/app/items.bson.gz", ""));
    }
}
