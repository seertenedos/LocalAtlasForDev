using System.Globalization;
using LocalAtlas.Core.Metrics;
using LocalAtlas.Core.Models;
using LocalAtlas.Core.Ports;
using LocalAtlas.Core.Queries;

namespace LocalAtlas.Core.Backups;

public sealed class BackupServiceOptions
{
    /// <summary>Databases never backed up besides the system and "__" ones, such as the setup probe's.</summary>
    public IReadOnlyCollection<string> ExcludedDatabases { get; init; } = [];

    /// <summary>Wait between attempts to recreate a search index; mongot can refuse for a while after a restore.</summary>
    public TimeSpan SearchIndexRetryDelay { get; init; } = TimeSpan.FromSeconds(3);

    public int SearchIndexAttempts { get; init; } = 5;

    /// <summary>Largest backup zip accepted for upload.</summary>
    public long MaxUploadBytes { get; init; } = 4L * 1024 * 1024 * 1024;

    /// <summary>Tool output lines kept for the page.</summary>
    public int LogLines { get; init; } = 300;
}

/// <summary>
/// Backup, restore and delete, one at a time. A backup is one mongodump per user database plus the search index
/// definitions, which mongodump does not carry. A restore replaces each database in the backup and recreates
/// its search indexes. Databases not in the backup are left alone.
/// </summary>
public sealed class BackupService(
    IBackupStore store, IMongoTools tools, IMongoAdmin admin, ISearchIndexCatalog catalog, TimeProvider time, BackupServiceOptions options,
    IDiskSpaceProbe? disk = null)
{
    public const int MaxNoteLength = 200;
    private const int DetailTail = 15;
    private const int MaxListedFailures = 2;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _logLock = new();
    private readonly List<string> _log = [];

    /// <summary>Raised when an operation starts, prints a line or ends. May fire on any thread.</summary>
    public event Action? Changed;

    /// <summary>The operation running now, or null.</summary>
    public BackupActivity? Current { get => Volatile.Read(ref _current); private set => Volatile.Write(ref _current, value); }
    private BackupActivity? _current;

    /// <summary>How the most recent operation ended.</summary>
    public BackupOutcome? LastOutcome { get => Volatile.Read(ref _lastOutcome); private set => Volatile.Write(ref _lastOutcome, value); }
    private BackupOutcome? _lastOutcome;

    /// <summary>Output of the running or most recent operation.</summary>
    public IReadOnlyList<string> LastLog
    {
        get
        {
            lock (_logLock)
            {
                return _log.ToList();
            }
        }
    }

    public Task<IReadOnlyList<BackupManifest>> ListAsync(CancellationToken ct) => store.ListAsync(ct);

    /// <summary>The dump files are gzipped already, so a zip unpacks to about its own size; twice allows for deflate.</summary>
    public BackupImportLimits UploadLimits => new(options.MaxUploadBytes, 2 * options.MaxUploadBytes, 100_000);

    /// <summary>Adds an uploaded backup zip (a download from this or another LocalAtlas) to the list. Restoring it is a separate step.</summary>
    public Task<BackupOutcome> ImportAsync(Stream zip, CancellationToken ct) =>
        RunExclusiveAsync(BackupOperationKind.Import, null, async () =>
        {
            if (await DiskTooFullAsync(ct) is { } full)
            {
                return new BackupOutcome(BackupOperationKind.Import, false, full.Replace("no backup was taken", "nothing was uploaded"), []);
            }
            BackupManifest manifest;
            try
            {
                Append("Checking and unpacking the uploaded zip");
                manifest = await store.ImportZipAsync(zip, UploadLimits, ct);
            }
            catch (BackupImportException e)
            {
                return new BackupOutcome(BackupOperationKind.Import, false, e.Message, []);
            }
            var protectedDbs = manifest.Databases.Where(d => !IsBackedUp(d)).ToList();
            if (protectedDbs.Count > 0)
            {
                await store.DeleteAsync(manifest.Id, ct);
                return new BackupOutcome(BackupOperationKind.Import, false,
                    $"The uploaded backup lists {string.Join(", ", protectedDbs)}, which this app never restores, so it was not kept.", []);
            }
            return new BackupOutcome(BackupOperationKind.Import, true,
                $"Uploaded backup {manifest.Id} ({Plural(manifest.Databases.Count, "database")}, {Plural(manifest.Documents, "document")}, " +
                $"{Plural(manifest.SearchIndexes.Count, "search index", "search indexes")}). Use Restore to load it.", manifest.Warnings, manifest.Id);
        });

    /// <summary>Writes the backup as a zip for download. False when there is no such backup.</summary>
    public Task<bool> WriteZipAsync(string id, Stream destination, CancellationToken ct) =>
        BackupIds.IsValid(id) ? store.WriteZipAsync(id, destination, ct) : Task.FromResult(false);

    public Task<BackupOutcome> CreateAsync(string? note, CancellationToken ct) =>
        RunExclusiveAsync(BackupOperationKind.Backup, null, () => CreateCoreAsync(note, ct));

    public Task<BackupOutcome> RestoreAsync(string id, bool backupFirst, CancellationToken ct)
    {
        if (!BackupIds.IsValid(id))
        {
            return Task.FromResult(Invalid(BackupOperationKind.Restore, id));
        }
        return RunExclusiveAsync(BackupOperationKind.Restore, id, () => RestoreCoreAsync(id, backupFirst, ct));
    }

    public Task<BackupOutcome> DeleteAsync(string id, CancellationToken ct)
    {
        if (!BackupIds.IsValid(id))
        {
            return Task.FromResult(Invalid(BackupOperationKind.Delete, id));
        }
        return RunExclusiveAsync(BackupOperationKind.Delete, id, async () =>
            await store.DeleteAsync(id, ct)
                ? new BackupOutcome(BackupOperationKind.Delete, true, $"Deleted backup {id}.", [], id)
                : new BackupOutcome(BackupOperationKind.Delete, false, $"There is no backup {id}.", [], id));
    }

    private static BackupOutcome Invalid(BackupOperationKind kind, string id) =>
        new(kind, false, $"\"{id}\" is not a backup id.", []);

    private async Task<BackupOutcome> RunExclusiveAsync(BackupOperationKind kind, string? id, Func<Task<BackupOutcome>> work)
    {
        if (!await _gate.WaitAsync(0))
        {
            var running = Current is { } c ? $"A {Describe(c.Kind)} is already running." : "Another operation is already running.";
            return new BackupOutcome(kind, false, $"{running} Try again when it finishes.", [], id, Busy: true);
        }
        try
        {
            lock (_logLock)
            {
                _log.Clear();
            }
            Current = new BackupActivity(kind, id, time.GetUtcNow());
            Notify();
            BackupOutcome outcome;
            try
            {
                outcome = await work();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                outcome = new BackupOutcome(kind, false, $"The {Describe(kind)} failed: {e.Message}", [], id);
            }
            LastOutcome = outcome;
            return outcome;
        }
        finally
        {
            Current = null;
            _gate.Release();
            Notify();
        }
    }

    private async Task<BackupOutcome> CreateCoreAsync(string? note, CancellationToken ct)
    {
        if (await DiskTooFullAsync(ct) is { } full)
        {
            return new BackupOutcome(BackupOperationKind.Backup, false, full, []);
        }
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note?.Length > MaxNoteLength)
        {
            note = note[..MaxNoteLength];
        }
        var existing = (await store.ListAsync(ct)).Select(m => m.Id);
        var id = BackupIds.Next(time.GetUtcNow(), existing);
        var draft = await store.BeginAsync(id, ct);
        try
        {
            var result = await DumpAsync(draft, note, ct);
            if (!result.Succeeded)
            {
                await store.AbandonAsync(draft);
            }
            return result;
        }
        catch
        {
            await store.AbandonAsync(draft);
            throw;
        }
    }

    private async Task<BackupOutcome> DumpAsync(BackupDraft draft, string? note, CancellationToken ct)
    {
        var databases = (await admin.ListDatabasesAsync(ct)).Where(IsBackedUp).Order(StringComparer.Ordinal).ToList();
        var warnings = new List<string>();
        var indexes = await ReadSearchIndexesAsync(warnings, ct);
        var collections = new List<DumpedCollection>();

        foreach (var db in databases)
        {
            Append($"Backing up database {db}");
            var run = await tools.RunAsync(MongoTool.Dump, MongoToolArguments.Dump(db, draft.DumpDirectory), Append, ct);
            if (run.ExitCode != 0)
            {
                return new BackupOutcome(BackupOperationKind.Backup, false,
                    $"mongodump failed on database {db} (exit code {run.ExitCode}). Nothing was saved.", Tail(run.Output));
            }
            collections.AddRange(run.Output.Select(MongoToolOutput.ParseDumped).OfType<DumpedCollection>());
        }

        string? version = null;
        try
        {
            version = await admin.GetMongodVersionAsync(ct);
        }
        catch (MongoAdminException)
        {
            // Only informational.
        }
        var manifest = new BackupManifest(draft.Id, time.GetUtcNow(), note,
            await store.MeasureAsync(draft, ct), databases, collections, indexes, warnings, version);
        await store.CommitAsync(draft, manifest, ct);

        var summary = $"Backed up {Plural(databases.Count, "database")} ({Plural(collections.Count, "collection")}, " +
            $"{Plural(manifest.Documents, "document")}) and {Plural(indexes.Count, "search index definition")} as {draft.Id}.";
        return new BackupOutcome(BackupOperationKind.Backup, true, summary, warnings, draft.Id);
    }

    private async Task<IReadOnlyList<SavedSearchIndex>> ReadSearchIndexesAsync(List<string> warnings, CancellationToken ct)
    {
        try
        {
            var listing = await catalog.ListAllAsync(ct);
            if (listing.Failures.Count > 0)
            {
                // When mongot is down every collection fails the same way, so show a few rather than hundreds.
                warnings.Add($"Search index definitions of {Plural(listing.Failures.Count, "collection")} could not be read and are not in this backup. " +
                    string.Join(" ", listing.Failures.Take(MaxListedFailures)) +
                    (listing.Failures.Count > MaxListedFailures ? $" (and {listing.Failures.Count - MaxListedFailures} more)" : ""));
            }
            return listing.Indexes
                .Where(i => IsBackedUp(i.Database))
                .Select(i => new SavedSearchIndex(i.Database, i.Collection, i.Name, i.Type, i.DefinitionJson))
                .OrderBy(i => i.Key, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            warnings.Add($"Search index definitions could not be read, so none are in this backup: {e.Message}");
            return [];
        }
    }

    private async Task<BackupOutcome> RestoreCoreAsync(string id, bool backupFirst, CancellationToken ct)
    {
        var manifest = await store.GetAsync(id, ct);
        if (manifest is null)
        {
            return new BackupOutcome(BackupOperationKind.Restore, false, $"There is no backup {id}.", [], id);
        }
        var protectedDbs = manifest.Databases.Where(d => !IsBackedUp(d)).ToList();
        if (protectedDbs.Count > 0)
        {
            return new BackupOutcome(BackupOperationKind.Restore, false,
                $"Backup {id} lists {string.Join(", ", protectedDbs)}, which this app never restores. Nothing was changed.", [], id);
        }
        var missing = manifest.Databases.Where(d => !store.HasDump(id, d)).ToList();
        if (missing.Count > 0)
        {
            return new BackupOutcome(BackupOperationKind.Restore, false,
                $"Backup {id} has no dump for {string.Join(", ", missing)}. Nothing was changed.", [], id);
        }
        var dumpDirectory = store.GetDumpDirectory(id);

        // Prove mongorestore starts, connects and can read the dump before anything is dropped.
        Append("Checking the backup with a mongorestore dry run");
        var dryRun = await tools.RunAsync(MongoTool.Restore, MongoToolArguments.Restore(dumpDirectory, manifest.Databases, dryRun: true), Append, ct);
        if (dryRun.ExitCode != 0)
        {
            return new BackupOutcome(BackupOperationKind.Restore, false,
                $"The mongorestore dry run failed (exit code {dryRun.ExitCode}), so nothing was changed.", Tail(dryRun.Output), id);
        }
        var details = new List<string>();

        if (backupFirst)
        {
            Append("Taking a backup of the current data first");
            var safety = await CreateCoreAsync($"Before restoring {id}", ct);
            if (!safety.Succeeded)
            {
                return new BackupOutcome(BackupOperationKind.Restore, false,
                    $"The backup before restoring failed, so nothing was restored. {safety.Summary}", safety.Details, id);
            }
            details.Add($"The data as it was before this restore is saved as backup {safety.BackupId}.");
        }

        // Search indexes go first: mongot removes them only lazily after dropDatabase.
        var replaced = manifest.Databases.ToHashSet(StringComparer.Ordinal);
        await DropSearchIndexesAsync(replaced, details, ct);
        foreach (var db in manifest.Databases)
        {
            Append($"Dropping database {db}");
            await admin.DropDatabaseAsync(db, ct);
        }

        Append("Running mongorestore");
        var run = await tools.RunAsync(MongoTool.Restore, MongoToolArguments.Restore(dumpDirectory, manifest.Databases), Append, ct);
        if (run.ExitCode != 0)
        {
            details.AddRange(Tail(run.Output));
            return new BackupOutcome(BackupOperationKind.Restore, false,
                $"mongorestore failed (exit code {run.ExitCode}). The databases in the backup may be incomplete.", details, id);
        }
        var counts = MongoToolOutput.ParseRestoreSummary(run.Output);

        var (recreated, indexErrors) = await RecreateSearchIndexesAsync(manifest.SearchIndexes, ct);
        details.AddRange(indexErrors);

        var restored = counts is null ? "the data" : Plural(counts.Restored, "document");
        if (counts is { Failed: > 0 })
        {
            details.AddRange(Tail(run.Output));
            return new BackupOutcome(BackupOperationKind.Restore, false,
                $"Restored {restored} from {id}, but {counts.Failed} document(s) failed to restore.", details, id);
        }
        if (indexErrors.Count > 0)
        {
            return new BackupOutcome(BackupOperationKind.Restore, false,
                $"Restored {restored} from {id}, but {Plural(indexErrors.Count, "search index", "search indexes")} could not be recreated.", details, id);
        }
        var indexText = recreated > 0 ? $" and recreated {Plural(recreated, "search index", "search indexes")}, which now rebuild" : "";
        return new BackupOutcome(BackupOperationKind.Restore, true,
            $"Restored {restored} into {Plural(manifest.Databases.Count, "database")} from {id}{indexText}.", details, id);
    }

    private async Task DropSearchIndexesAsync(HashSet<string> databases, List<string> details, CancellationToken ct)
    {
        IReadOnlyList<SearchIndexInfo> current;
        try
        {
            current = (await catalog.ListAllAsync(ct)).Indexes;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            details.Add($"Could not list current search indexes before restoring: {e.Message}");
            return;
        }
        foreach (var index in current.Where(i => databases.Contains(i.Database)))
        {
            try
            {
                await catalog.DropAsync(index.Database, index.Collection, index.Name, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // The database drop that follows removes it anyway.
                Append($"Could not drop search index {index.Database}.{index.Collection}/{index.Name}: {e.Message}");
            }
        }
    }

    private async Task<(int Recreated, List<string> Errors)> RecreateSearchIndexesAsync(IReadOnlyList<SavedSearchIndex> saved, CancellationToken ct)
    {
        var errors = new List<string>();
        if (saved.Count == 0)
        {
            return (0, errors);
        }
        IReadOnlyList<SearchIndexInfo> current = [];
        try
        {
            current = (await catalog.ListAllAsync(ct)).Indexes;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Append($"Could not list search indexes after restoring, creating all of them: {e.Message}");
        }

        var recreated = 0;
        foreach (var step in SearchIndexRestorePlanner.Plan(saved, current))
        {
            if (step.Action == SearchIndexRestoreAction.Unchanged)
            {
                continue;
            }
            var s = step.Index;
            Append($"Recreating search index {s.Key}");
            var error = await WithRetriesAsync(async () =>
            {
                var spec = new SearchIndexSpec(s.Name, s.Type, s.DefinitionJson);
                switch (step.Action)
                {
                    case SearchIndexRestoreAction.Update:
                        await catalog.UpdateAsync(s.Database, s.Collection, spec, ct);
                        break;
                    case SearchIndexRestoreAction.Replace:
                        await catalog.DropAsync(s.Database, s.Collection, s.Name, ct);
                        await catalog.CreateAsync(s.Database, s.Collection, spec, ct);
                        break;
                    default:
                        await catalog.CreateAsync(s.Database, s.Collection, spec, ct);
                        break;
                }
            }, ct);
            if (error is null)
            {
                recreated++;
            }
            else
            {
                errors.Add($"Search index {s.Key} could not be recreated: {error}");
            }
        }
        return (recreated, errors);
    }

    /// <summary>Null on success, else the last error message.</summary>
    private async Task<string?> WithRetriesAsync(Func<Task> action, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await action();
                return null;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (attempt >= options.SearchIndexAttempts)
                {
                    return e.Message;
                }
                Append($"  attempt {attempt} failed ({e.Message}), retrying");
                await Task.Delay(options.SearchIndexRetryDelay, time, ct);
            }
        }
    }

    private bool IsBackedUp(string database) =>
        !UserDatabases.IsSystem(database) && !options.ExcludedDatabases.Contains(database);

    private void Append(string line)
    {
        lock (_logLock)
        {
            _log.Add(MongoToolOutput.ForDisplay(line));
            if (_log.Count > options.LogLines)
            {
                _log.RemoveRange(0, _log.Count - options.LogLines);
            }
        }
        Notify();
    }

    /// <summary>Each listener separately: a page that throws (say, mid-dispose) must not break a restore.</summary>
    private void Notify()
    {
        if (Changed is not { } handlers)
        {
            return;
        }
        foreach (var handler in handlers.GetInvocationList().Cast<Action>())
        {
            try
            {
                handler();
            }
            catch (Exception)
            {
                // A listener's problem, not the operation's.
            }
        }
    }

    /// <summary>A message when the disk is past the point where search stops building indexes, else null.</summary>
    private async Task<string?> DiskTooFullAsync(CancellationToken ct)
    {
        if (disk is null)
        {
            return null;
        }
        DiskUsage? usage;
        try
        {
            usage = await disk.ReadAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null; // Unknown is not a reason to refuse.
        }
        return usage is { } u && DiskAssessment.Evaluate(u).Status == DiskStatus.Critical
            ? $"The disk is {u.UsedPercent.ToString("0", CultureInfo.InvariantCulture)}% full, past the {DiskAssessment.CriticalPercent}% " +
              "where search stops building indexes, so no backup was taken. Delete old backups or free space first."
            : null;
    }

    private static IReadOnlyList<string> Tail(IReadOnlyList<string> output) =>
        output.TakeLast(DetailTail).Select(MongoToolOutput.ForDisplay).ToList();

    private static string Describe(BackupOperationKind kind) => kind switch
    {
        BackupOperationKind.Restore => "restore",
        BackupOperationKind.Delete => "delete",
        BackupOperationKind.Import => "upload",
        _ => "backup",
    };

    private static string Plural(long n, string one, string? many = null) =>
        $"{n.ToString("#,0", CultureInfo.InvariantCulture)} {(n == 1 ? one : many ?? one + "s")}";
}
