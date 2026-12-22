using DbOversight.Core.Backups;
using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;

namespace DbOversight.Core.Tests.Backups;

/// <summary>Backups kept in memory. Linked into Web.Tests too.</summary>
public sealed class FakeBackupStore : IBackupStore
{
    public Dictionary<string, BackupManifest> Saved { get; } = [];
    public List<string> Abandoned { get; } = [];
    public List<string> Deleted { get; } = [];
    public long Size { get; set; } = 4096;
    public HashSet<string> MissingDumps { get; } = [];
    public BackupManifest? ImportResult { get; set; }
    public Exception? ImportError { get; set; }
    public BackupImportLimits? ImportLimits { get; private set; }

    public Task<BackupManifest> ImportZipAsync(Stream zip, BackupImportLimits limits, Func<BackupManifest, string?> validate, CancellationToken ct)
    {
        ImportLimits = limits;
        if (ImportError is not null) throw ImportError;
        var m = ImportResult ?? throw new InvalidOperationException("set ImportResult");
        if (validate(m) is { } problem) throw new BackupImportException(problem);
        Saved[m.Id] = m;
        return Task.FromResult(m);
    }

    public bool HasDump(string id, string database) => !MissingDumps.Contains(database);

    public void Add(BackupManifest m) => Saved[m.Id] = m;

    public Task<IReadOnlyList<BackupManifest>> ListAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<BackupManifest>>(Saved.Values.OrderByDescending(m => m.CreatedAt).ToList());

    public Task<BackupManifest?> GetAsync(string id, CancellationToken ct) => Task.FromResult(Saved.GetValueOrDefault(id));

    public Task<BackupDraft> BeginAsync(string id, CancellationToken ct) => Task.FromResult(new BackupDraft(id, $"/staging/{id}/dump"));

    public Task<long> MeasureAsync(BackupDraft draft, CancellationToken ct) => Task.FromResult(Size);

    public Task CommitAsync(BackupDraft draft, BackupManifest manifest, CancellationToken ct)
    {
        Saved[manifest.Id] = manifest;
        return Task.CompletedTask;
    }

    public Task AbandonAsync(BackupDraft draft)
    {
        Abandoned.Add(draft.Id);
        return Task.CompletedTask;
    }

    public string GetDumpDirectory(string id) => $"/backups/{id}/dump";

    public Task<bool> DeleteAsync(string id, CancellationToken ct)
    {
        Deleted.Add(id);
        return Task.FromResult(Saved.Remove(id));
    }

    public async Task<bool> WriteZipAsync(string id, Stream destination, CancellationToken ct)
    {
        if (!Saved.ContainsKey(id)) return false;
        await destination.WriteAsync("PK-fake"u8.ToArray(), ct);
        return true;
    }
}

/// <summary>Stands in for mongodump and mongorestore. Each run prints the lines Handler returns.</summary>
public sealed class FakeMongoTools : IMongoTools
{
    public List<(MongoTool Tool, IReadOnlyList<string> Args)> Runs { get; } = [];
    public Func<MongoTool, IReadOnlyList<string>, ToolRun> Handler { get; set; } = DefaultHandler;
    /// <summary>Runs before each tool returns, to observe or change state mid-operation.</summary>
    public Action? During { get; set; }

    public Task<ToolRun> RunAsync(MongoTool tool, IReadOnlyList<string> arguments, Action<string> onOutput, CancellationToken ct)
    {
        Runs.Add((tool, arguments));
        During?.Invoke();
        var run = Handler(tool, arguments);
        foreach (var line in run.Output)
        {
            onOutput(line);
        }
        return Task.FromResult(run);
    }

    public static ToolRun DefaultHandler(MongoTool tool, IReadOnlyList<string> args)
    {
        if (tool == MongoTool.Dump)
        {
            var db = args[0]["--db=".Length..];
            return new ToolRun(0, [$"2026-12-21T05:51:24.023+0000\tdone dumping `{db}.items` (2 documents)"]);
        }
        return new ToolRun(0, ["2026-12-21T05:51:30.012+0000\t2 document(s) restored successfully. 0 document(s) failed to restore."]);
    }
}

/// <summary>Search index catalog over a list. Fail* make the next calls throw.</summary>
public sealed class FakeSearchCatalog : ISearchIndexCatalog
{
    public List<SearchIndexInfo> Indexes { get; } = [];
    public List<string> NamespaceFailures { get; } = [];
    public List<string> Calls { get; } = [];
    public Exception? FailList { get; set; }
    /// <summary>How many create calls fail before one succeeds.</summary>
    public int CreateFailures { get; set; }
    /// <summary>Drops are accepted but the index stays listed, as mongot does while it removes one lazily.</summary>
    public bool DropsLinger { get; set; }
    public Exception? FailDrop { get; set; }

    public Task<IReadOnlyList<SearchIndexInfo>> ListAsync(string database, string collection, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SearchIndexInfo>>(Indexes.Where(i => i.Database == database && i.Collection == collection).ToList());

    public Task<SearchIndexListing> ListAllAsync(CancellationToken ct)
    {
        if (FailList is not null) throw FailList;
        return Task.FromResult(new SearchIndexListing(Indexes.ToList(), NamespaceFailures.ToList()));
    }

    public Task<IReadOnlyList<MongoNamespace>> ListCollectionsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<MongoNamespace>>(Indexes.Select(i => new MongoNamespace(i.Database, i.Collection)).Distinct().ToList());

    public Task CreateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct)
    {
        if (CreateFailures > 0)
        {
            CreateFailures--;
            Calls.Add($"create-failed {database}.{collection}/{spec.Name}");
            throw new InvalidOperationException("gRPC stream establishment was cancelled");
        }
        Calls.Add($"create {database}.{collection}/{spec.Name}");
        Indexes.Add(new SearchIndexInfo(database, collection, spec.Name, spec.Type, SearchIndexStatus.Pending, false, spec.DefinitionJson));
        return Task.CompletedTask;
    }

    public Task UpdateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct)
    {
        Calls.Add($"update {database}.{collection}/{spec.Name}");
        return Task.CompletedTask;
    }

    public Task DropAsync(string database, string collection, string name, CancellationToken ct)
    {
        if (FailDrop is not null) throw FailDrop;
        Calls.Add($"drop {database}.{collection}/{name}");
        if (DropsLinger) return Task.CompletedTask;
        Indexes.RemoveAll(i => i.Database == database && i.Collection == collection && i.Name == name);
        return Task.CompletedTask;
    }
}

public sealed class FakeDiskProbe : IDiskSpaceProbe
{
    public DiskUsage? Usage { get; set; }
    public bool Fail { get; set; }
    public Task<DiskUsage?> ReadAsync(CancellationToken ct) =>
        Fail ? Task.FromException<DiskUsage?>(new IOException("no dbStats")) : Task.FromResult(Usage);
}
