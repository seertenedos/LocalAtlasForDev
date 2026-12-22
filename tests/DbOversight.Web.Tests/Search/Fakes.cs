using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Search;

namespace DbOversight.Web.Tests.Search;

internal sealed class FakeCatalog : ISearchIndexCatalog
{
    public List<SearchIndexInfo> Indexes { get; } = [];
    public List<MongoNamespace> Collections { get; } = [];
    public List<string> Calls { get; } = [];
    public Exception? FailWrites { get; set; }
    public int ListCount { get; private set; }

    public Task<IReadOnlyList<SearchIndexInfo>> ListAsync(string database, string collection, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SearchIndexInfo>>(Indexes.Where(i => i.Database == database && i.Collection == collection).ToList());

    public Exception? FailList { get; set; }

    public Task<SearchIndexListing> ListAllAsync(CancellationToken ct)
    {
        ListCount++;
        if (FailList is not null) throw FailList;
        return Task.FromResult(new SearchIndexListing(Indexes.ToList(), []));
    }

    public Task<IReadOnlyList<MongoNamespace>> ListCollectionsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<MongoNamespace>>(Collections);

    public Task CreateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct)
    {
        if (FailWrites is not null) throw FailWrites;
        Calls.Add($"create {database}.{collection} {spec.Name} {spec.Type}");
        Indexes.Add(new SearchIndexInfo(database, collection, spec.Name, spec.Type, SearchIndexStatus.Pending, false, spec.DefinitionJson, "new"));
        return Task.CompletedTask;
    }

    public Task UpdateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct)
    {
        if (FailWrites is not null) throw FailWrites;
        Calls.Add($"update {database}.{collection} {spec.Name} {spec.DefinitionJson}");
        return Task.CompletedTask;
    }

    public Task DropAsync(string database, string collection, string name, CancellationToken ct)
    {
        if (FailWrites is not null) throw FailWrites;
        Calls.Add($"drop {database}.{collection} {name}");
        return Task.CompletedTask;
    }
}

internal sealed class FakeMongot : IMongotClient
{
    public MongotReadiness Readiness { get; set; } = MongotReadiness.Ready;
    public IReadOnlyList<MetricSample> Metrics { get; set; } = [];
    public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(Readiness);
    public Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct) => Task.FromResult(Metrics);
}

internal sealed class FakeDisk : IDiskSpaceProbe
{
    public DiskUsage? Usage { get; set; } = new DiskUsage(1000, 600);
    public Task<DiskUsage?> ReadAsync(CancellationToken ct) => Task.FromResult(Usage);
}
