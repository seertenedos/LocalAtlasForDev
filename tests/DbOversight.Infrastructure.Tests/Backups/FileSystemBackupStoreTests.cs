using System.IO.Compression;
using DbOversight.Core.Backups;
using DbOversight.Core.Models;
using DbOversight.Infrastructure.Backups;

namespace DbOversight.Infrastructure.Tests.Backups;

public sealed class FileSystemBackupStoreTests : IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "la-store-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemBackupStore _store;

    public FileSystemBackupStoreTests() => _store = new FileSystemBackupStore(new BackupOptions { Directory = _root });

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static BackupManifest Manifest(string id, long size = 0) => new(
        id, BackupIds.TryParseTime(id)!.Value, "a note", size, ["app"], [new DumpedCollection("app", "items", 2)],
        [new SavedSearchIndex("app", "items", "default", SearchIndexType.VectorSearch, """{"fields":[]}""")], ["a warning"], "9.0.9");

    private async Task<BackupDraft> WriteDraftAsync(string id)
    {
        var draft = await _store.BeginAsync(id, Ct);
        Directory.CreateDirectory(Path.Combine(draft.DumpDirectory, "app"));
        await File.WriteAllBytesAsync(Path.Combine(draft.DumpDirectory, "app", "items.bson.gz"), new byte[1000], Ct);
        return draft;
    }

    [Fact]
    public async Task A_draft_is_invisible_until_committed()
    {
        var draft = await WriteDraftAsync("20261221-054742");

        Assert.Empty(await _store.ListAsync(Ct));
        Assert.Equal(1000, await _store.MeasureAsync(draft, Ct));

        await _store.CommitAsync(draft, Manifest("20261221-054742", 1000), Ct);

        var listed = Assert.Single(await _store.ListAsync(Ct));
        Assert.Equal("20261221-054742", listed.Id);
        Assert.True(File.Exists(Path.Combine(_store.GetDumpDirectory("20261221-054742"), "app", "items.bson.gz")));
    }

    [Fact]
    public async Task The_manifest_round_trips_including_search_index_definitions()
    {
        var draft = await WriteDraftAsync("20261221-054742");
        var manifest = Manifest("20261221-054742", 1000);
        await _store.CommitAsync(draft, manifest, Ct);

        var read = await _store.GetAsync("20261221-054742", Ct);

        Assert.NotNull(read);
        Assert.Equal(manifest.Note, read!.Note);
        Assert.Equal(manifest.CreatedAt, read.CreatedAt);
        Assert.Equal(manifest.Databases, read.Databases);
        Assert.Equal(manifest.Collections, read.Collections);
        Assert.Equal(manifest.SearchIndexes, read.SearchIndexes);
        Assert.Equal(manifest.Warnings, read.Warnings);
        Assert.Contains("\"vectorSearch\"", await File.ReadAllTextAsync(Path.Combine(_root, "20261221-054742", "backup.json"), Ct));
    }

    [Fact]
    public async Task Lists_newest_first_and_ignores_folders_that_are_not_backups()
    {
        await _store.CommitAsync(await WriteDraftAsync("20261220-010101"), Manifest("20261220-010101"), Ct);
        await _store.CommitAsync(await WriteDraftAsync("20261221-010101"), Manifest("20261221-010101"), Ct);
        await WriteDraftAsync("20261222-010101"); // staging, never committed
        Directory.CreateDirectory(Path.Combine(_root, "lost+found"));
        Directory.CreateDirectory(Path.Combine(_root, "20261223-010101")); // no manifest
        Directory.CreateDirectory(Path.Combine(_root, "20261224-010101"));
        await File.WriteAllTextAsync(Path.Combine(_root, "20261224-010101", "backup.json"), "{ not json", Ct);

        var ids = (await _store.ListAsync(Ct)).Select(m => m.Id);

        Assert.Equal(["20261221-010101", "20261220-010101"], ids);
    }

    [Fact]
    public async Task Listing_an_empty_or_missing_folder_gives_nothing()
    {
        Assert.Empty(await _store.ListAsync(Ct));
        Assert.Null(await _store.GetAsync("20261221-054742", Ct));
    }

    [Fact]
    public async Task Abandon_removes_the_draft()
    {
        var draft = await WriteDraftAsync("20261221-054742");
        await _store.AbandonAsync(draft);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public async Task Begin_clears_a_leftover_draft_of_the_same_id()
    {
        await WriteDraftAsync("20261221-054742");
        var draft = await _store.BeginAsync("20261221-054742", Ct);
        Assert.Equal(0, await _store.MeasureAsync(draft, Ct));
    }

    [Fact]
    public async Task Begin_sweeps_drafts_left_by_an_interrupted_backup()
    {
        await WriteDraftAsync("20261220-010101");
        await _store.BeginAsync("20261221-054742", Ct);
        Assert.Equal([".staging-20261221-054742"], Directory.GetDirectories(_root).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Knows_which_databases_a_backup_has_dumps_for()
    {
        await _store.CommitAsync(await WriteDraftAsync("20261221-054742"), Manifest("20261221-054742"), Ct);
        Assert.True(_store.HasDump("20261221-054742", "app"));
        Assert.False(_store.HasDump("20261221-054742", "shop"));
        Assert.False(_store.HasDump("20261221-054742", "../app"));
    }

    [Fact]
    public async Task Begin_refuses_an_id_that_is_already_a_backup()
    {
        await _store.CommitAsync(await WriteDraftAsync("20261221-054742"), Manifest("20261221-054742"), Ct);
        await Assert.ThrowsAsync<IOException>(() => _store.BeginAsync("20261221-054742", Ct));
    }

    [Fact]
    public async Task Delete_removes_the_backup_and_reports_whether_it_existed()
    {
        await _store.CommitAsync(await WriteDraftAsync("20261221-054742"), Manifest("20261221-054742"), Ct);

        Assert.True(await _store.DeleteAsync("20261221-054742", Ct));
        Assert.False(await _store.DeleteAsync("20261221-054742", Ct));
        Assert.Empty(await _store.ListAsync(Ct));
    }

    [Fact]
    public async Task Ids_that_could_escape_the_folder_are_refused()
    {
        Assert.Throws<ArgumentException>(() => _store.GetDumpDirectory("../x"));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.DeleteAsync("..", Ct));
    }

    // ---- import ----

    private static readonly BackupImportLimits Limits = new(10_000_000, 20_000_000, 1000);
    private static string? Ok(BackupManifest m) => BackupManifestRules.Problem(m, _ => true);

    [Fact]
    public async Task A_manifest_the_validator_rejects_is_refused_before_anything_is_unpacked()
    {
        var zip = Zip(("backup.json", ManifestJson("20261220-100000")), ("dump/app/items.bson.gz", [1]));
        var ex = await Assert.ThrowsAsync<BackupImportException>(() => _store.ImportZipAsync(zip, Limits, _ => "nope.", Ct));
        Assert.Contains("nope.", ex.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public async Task An_id_with_an_impossible_date_still_gets_a_new_id_on_a_second_upload()
    {
        byte[] Json() => ManifestJson("99999999-999999");
        await _store.ImportZipAsync(Zip(("99999999-999999/backup.json", Json()), ("99999999-999999/dump/app/a.bson.gz", [1])), Limits, Ok, Ct);
        var second = await _store.ImportZipAsync(Zip(("99999999-999999/backup.json", Json()), ("99999999-999999/dump/app/a.bson.gz", [1])), Limits, Ok, Ct);
        Assert.StartsWith("20261220-100000", second.Id);
    }

    [Fact]
    public async Task Leftover_upload_files_are_swept()
    {
        Directory.CreateDirectory(_root);
        await File.WriteAllTextAsync(Path.Combine(_root, ".upload-old.zip"), "x", Ct);
        await _store.ImportZipAsync(Zip(("backup.json", ManifestJson("20261220-100000")), ("dump/app/a.bson.gz", [1])), Limits, Ok, Ct);
        Assert.False(File.Exists(Path.Combine(_root, ".upload-old.zip")));
    }

    [Fact]
    public async Task A_folder_with_a_manifest_missing_lists_still_lists_safely()
    {
        Directory.CreateDirectory(Path.Combine(_root, "20261220-100000"));
        await File.WriteAllTextAsync(Path.Combine(_root, "20261220-100000", "backup.json"), """{"createdAt":"2026-12-20T10:00:00Z","databases":[]}""", Ct);
        var m = Assert.Single(await _store.ListAsync(Ct));
        Assert.Empty(m.SearchIndexes);
        Assert.Empty(m.Warnings);
    }

    private async Task<MemoryStream> DownloadAsync(string id)
    {
        var zip = new MemoryStream();
        await _store.WriteZipAsync(id, zip, Ct);
        zip.Position = 0;
        return zip;
    }

    private static MemoryStream Zip(params (string Name, byte[] Data)[] entries)
    {
        var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in entries)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(data);
            }
        }
        buffer.Position = 0;
        return buffer;
    }

    private static byte[] ManifestJson(string id) =>
        System.Text.Encoding.UTF8.GetBytes($$"""{"id":"{{id}}","createdAt":"2026-12-20T10:00:00Z","sizeBytes":1,"databases":["app"],"collections":[],"searchIndexes":[],"warnings":[]}""");

    [Fact]
    public async Task A_downloaded_backup_uploads_again_under_a_new_id_when_its_own_is_taken()
    {
        await _store.CommitAsync(await WriteDraftAsync("20261221-054742"), Manifest("20261221-054742"), Ct);
        var zip = await DownloadAsync("20261221-054742");

        var imported = await _store.ImportZipAsync(zip, Limits, Ok, Ct);

        Assert.Equal("20261221-054742-2", imported.Id);
        Assert.Equal("a note", imported.Note);
        Assert.Single(imported.SearchIndexes);
        Assert.True(_store.HasDump(imported.Id, "app"));
        Assert.Equal(2, (await _store.ListAsync(Ct)).Count);
        Assert.Empty(Directory.GetFiles(_root)); // the uploaded zip is not kept
    }

    [Fact]
    public async Task A_backup_from_elsewhere_keeps_its_id()
    {
        var zip = Zip(("20261220-100000/backup.json", ManifestJson("20261220-100000")), ("20261220-100000/dump/app/items.bson.gz", [1, 2, 3]));

        var imported = await _store.ImportZipAsync(zip, Limits, Ok, Ct);

        Assert.Equal("20261220-100000", imported.Id);
        Assert.True(imported.SizeBytes >= 3);
    }

    [Fact]
    public async Task A_zip_of_the_folder_contents_uses_the_id_inside_the_manifest()
    {
        var zip = Zip(("backup.json", ManifestJson("20261219-080000")), ("dump/app/items.bson.gz", [1]));
        Assert.Equal("20261219-080000", (await _store.ImportZipAsync(zip, Limits, Ok, Ct)).Id);
    }

    [Fact]
    public async Task Path_traversal_is_refused_and_nothing_is_written()
    {
        var zip = Zip(("x/backup.json", ManifestJson("20261220-100000")), ("x/../../escaped.gz", [1]));

        await Assert.ThrowsAsync<BackupImportException>(() => _store.ImportZipAsync(zip, Limits, Ok, Ct));

        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_root)!, "escaped.gz")));
        Assert.Empty(Directory.Exists(_root) ? Directory.GetFileSystemEntries(_root) : []);
    }

    [Fact]
    public async Task A_zip_over_the_size_limit_is_refused()
    {
        var zip = Zip(("backup.json", ManifestJson("20261220-100000")), ("dump/app/items.bson.gz", System.Security.Cryptography.RandomNumberGenerator.GetBytes(5000)));
        var ex = await Assert.ThrowsAsync<BackupImportException>(() => _store.ImportZipAsync(zip, Limits with { MaxZipBytes = 1000 }, Ok, Ct));
        Assert.Contains("larger than", ex.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public async Task A_zip_bomb_is_stopped_while_extracting()
    {
        // 50 MB of zeros compresses to a few KB.
        var zip = Zip(("backup.json", ManifestJson("20261220-100000")), ("dump/app/items.bson.gz", new byte[50_000_000]));
        var ex = await Assert.ThrowsAsync<BackupImportException>(() => _store.ImportZipAsync(zip, Limits, Ok, Ct));
        Assert.Contains("unpacks to more than", ex.Message);
        Assert.Empty(await _store.ListAsync(Ct));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public async Task Too_many_entries_are_refused()
    {
        var entries = Enumerable.Range(0, 20).Select(i => ($"dump/app/c{i}.bson.gz", new byte[] { 1 })).Prepend(("backup.json", ManifestJson("20261220-100000"))).ToArray();
        await Assert.ThrowsAsync<BackupImportException>(() => _store.ImportZipAsync(Zip(entries), Limits with { MaxEntries = 10 }, Ok, Ct));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"id":"20261220-100000","createdAt":"2026-12-20T10:00:00Z","databases":["../etc"],"collections":[],"searchIndexes":[],"warnings":[]}""")]
    [InlineData("""{"id":"20261220-100000","createdAt":"2026-12-20T10:00:00Z","databases":["shop"],"collections":[],"searchIndexes":[],"warnings":[]}""")]
    public async Task A_bad_manifest_or_one_naming_a_database_without_a_dump_is_refused(string json)
    {
        var zip = Zip(("backup.json", System.Text.Encoding.UTF8.GetBytes(json)), ("dump/app/items.bson.gz", [1]));
        await Assert.ThrowsAsync<BackupImportException>(() => _store.ImportZipAsync(zip, Limits, Ok, Ct));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public async Task Something_that_is_not_a_zip_is_refused()
    {
        var ex = await Assert.ThrowsAsync<BackupImportException>(() => _store.ImportZipAsync(new MemoryStream("hello"u8.ToArray()), Limits, Ok, Ct));
        Assert.Contains("not a zip", ex.Message);
    }

    [Fact]
    public async Task A_backup_downloads_as_a_zip_with_its_manifest_and_dump()
    {
        await _store.CommitAsync(await WriteDraftAsync("20261221-054742"), Manifest("20261221-054742"), Ct);
        using var buffer = new MemoryStream();

        Assert.True(await _store.WriteZipAsync("20261221-054742", buffer, Ct));

        buffer.Position = 0;
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).Where(n => !n.EndsWith('/')).Order().ToList();
        Assert.Equal(["20261221-054742/backup.json", "20261221-054742/dump/app/items.bson.gz"], names);
        Assert.False(await _store.WriteZipAsync("20261221-000000", new MemoryStream(), Ct));
    }
}
