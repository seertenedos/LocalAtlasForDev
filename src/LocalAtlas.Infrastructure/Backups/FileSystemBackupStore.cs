using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using LocalAtlas.Core.Backups;
using LocalAtlas.Core.Ports;

namespace LocalAtlas.Infrastructure.Backups;

/// <summary>
/// Backups as folders: &lt;root&gt;/&lt;id&gt;/backup.json and &lt;root&gt;/&lt;id&gt;/dump/&lt;db&gt;/*.gz (mongodump's own layout,
/// so a backup can also be restored by hand with mongorestore --gzip --dir). Drafts are written to
/// &lt;root&gt;/.staging-&lt;id&gt; and renamed into place on commit.
/// </summary>
public sealed class FileSystemBackupStore(BackupOptions options) : IBackupStore
{
    public const string ManifestFile = "backup.json";
    private const string DumpFolder = "dump";
    private const string StagingPrefix = ".staging-";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private string Root => Path.GetFullPath(options.Directory);

    public async Task<IReadOnlyList<BackupManifest>> ListAsync(CancellationToken ct)
    {
        if (!Directory.Exists(Root))
        {
            return [];
        }
        var result = new List<BackupManifest>();
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            var id = Path.GetFileName(dir);
            if (BackupIds.IsValid(id) && await ReadManifestAsync(id, ct) is { } manifest)
            {
                result.Add(manifest);
            }
        }
        return result.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id, StringComparer.Ordinal).ToList();
    }

    public Task<BackupManifest?> GetAsync(string id, CancellationToken ct) => ReadManifestAsync(Checked(id), ct);

    public Task<BackupDraft> BeginAsync(string id, CancellationToken ct)
    {
        if (Directory.Exists(Folder(id)))
        {
            throw new IOException($"Backup {id} already exists.");
        }
        foreach (var leftover in Directory.Exists(Root) ? Directory.GetDirectories(Root, StagingPrefix + "*") : [])
        {
            Directory.Delete(leftover, recursive: true);
        }
        var staging = Staging(id);
        var dump = Path.Combine(staging, DumpFolder);
        Directory.CreateDirectory(dump);
        return Task.FromResult(new BackupDraft(id, dump));
    }

    public Task<long> MeasureAsync(BackupDraft draft, CancellationToken ct) =>
        Task.FromResult(new DirectoryInfo(Staging(draft.Id)).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length));

    public async Task CommitAsync(BackupDraft draft, BackupManifest manifest, CancellationToken ct)
    {
        var staging = Staging(draft.Id);
        await using (var stream = File.Create(Path.Combine(staging, ManifestFile)))
        {
            await JsonSerializer.SerializeAsync(stream, manifest, Json, ct);
        }
        Directory.Move(staging, Folder(draft.Id));
    }

    public Task AbandonAsync(BackupDraft draft)
    {
        try
        {
            var staging = Staging(draft.Id);
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort: a leftover staging folder is never listed and is cleared by the next Begin of that id.
        }
        return Task.CompletedTask;
    }

    public string GetDumpDirectory(string id) => Path.Combine(Folder(id), DumpFolder);

    public bool HasDump(string id, string database) =>
        database.IndexOfAny(['/', '\\']) < 0 && database is not ("." or "..") &&
        Directory.Exists(Path.Combine(GetDumpDirectory(id), database));

    public Task<bool> DeleteAsync(string id, CancellationToken ct)
    {
        var folder = Folder(id);
        if (!Directory.Exists(folder))
        {
            return Task.FromResult(false);
        }
        Directory.Delete(folder, recursive: true);
        return Task.FromResult(true);
    }

    public async Task<bool> WriteZipAsync(string id, Stream destination, CancellationToken ct)
    {
        var folder = Folder(id);
        if (!File.Exists(Path.Combine(folder, ManifestFile)))
        {
            return false;
        }
        // The dump files are gzipped already, so storing them is as small as compressing again and much faster.
        await ZipFile.CreateFromDirectoryAsync(folder, destination, CompressionLevel.NoCompression, includeBaseDirectory: true, ct);
        return true;
    }

    private async Task<BackupManifest?> ReadManifestAsync(string id, CancellationToken ct)
    {
        var path = Path.Combine(Folder(id), ManifestFile);
        if (!File.Exists(path))
        {
            return null;
        }
        try
        {
            await using var stream = File.OpenRead(path);
            var manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(stream, Json, ct);
            // The folder name is the id, whatever the file says (a copied folder keeps working).
            return manifest is null ? null : manifest with { Id = id };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string Folder(string id) => Path.Combine(Root, Checked(id));

    private string Staging(string id) => Path.Combine(Root, StagingPrefix + Checked(id));

    private static string Checked(string id) =>
        BackupIds.IsValid(id) ? id : throw new ArgumentException($"\"{id}\" is not a backup id.", nameof(id));
}
