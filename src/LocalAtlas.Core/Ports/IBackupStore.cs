using LocalAtlas.Core.Backups;

namespace LocalAtlas.Core.Ports;

/// <summary>
/// Where backups live: one folder per backup holding the dump and backup.json. A backup is written to a
/// staging folder and only appears in the list once committed, so a failed or interrupted backup leaves nothing.
/// Ids are validated by the caller with <see cref="BackupIds.IsValid"/>.
/// </summary>
public interface IBackupStore
{
    /// <summary>Committed backups, newest first.</summary>
    Task<IReadOnlyList<BackupManifest>> ListAsync(CancellationToken ct);

    Task<BackupManifest?> GetAsync(string id, CancellationToken ct);

    /// <summary>
    /// Creates an empty staging folder for a new backup, and clears drafts an interrupted backup left behind
    /// (only one operation runs at a time, so no other draft is live).
    /// </summary>
    Task<BackupDraft> BeginAsync(string id, CancellationToken ct);

    /// <summary>Total size of the files written so far.</summary>
    Task<long> MeasureAsync(BackupDraft draft, CancellationToken ct);

    /// <summary>Writes the manifest and moves the staging folder into place.</summary>
    Task CommitAsync(BackupDraft draft, BackupManifest manifest, CancellationToken ct);

    /// <summary>Removes the staging folder. Never throws.</summary>
    Task AbandonAsync(BackupDraft draft);

    /// <summary>The dump folder of a committed backup, to hand to mongorestore.</summary>
    string GetDumpDirectory(string id);

    /// <summary>Whether the committed backup has a dump folder for the database.</summary>
    bool HasDump(string id, string database);

    /// <summary>False when there was no such backup.</summary>
    Task<bool> DeleteAsync(string id, CancellationToken ct);

    /// <summary>Writes the whole backup folder to the stream as a zip. False when there is no such backup.</summary>
    Task<bool> WriteZipAsync(string id, Stream destination, CancellationToken ct);
}
