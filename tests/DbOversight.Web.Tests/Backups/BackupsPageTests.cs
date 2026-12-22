using Bunit;
using DbOversight.Core.Backups;
using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Tests;
using DbOversight.Core.Tests.Backups;
using DbOversight.Web.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Web.Tests.Backups;

public class BackupsPageTests : BunitContext
{
    private readonly FakeBackupStore _store = new();
    private readonly FakeMongoTools _tools = new();
    private readonly FakeMongoAdmin _admin = new();
    private readonly FakeSearchCatalog _catalog = new();
    private readonly DiskStub _disk = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 5, 47, 42, TimeSpan.Zero));
    private readonly BackupService _service;

    public BackupsPageTests()
    {
        _service = new BackupService(_store, _tools, _admin, _catalog, _time, new BackupServiceOptions { SearchIndexRetryDelay = TimeSpan.Zero });
        Services.AddSingleton(_service);
        Services.AddSingleton<IDiskSpaceProbe>(_disk);
        Services.AddSingleton<TimeProvider>(_time);
    }

    private static BackupManifest Manifest(string id, string? note = null, IReadOnlyList<string>? warnings = null) =>
        new(id, BackupIds.TryParseTime(id)!.Value, note, 2 * 1024 * 1024, ["app", "shop"],
            [new DumpedCollection("app", "items", 1500), new DumpedCollection("shop", "orders", 10)],
            [new SavedSearchIndex("app", "items", "default", SearchIndexType.Search, "{}")], warnings ?? [], "9.0.9");

    private IRenderedComponent<Components.Pages.Backups> RenderLoaded()
    {
        var cut = Render<Components.Pages.Backups>();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#bk-loading")));
        return cut;
    }

    [Fact]
    public void Shows_an_empty_state_when_there_are_no_backups()
    {
        var cut = RenderLoaded();
        Assert.NotNull(cut.Find("#bk-empty"));
    }

    [Fact]
    public void Lists_backups_with_their_contents_and_a_download_link()
    {
        _store.Add(Manifest("20261220-100000", note: "before migration", warnings: ["mongot was down"]));

        var cut = RenderLoaded();

        var row = cut.Find("tr[data-backup='20261220-100000']");
        Assert.Contains("2026-12-20 10:00:00 UTC", row.TextContent);
        Assert.Contains("before migration", row.TextContent);
        Assert.Contains("app, shop", row.TextContent);
        Assert.Contains("1,510", row.TextContent);
        Assert.Contains("2.0 MB", row.TextContent);
        Assert.Contains("mongot was down", row.TextContent);
        Assert.Equal("/api/backups/20261220-100000/download", row.QuerySelector("a[data-action='download']")!.GetAttribute("href"));
    }

    [Fact]
    public void Back_up_now_runs_a_backup_with_the_note_and_shows_the_result()
    {
        _admin.Collections["app"] = ["items"];
        var cut = RenderLoaded();

        cut.Find("#bk-note").Input("before test run");
        cut.Find("#bk-create").Click();

        cut.WaitForAssertion(() => Assert.Contains("Backed up 1 database", cut.Find("#bk-outcome").TextContent));
        Assert.Equal("before test run", _store.Saved.Values.Single().Note);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("tr[data-backup='20261221-054742']")));
        Assert.Equal("", cut.Find("#bk-note").GetAttribute("value") ?? "");
    }

    [Fact]
    public void A_failed_backup_shows_why()
    {
        _admin.Collections["app"] = ["items"];
        _tools.Handler = (_, _) => new ToolRun(1, ["Failed: cannot connect"]);
        var cut = RenderLoaded();

        cut.Find("#bk-create").Click();

        cut.WaitForAssertion(() => Assert.Contains("mongodump failed", cut.Find("#bk-outcome.bk-bad").TextContent));
        Assert.Contains("cannot connect", cut.Find("#bk-outcome").TextContent);
    }

    [Fact]
    public void Restore_asks_first_names_the_databases_it_replaces_and_offers_a_backup_before()
    {
        _admin.Collections["app"] = ["items"];
        _admin.Collections["shop"] = ["orders"];
        _store.Add(Manifest("20261220-100000"));
        var cut = RenderLoaded();

        cut.Find("tr[data-backup='20261220-100000'] [data-action='restore']").Click();

        Assert.Empty(_tools.Runs);
        var confirm = cut.Find("#bk-confirm-restore");
        Assert.Contains("app, shop", confirm.TextContent);
        Assert.True(cut.Find("#bk-backup-first").HasAttribute("checked"));

        cut.Find("[data-action='confirm-restore']").Click();

        cut.WaitForAssertion(() => Assert.Contains("Restored", cut.Find("#bk-outcome").TextContent));
        Assert.Equal([MongoTool.Restore, MongoTool.Dump, MongoTool.Dump, MongoTool.Restore], _tools.Runs.Select(r => r.Tool));
    }

    [Fact]
    public void Restore_without_a_backup_first_when_unticked()
    {
        _store.Add(Manifest("20261220-100000"));
        var cut = RenderLoaded();

        cut.Find("[data-action='restore']").Click();
        cut.Find("#bk-backup-first").Change(false);
        cut.Find("[data-action='confirm-restore']").Click();

        cut.WaitForAssertion(() => Assert.Contains("Restored", cut.Find("#bk-outcome").TextContent));
        Assert.DoesNotContain(MongoTool.Dump, _tools.Runs.Select(r => r.Tool));
    }

    [Fact]
    public void The_restore_confirmation_repeats_the_backups_warnings()
    {
        _store.Add(Manifest("20261220-100000", warnings: ["search index definitions missing"]));
        var cut = RenderLoaded();

        cut.Find("[data-action='restore']").Click();

        Assert.Contains("search index definitions missing", cut.Find("#bk-restore-warnings").TextContent);
    }

    [Fact]
    public void Uploading_a_downloaded_zip_adds_it_to_the_list()
    {
        _store.ImportResult = Manifest("20261220-100000");
        var cut = RenderLoaded();

        cut.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>()
            .UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "db-oversight-backup-20261220-100000.zip"));

        cut.WaitForAssertion(() => Assert.Contains("Uploaded backup 20261220-100000", cut.Find("#bk-outcome").TextContent));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("tr[data-backup='20261220-100000']")));
    }

    [Fact]
    public void An_invalid_upload_shows_why()
    {
        _store.ImportError = new BackupImportException("The zip has no backup.json, so it is not a DB Oversight backup.");
        var cut = RenderLoaded();

        cut.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>()
            .UploadFiles(InputFileContent.CreateFromBinary([1], "other.zip"));

        cut.WaitForAssertion(() => Assert.Contains("no backup.json", cut.Find("#bk-outcome.bk-bad").TextContent));
    }

    [Fact]
    public void Cancelling_a_restore_does_nothing()
    {
        _store.Add(Manifest("20261220-100000"));
        var cut = RenderLoaded();

        cut.Find("[data-action='restore']").Click();
        cut.Find("[data-action='cancel']").Click();

        Assert.Empty(cut.FindAll("#bk-confirm-restore"));
        Assert.Empty(_tools.Runs);
    }

    [Fact]
    public void Delete_asks_first_then_removes_the_row()
    {
        _store.Add(Manifest("20261220-100000"));
        var cut = RenderLoaded();

        cut.Find("[data-action='delete']").Click();
        Assert.Contains("20261220-100000", _store.Saved.Keys);
        cut.Find("[data-action='confirm-delete']").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("tr[data-backup='20261220-100000']")));
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task While_an_operation_runs_its_output_is_shown_and_buttons_are_disabled()
    {
        _admin.Collections["app"] = ["items"];
        _store.Add(Manifest("20261220-100000"));
        var cut = RenderLoaded();
        var release = new ManualResetEventSlim();
        _tools.During = () => release.Wait(TimeSpan.FromSeconds(10));

        var task = Task.Run(() => _service.CreateAsync(null, CancellationToken.None));

        cut.WaitForAssertion(() => Assert.Contains("Backing up database app", cut.Find("#bk-log").TextContent));
        Assert.True(cut.Find("#bk-create").HasAttribute("disabled"));
        Assert.True(cut.Find("[data-action='restore']").HasAttribute("disabled"));
        release.Set();
        await task.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);
        cut.WaitForAssertion(() => Assert.False(cut.Find("#bk-create").HasAttribute("disabled")));
    }

    [Fact]
    public void Warns_when_the_disk_is_nearly_full()
    {
        _disk.Usage = new DiskUsage(1000, 120);
        var cut = RenderLoaded();
        Assert.Contains("85%", cut.Find("#bk-disk-warning").TextContent);
    }

    [Fact]
    public void Shows_disk_use_without_a_warning_when_there_is_room()
    {
        _disk.Usage = new DiskUsage(1000, 900);
        var cut = RenderLoaded();
        Assert.Empty(cut.FindAll("#bk-disk-warning"));
        Assert.Contains("10%", cut.Find("#bk-disk").TextContent);
    }

    private sealed class DiskStub : IDiskSpaceProbe
    {
        public DiskUsage? Usage { get; set; }
        public Task<DiskUsage?> ReadAsync(CancellationToken ct) => Task.FromResult(Usage);
    }
}
