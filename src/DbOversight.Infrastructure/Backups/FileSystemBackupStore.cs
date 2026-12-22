using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using DbOversight.Core.Backups;
using DbOversight.Core.Ports;

namespace DbOversight.Infrastructure.Backups;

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

    public async Task<BackupManifest> ImportZipAsync(Stream zip, BackupImportLimits limits, Func<BackupManifest, string?> validate, CancellationToken ct)
    {
        Directory.CreateDirectory(Root);
        // Leftovers of an upload interrupted by a crash; only one operation runs at a time.
        foreach (var leftover in Directory.GetFiles(Root, ".upload-*.zip"))
        {
            File.Delete(leftover);
        }
        var upload = Path.Combine(Root, $".upload-{Guid.NewGuid():N}.zip");
        try
        {
            await CopyLimitedAsync(zip, upload, limits.MaxZipBytes, ct);
            await using var file = File.OpenRead(upload);
            ZipArchive archive;
            try
            {
                archive = new ZipArchive(file, ZipArchiveMode.Read);
            }
            catch (InvalidDataException)
            {
                throw new BackupImportException("The upload is not a zip file.");
            }
            using (archive)
            {
                return await ImportArchiveAsync(archive, limits, validate, ct);
            }
        }
        finally
        {
            File.Delete(upload);
        }
    }

    private async Task<BackupManifest> ImportArchiveAsync(ZipArchive archive, BackupImportLimits limits, Func<BackupManifest, string?> validate, CancellationToken ct)
    {
        if (archive.Entries.Count > limits.MaxEntries)
        {
            throw new BackupImportException($"The zip has {archive.Entries.Count} entries, more than the {limits.MaxEntries} a backup may have.");
        }
        // Check every entry before writing anything.
        var top = BackupZipLayout.FindTopFolder(archive.Entries.Select(e => e.FullName));
        var files = archive.Entries
            .Select(e => (Entry: e, Path: BackupZipLayout.Map(e.FullName, top)))
            .Where(x => x.Path is not null)
            .ToList();

        var manifestEntry = files.Single(f => f.Path == BackupZipLayout.ManifestName).Entry;
        var manifest = await ReadUploadedManifestAsync(manifestEntry, ct);
        if (validate(manifest) is { } problem)
        {
            throw new BackupImportException($"{problem} Nothing was imported.");
        }
        manifest = BackupManifestRules.Normalize(manifest);
        var dumped = files.Select(f => f.Path!.Split('/')).Where(p => p[0] == DumpFolder).Select(p => p[1]).ToHashSet(StringComparer.Ordinal);
        var missing = manifest.Databases.Where(d => !BackupZipLayout.IsDatabaseName(d) || !dumped.Contains(d)).ToList();
        if (missing.Count > 0)
        {
            throw new BackupImportException($"backup.json lists {string.Join(", ", missing)}, but the zip has no dump for it. Nothing was imported.");
        }

        var existing = (await ListAsync(ct)).Select(m => m.Id).ToList();
        var wanted = BackupIds.IsValid(top) ? top : manifest.Id;
        var id = BackupIds.IsValid(wanted) && !existing.Contains(wanted) && !Directory.Exists(Folder(wanted))
            ? wanted
            : BackupIds.Next(BackupIds.TryParseTime(wanted) ?? manifest.CreatedAt, existing.Concat(ExistingFolders()));

        var draft = await BeginAsync(id, ct);
        try
        {
            var staging = Path.GetFullPath(Staging(id)) + Path.DirectorySeparatorChar;
            long written = 0;
            foreach (var (entry, path) in files.Where(f => f.Path != BackupZipLayout.ManifestName))
            {
                var target = Path.GetFullPath(Path.Combine(staging, path!.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(staging, StringComparison.Ordinal))
                {
                    throw new BackupImportException($"The zip entry \"{entry.FullName}\" points outside the backup folder.");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await using var source = entry.Open();
                written += await CopyLimitedAsync(source, target, limits.MaxExtractedBytes - written, ct,
                    $"The zip unpacks to more than {DisplayLimit(limits.MaxExtractedBytes)}, so it was not imported.");
            }
            var imported = manifest with { Id = id, SizeBytes = await MeasureAsync(draft, ct) };
            await CommitAsync(draft, imported, ct);
            return imported;
        }
        catch
        {
            await AbandonAsync(draft);
            throw;
        }
    }

    private static async Task<BackupManifest> ReadUploadedManifestAsync(ZipArchiveEntry entry, CancellationToken ct)
    {
        const int MaxManifestBytes = 2 * 1024 * 1024;
        try
        {
            await using var stream = entry.Open();
            using var buffer = new MemoryStream();
            await CopyLimitedAsync(stream, buffer, MaxManifestBytes, ct, "backup.json is too large.");
            buffer.Position = 0;
            var manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(buffer, Json, ct)
                ?? throw new BackupImportException("backup.json is empty.");
            return manifest.Note is { Length: > BackupService.MaxNoteLength } note ? manifest with { Note = note[..BackupService.MaxNoteLength] } : manifest;
        }
        catch (JsonException e)
        {
            throw new BackupImportException($"backup.json is not a valid DB Oversight manifest: {e.Message}");
        }
    }

    private IEnumerable<string> ExistingFolders() =>
        Directory.EnumerateDirectories(Root).Select(Path.GetFileName).OfType<string>();

    private static async Task<long> CopyLimitedAsync(Stream source, string path, long limit, CancellationToken ct, string? tooBig = null)
    {
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        return await CopyLimitedAsync(source, target, limit, ct,
            tooBig ?? $"The upload is larger than {DisplayLimit(limit)}, the most this app accepts (DbOversight__Backups__MaxUploadMb).");
    }

    /// <summary>Copies at most <paramref name="limit"/> bytes, counting what actually arrives rather than trusting declared sizes.</summary>
    private static async Task<long> CopyLimitedAsync(Stream source, Stream target, long limit, CancellationToken ct, string tooBig)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        try
        {
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                total += read;
                if (total > limit)
                {
                    throw new BackupImportException(tooBig);
                }
                await target.WriteAsync(buffer.AsMemory(0, read), ct);
            }
        }
        catch (InvalidDataException e)
        {
            throw new BackupImportException($"The zip is damaged: {e.Message}");
        }
        return total;
    }

    private static string DisplayLimit(long bytes) => Core.Search.DisplayFormat.Bytes(bytes);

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
            return manifest is null ? null : BackupManifestRules.Normalize(manifest) with { Id = id };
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
