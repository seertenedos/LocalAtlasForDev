using System.IO.Compression;
using LocalAtlas.Core.Backups;
using LocalAtlas.Core.Models;
using LocalAtlas.Infrastructure.Backups;

namespace LocalAtlas.Infrastructure.Tests.Backups;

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
