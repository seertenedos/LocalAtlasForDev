using DbOversight.Core.Models;

namespace DbOversight.Core.Backups;

/// <summary>A search index definition saved with a backup, because mongodump does not carry them.</summary>
public sealed record SavedSearchIndex(string Database, string Collection, string Name, SearchIndexType Type, string DefinitionJson)
{
    public string Key => $"{Database}.{Collection}/{Name}";
}

/// <summary>A collection mongodump reported writing, with its document count.</summary>
public sealed record DumpedCollection(string Database, string Collection, long Documents);

/// <summary>What a backup holds. Saved as backup.json beside the dump.</summary>
public sealed record BackupManifest(
    string Id,
    DateTimeOffset CreatedAt,
    string? Note,
    long SizeBytes,
    IReadOnlyList<string> Databases,
    IReadOnlyList<DumpedCollection> Collections,
    IReadOnlyList<SavedSearchIndex> SearchIndexes,
    IReadOnlyList<string> Warnings,
    string? MongodVersion)
{
    public long Documents => Collections.Sum(c => c.Documents);
}

/// <summary>A backup being written. Nothing is listed until it is committed.</summary>
public sealed record BackupDraft(string Id, string DumpDirectory);

public enum MongoTool { Dump, Restore }

/// <summary>How a mongodump or mongorestore run ended, with everything it printed.</summary>
public sealed record ToolRun(int ExitCode, IReadOnlyList<string> Output);

/// <summary>mongorestore's closing line: documents restored and documents that failed.</summary>
public sealed record RestoreSummary(long Restored, long Failed);

public enum BackupOperationKind { Backup, Restore, Delete, Import }

/// <summary>The operation running now.</summary>
public sealed record BackupActivity(BackupOperationKind Kind, string? BackupId, DateTimeOffset StartedAt);

/// <summary>
/// How an operation ended. Details hold warnings, errors and the tail of the tool output. Busy means it never
/// started because another operation was running.
/// </summary>
public sealed record BackupOutcome(
    BackupOperationKind Kind, bool Succeeded, string Summary, IReadOnlyList<string> Details, string? BackupId = null, bool Busy = false);
