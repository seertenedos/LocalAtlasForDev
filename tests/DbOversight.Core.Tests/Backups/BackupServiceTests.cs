using DbOversight.Core.Backups;
using DbOversight.Core.Models;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Core.Tests.Backups;

public class BackupServiceTests
{
    private const string Dynamic = """{ "mappings": { "dynamic": true } }""";
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly FakeBackupStore _store = new();
    private readonly FakeMongoTools _tools = new();
    private readonly FakeMongoAdmin _admin = new();
    private readonly FakeSearchCatalog _catalog = new();
    private readonly FakeDiskProbe _disk = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 5, 47, 42, TimeSpan.Zero));
    private readonly BackupService _service;

    public BackupServiceTests()
    {
        _service = new BackupService(_store, _tools, _admin, _catalog, _time,
            new BackupServiceOptions { ExcludedDatabases = ["db_oversight_setup"], SearchIndexRetryDelay = TimeSpan.Zero }, _disk);
    }

    private void Databases(params string[] names)
    {
        foreach (var n in names) _admin.Collections[n] = ["items"];
    }

    private static SearchIndexInfo Index(string db, string name, string json = Dynamic) =>
        new(db, "items", name, SearchIndexType.Search, SearchIndexStatus.Ready, true, json, "id-" + name);

    private static BackupManifest Manifest(string id, IReadOnlyList<string>? databases = null, IReadOnlyList<SavedSearchIndex>? indexes = null) =>
        new(id, BackupIds.TryParseTime(id)!.Value, null, 100, databases ?? ["app"], [new DumpedCollection("app", "items", 2)], indexes ?? [], [], "9.0.9");

    // ---- create ----

    [Fact]
    public async Task Backup_dumps_each_user_database_and_skips_system_internal_and_probe_databases()
    {
        Databases("admin", "config", "local", "__mdb_internal_search", "db_oversight_setup", "shop", "app");

        var outcome = await _service.CreateAsync("before test", Ct);

        Assert.True(outcome.Succeeded, outcome.Summary);
        Assert.Equal(["--db=app", "--db=shop"], _tools.Runs.Select(r => r.Args[0]));
        Assert.All(_tools.Runs, r => Assert.Equal(MongoTool.Dump, r.Tool));
        Assert.All(_tools.Runs, r => Assert.Contains("--out=/staging/20261221-054742/dump", r.Args));
        var saved = Assert.Single(_store.Saved.Values);
        Assert.Equal("20261221-054742", saved.Id);
        Assert.Equal("before test", saved.Note);
        Assert.Equal(["app", "shop"], saved.Databases);
        Assert.Equal(4, saved.Documents);
        Assert.Equal(4096, saved.SizeBytes);
        Assert.Equal("9.0.9", saved.MongodVersion);
        Assert.Equal(_time.GetUtcNow(), saved.CreatedAt);
        Assert.Equal("20261221-054742", outcome.BackupId);
    }

    [Fact]
    public async Task Backup_saves_search_index_definitions_of_user_databases_only()
    {
        Databases("app");
        _catalog.Indexes.Add(Index("app", "default"));
        _catalog.Indexes.Add(Index("__mdb_internal_search", "x"));
        _catalog.Indexes.Add(Index("db_oversight_setup", "db_oversight_probe"));

        await _service.CreateAsync(null, Ct);

        var index = Assert.Single(_store.Saved.Values.Single().SearchIndexes);
        Assert.Equal(new SavedSearchIndex("app", "items", "default", SearchIndexType.Search, Dynamic), index);
    }

    [Fact]
    public async Task Search_indexes_that_cannot_be_read_are_a_warning_not_a_failure()
    {
        Databases("app");
        _catalog.NamespaceFailures.Add("Could not list search indexes on app.items: mongot unreachable");

        var outcome = await _service.CreateAsync(null, Ct);

        Assert.True(outcome.Succeeded);
        Assert.Contains("mongot unreachable", Assert.Single(_store.Saved.Values.Single().Warnings));
        Assert.Contains(outcome.Details, d => d.Contains("mongot unreachable"));
    }

    [Fact]
    public async Task Many_unreadable_collections_become_one_short_warning()
    {
        Databases("app");
        for (var i = 0; i < 5; i++) _catalog.NamespaceFailures.Add($"Could not list search indexes on app.c{i}: down.");

        await _service.CreateAsync(null, Ct);

        var warning = Assert.Single(_store.Saved.Values.Single().Warnings);
        Assert.Contains("5 collections", warning);
        Assert.Contains("app.c1", warning);
        Assert.DoesNotContain("app.c2", warning);
        Assert.Contains("and 3 more", warning);
    }

    [Fact]
    public async Task Search_listing_that_throws_is_also_a_warning()
    {
        Databases("app");
        _catalog.FailList = new InvalidOperationException("boom");

        var outcome = await _service.CreateAsync(null, Ct);

        Assert.True(outcome.Succeeded);
        Assert.Contains("boom", Assert.Single(_store.Saved.Values.Single().Warnings));
    }

    [Fact]
    public async Task A_failed_dump_discards_the_partial_backup_and_reports_the_tool_output()
    {
        Databases("app");
        _tools.Handler = (_, _) => new ToolRun(1, ["2026-12-21T05:51:24.023+0000\tFailed: error connecting to db server"]);

        var outcome = await _service.CreateAsync(null, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("mongodump", outcome.Summary);
        Assert.Contains(outcome.Details, d => d.Contains("error connecting"));
        Assert.Empty(_store.Saved);
        Assert.Equal(["20261221-054742"], _store.Abandoned);
    }

    [Fact]
    public async Task An_unexpected_error_discards_the_partial_backup()
    {
        _admin.Failure = new InvalidOperationException("mongod went away");

        var outcome = await _service.CreateAsync(null, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("mongod went away", outcome.Summary);
        Assert.Single(_store.Abandoned);
    }

    [Fact]
    public async Task Two_backups_in_the_same_second_get_different_ids()
    {
        Databases("app");
        await _service.CreateAsync(null, Ct);
        await _service.CreateAsync(null, Ct);
        Assert.Equal(["20261221-054742", "20261221-054742-2"], _store.Saved.Keys.Order());
    }

    [Fact]
    public async Task Progress_is_visible_while_a_backup_runs_and_the_outcome_after()
    {
        Databases("app");
        BackupActivity? seen = null;
        var changes = 0;
        _service.Changed += () => changes++;
        _tools.During = () => seen = _service.Current;

        var outcome = await _service.CreateAsync(null, Ct);

        Assert.NotNull(seen);
        Assert.Equal(BackupOperationKind.Backup, seen!.Kind);
        Assert.Null(_service.Current);
        Assert.Same(outcome, _service.LastOutcome);
        Assert.Contains(_service.LastLog, l => l == "done dumping `app.items` (2 documents)");
        Assert.True(changes >= 2);
    }

    [Fact]
    public async Task Only_one_operation_runs_at_a_time()
    {
        Databases("app");
        BackupOutcome? second = null;
        _tools.During = () => second ??= _service.CreateAsync(null, Ct).GetAwaiter().GetResult();

        var first = await _service.CreateAsync(null, Ct);

        Assert.True(first.Succeeded);
        Assert.False(second!.Succeeded);
        Assert.Contains("already running", second.Summary);
        Assert.True(second.Busy);
        Assert.False(first.Busy);
    }

    // ---- restore ----

    [Fact]
    public async Task Restore_replaces_each_backed_up_database_then_runs_mongorestore()
    {
        Databases("app", "other");
        _store.Add(Manifest("20261220-100000"));

        var outcome = await _service.RestoreAsync("20261220-100000", backupFirst: false, Ct);

        Assert.True(outcome.Succeeded, outcome.Summary);
        Assert.Equal(["app"], _admin.DroppedDatabases);
        var run = Assert.Single(_tools.Runs, r => !r.Args.Contains("--dryRun"));
        Assert.Equal(MongoTool.Restore, run.Tool);
        Assert.Equal("--dir=/backups/20261220-100000/dump", run.Args[0]);
        Assert.Contains("2 documents", outcome.Summary);
    }

    [Fact]
    public async Task Restore_recreates_saved_search_indexes_after_the_data()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000", indexes: [new SavedSearchIndex("app", "items", "default", SearchIndexType.Search, Dynamic)]));
        _catalog.Indexes.Add(Index("app", "default"));

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.True(outcome.Succeeded, outcome.Summary);
        // Dropped explicitly before the database (mongot removes them lazily after dropDatabase), then created again.
        Assert.Equal(["drop app.items/default", "create app.items/default"], _catalog.Calls);
        Assert.Contains("1 search index", outcome.Summary);
    }

    [Fact]
    public async Task An_index_still_listed_after_the_restore_is_updated_or_replaced_to_match_the_backup()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000", indexes: [
            new SavedSearchIndex("app", "items", "same", SearchIndexType.Search, Dynamic),
            new SavedSearchIndex("app", "items", "changed", SearchIndexType.Search, Dynamic),
            new SavedSearchIndex("app", "items", "retyped", SearchIndexType.Search, Dynamic),
        ]));
        _catalog.DropsLinger = true;
        _catalog.Indexes.Add(Index("app", "same"));
        _catalog.Indexes.Add(Index("app", "changed", """{ "mappings": { "dynamic": false } }"""));
        _catalog.Indexes.Add(new SearchIndexInfo("app", "items", "retyped", SearchIndexType.VectorSearch, SearchIndexStatus.Ready, true, "{}"));

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.True(outcome.Succeeded, outcome.Summary);
        var after = _catalog.Calls.Skip(3).ToList(); // the three drops before the database drop
        Assert.Equal(["update app.items/changed", "drop app.items/retyped", "create app.items/retyped"], after);
        Assert.Contains("2 search indexes", outcome.Summary);
    }

    [Fact]
    public async Task Failing_to_drop_search_indexes_before_restoring_does_not_stop_the_restore()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000"));
        _catalog.Indexes.Add(Index("app", "default"));
        _catalog.FailDrop = new InvalidOperationException("mongot busy");

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.True(outcome.Succeeded, outcome.Summary);
        Assert.Equal(["app"], _admin.DroppedDatabases);
        Assert.Contains(_service.LastLog, l => l.Contains("mongot busy"));
    }

    [Fact]
    public async Task A_search_listing_that_throws_around_a_restore_is_reported_and_every_index_is_created()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000", indexes: [new SavedSearchIndex("app", "items", "default", SearchIndexType.Search, Dynamic)]));
        _catalog.FailList = new InvalidOperationException("mongot down");

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.True(outcome.Succeeded, outcome.Summary);
        Assert.Contains(outcome.Details, d => d.Contains("mongot down"));
        Assert.Equal(["create app.items/default"], _catalog.Calls);
    }

    [Fact]
    public async Task Search_index_creation_is_retried_while_mongot_settles()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000", indexes: [new SavedSearchIndex("app", "items", "default", SearchIndexType.Search, Dynamic)]));
        _catalog.CreateFailures = 2;

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.True(outcome.Succeeded, outcome.Summary);
        Assert.Equal(3, _catalog.Calls.Count(c => c.Contains("app.items/default")));
    }

    [Fact]
    public async Task A_search_index_that_never_recreates_is_reported_but_the_data_restore_stands()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000", indexes: [new SavedSearchIndex("app", "items", "default", SearchIndexType.Search, Dynamic)]));
        _catalog.CreateFailures = 100;

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("search index", outcome.Summary);
        Assert.Contains(outcome.Details, d => d.Contains("app.items/default") && d.Contains("gRPC"));
    }

    [Fact]
    public async Task Indexes_outside_the_restored_databases_are_left_alone()
    {
        Databases("app", "other");
        _store.Add(Manifest("20261220-100000"));
        _catalog.Indexes.Add(Index("other", "keep"));

        await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.Empty(_catalog.Calls);
        Assert.DoesNotContain("other", _admin.DroppedDatabases);
    }

    [Fact]
    public async Task Restore_can_take_a_safety_backup_first()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000"));

        var outcome = await _service.RestoreAsync("20261220-100000", backupFirst: true, Ct);

        Assert.True(outcome.Succeeded, outcome.Summary);
        Assert.Equal([MongoTool.Restore, MongoTool.Dump, MongoTool.Restore], _tools.Runs.Select(r => r.Tool));
        Assert.Contains("20261221-054742", _store.Saved.Keys);
        Assert.Equal("Before restoring 20261220-100000", _store.Saved["20261221-054742"].Note);
        Assert.Contains(outcome.Details, d => d.Contains("20261221-054742"));
    }

    [Fact]
    public async Task A_failed_safety_backup_stops_the_restore_before_anything_is_dropped()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000"));
        _tools.Handler = (tool, args) => tool == MongoTool.Dump ? new ToolRun(1, ["disk full"]) : FakeMongoTools.DefaultHandler(tool, args);

        var outcome = await _service.RestoreAsync("20261220-100000", true, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("nothing was restored", outcome.Summary);
        Assert.Empty(_admin.DroppedDatabases);
        Assert.DoesNotContain(_tools.Runs, r => r.Tool == MongoTool.Restore && !r.Args.Contains("--dryRun"));
    }

    [Fact]
    public async Task A_failed_mongorestore_is_reported_and_search_indexes_are_not_touched_afterwards()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000", indexes: [new SavedSearchIndex("app", "items", "default", SearchIndexType.Search, Dynamic)]));
        _tools.Handler = (tool, args) => args.Contains("--dryRun") ? FakeMongoTools.DefaultHandler(tool, args) : new ToolRun(1, ["Failed: bad archive"]);

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("mongorestore", outcome.Summary);
        Assert.Contains(outcome.Details, d => d.Contains("bad archive"));
        Assert.DoesNotContain(_catalog.Calls, c => c.StartsWith("create"));
    }

    [Fact]
    public async Task Documents_that_failed_to_restore_make_the_restore_fail()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000"));
        _tools.Handler = (tool, args) => args.Contains("--dryRun") ? FakeMongoTools.DefaultHandler(tool, args) : new ToolRun(0, ["1 document(s) restored successfully. 1 document(s) failed to restore."]);

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("1 document(s) failed", outcome.Summary);
    }

    [Theory]
    [InlineData("../../etc")]
    [InlineData("20261220-100001")]
    public async Task Restoring_an_unknown_or_invalid_backup_fails_without_side_effects(string id)
    {
        var outcome = await _service.RestoreAsync(id, false, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Empty(_tools.Runs);
        Assert.Empty(_admin.DroppedDatabases);
    }

    // ---- safety checks from review ----

    [Fact]
    public async Task A_failed_dry_run_stops_the_restore_before_anything_is_dropped()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000", indexes: [new SavedSearchIndex("app", "items", "default", SearchIndexType.Search, Dynamic)]));
        _catalog.Indexes.Add(Index("app", "default"));
        _tools.Handler = (tool, args) => args.Contains("--dryRun")
            ? new ToolRun(-1, ["Could not start mongorestore: libgssapi_krb5.so.2 missing"])
            : FakeMongoTools.DefaultHandler(tool, args);

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("nothing was changed", outcome.Summary);
        Assert.Contains(outcome.Details, d => d.Contains("libgssapi"));
        Assert.Empty(_admin.DroppedDatabases);
        Assert.Empty(_catalog.Calls);
        Assert.Single(_tools.Runs);
    }

    [Fact]
    public async Task The_dry_run_uses_the_same_arguments_as_the_real_restore()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000"));

        await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.Equal(2, _tools.Runs.Count);
        Assert.Equal([.. _tools.Runs[1].Args, "--dryRun"], _tools.Runs[0].Args);
        Assert.Contains("--nsInclude=app.*", _tools.Runs[1].Args);
    }

    [Fact]
    public async Task A_backup_whose_dump_folder_is_missing_a_database_is_refused()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000"));
        _store.MissingDumps.Add("app");

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("app", outcome.Summary);
        Assert.Empty(_tools.Runs);
        Assert.Empty(_admin.DroppedDatabases);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("__mdb_internal_search")]
    [InlineData("db_oversight_setup")]
    public async Task A_manifest_that_names_a_protected_database_is_refused_rather_than_dropping_it(string db)
    {
        Databases("app", db);
        _store.Add(Manifest("20261220-100000", databases: ["app", db]));

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains(db, outcome.Summary);
        Assert.Empty(_admin.DroppedDatabases);
        Assert.Empty(_tools.Runs);
    }

    [Fact]
    public async Task Backup_is_refused_when_the_disk_is_past_the_point_where_search_stops_building()
    {
        Databases("app");
        _disk.Usage = new DbOversight.Core.Metrics.DiskUsage(1000, 100);

        var outcome = await _service.CreateAsync(null, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("90%", outcome.Summary);
        Assert.Empty(_tools.Runs);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task Backup_goes_ahead_when_the_disk_cannot_be_read()
    {
        Databases("app");
        _disk.Fail = true;
        Assert.True((await _service.CreateAsync(null, Ct)).Succeeded);
    }

    [Fact]
    public async Task A_listener_that_throws_does_not_break_the_operation()
    {
        Databases("app");
        _service.Changed += () => throw new ObjectDisposedException("circuit");

        var outcome = await _service.CreateAsync(null, Ct);

        Assert.True(outcome.Succeeded, outcome.Summary);
    }

    [Fact]
    public async Task A_long_note_is_cut_to_the_limit()
    {
        Databases("app");
        await _service.CreateAsync(new string('x', 500), Ct);
        Assert.Equal(BackupService.MaxNoteLength, _store.Saved.Values.Single().Note!.Length);
    }

    // ---- import ----

    [Fact]
    public async Task An_uploaded_backup_is_imported_and_listed()
    {
        _store.ImportResult = Manifest("20261220-100000");

        var outcome = await _service.ImportAsync(new MemoryStream([1, 2, 3]), Ct);

        Assert.True(outcome.Succeeded, outcome.Summary);
        Assert.Equal(BackupOperationKind.Import, outcome.Kind);
        Assert.Equal("20261220-100000", outcome.BackupId);
        Assert.Contains("20261220-100000", _store.Saved.Keys);
        Assert.Equal(_service.UploadLimits, _store.ImportLimits);
    }

    [Fact]
    public async Task An_invalid_zip_is_refused_with_the_reason()
    {
        _store.ImportError = new BackupImportException("The zip has no backup.json.");

        var outcome = await _service.ImportAsync(new MemoryStream(), Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("no backup.json", outcome.Summary);
    }

    [Fact]
    public async Task An_upload_that_names_a_protected_database_is_refused_before_unpacking()
    {
        _store.ImportResult = Manifest("20261220-100000", databases: ["app", "admin"]);

        var outcome = await _service.ImportAsync(new MemoryStream(), Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("admin", outcome.Summary);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task A_backup_with_a_search_index_outside_its_databases_is_never_restored()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000", indexes: [new SavedSearchIndex("shop", "items", "default", SearchIndexType.Search, Dynamic)]));

        var outcome = await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("outside its databases", outcome.Summary);
        Assert.Empty(_tools.Runs);
    }

    [Fact]
    public async Task Upload_is_refused_when_the_disk_is_nearly_full()
    {
        _disk.Usage = new DbOversight.Core.Metrics.DiskUsage(1000, 100);
        _store.ImportResult = Manifest("20261220-100000");

        var outcome = await _service.ImportAsync(new MemoryStream(), Ct);

        Assert.False(outcome.Succeeded);
        Assert.Empty(_store.Saved);
    }

    // ---- list and delete ----

    [Fact]
    public async Task Lists_backups_newest_first()
    {
        _store.Add(Manifest("20261220-100000"));
        _store.Add(Manifest("20261221-100000"));

        var list = await _service.ListAsync(Ct);

        Assert.Equal(["20261221-100000", "20261220-100000"], list.Select(m => m.Id));
    }

    [Fact]
    public async Task Zip_download_goes_to_the_store_for_valid_ids_only()
    {
        _store.Add(Manifest("20261220-100000"));
        using var buffer = new MemoryStream();

        Assert.True(await _service.WriteZipAsync("20261220-100000", buffer, Ct));
        Assert.False(await _service.WriteZipAsync("../x", buffer, Ct));
        Assert.Equal("PK-fake"u8.ToArray(), buffer.ToArray());
    }

    [Fact]
    public async Task Delete_removes_the_backup()
    {
        _store.Add(Manifest("20261220-100000"));

        var outcome = await _service.DeleteAsync("20261220-100000", Ct);

        Assert.True(outcome.Succeeded);
        Assert.Empty(_store.Saved);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("20261220-100001")]
    public async Task Delete_refuses_invalid_ids_and_reports_unknown_ones(string id)
    {
        var outcome = await _service.DeleteAsync(id, Ct);
        Assert.False(outcome.Succeeded);
        if (id == "..") Assert.Empty(_store.Deleted);
    }

    [Fact]
    public async Task Delete_waits_its_turn_behind_a_running_restore()
    {
        Databases("app");
        _store.Add(Manifest("20261220-100000"));
        BackupOutcome? delete = null;
        _tools.During = () => delete ??= _service.DeleteAsync("20261220-100000", Ct).GetAwaiter().GetResult();

        await _service.RestoreAsync("20261220-100000", false, Ct);

        Assert.False(delete!.Succeeded);
        Assert.Contains("20261220-100000", _store.Saved.Keys);
    }
}
