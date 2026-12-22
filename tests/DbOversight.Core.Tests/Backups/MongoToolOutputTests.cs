using DbOversight.Core.Backups;

namespace DbOversight.Core.Tests.Backups;

/// <summary>Lines recorded from mongodump and mongorestore 100.20.1 against MongoDB 9.0.9.</summary>
public class MongoToolOutputTests
{
    [Fact]
    public void Reads_each_dumped_collection_and_its_document_count()
    {
        var c = MongoToolOutput.ParseDumped("2026-12-21T05:51:24.023+0000\tdone dumping `app.items` (2 documents)");
        Assert.Equal(new DumpedCollection("app", "items", 2), c);
    }

    [Fact]
    public void Collection_names_may_contain_dots_and_counts_may_be_singular()
    {
        Assert.Equal(new DumpedCollection("app", "a.b", 1),
            MongoToolOutput.ParseDumped("2026-12-21T05:51:24.023+0000\tdone dumping `app.a.b` (1 document)"));
    }

    [Theory]
    [InlineData("2026-12-21T05:51:24.018+0000\twriting `app.items` to `/tmp/out/app/items.bson.gz`")]
    [InlineData("")]
    [InlineData("done dumping app.items")]
    public void Other_lines_are_not_collections(string line)
    {
        Assert.Null(MongoToolOutput.ParseDumped(line));
    }

    [Fact]
    public void Reads_the_restore_summary()
    {
        var summary = MongoToolOutput.ParseRestoreSummary([
            "2026-12-21T05:51:29.914+0000\tfinished restoring `app.items` (2 documents, 0 failures)",
            "2026-12-21T05:51:30.012+0000\t2 document(s) restored successfully. 1 document(s) failed to restore.",
        ]);
        Assert.Equal(new RestoreSummary(2, 1), summary);
    }

    [Fact]
    public void Restore_summary_is_null_when_the_tool_printed_none()
    {
        Assert.Null(MongoToolOutput.ParseRestoreSummary(["error connecting to host"]));
    }

    [Fact]
    public void Display_lines_drop_the_tools_timestamp()
    {
        Assert.Equal("done dumping `app.items` (2 documents)",
            MongoToolOutput.ForDisplay("2026-12-21T05:51:24.023+0000\tdone dumping `app.items` (2 documents)"));
        Assert.Equal("plain line", MongoToolOutput.ForDisplay("plain line"));
    }
}
