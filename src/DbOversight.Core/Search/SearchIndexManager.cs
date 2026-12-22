using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;

namespace DbOversight.Core.Search;

/// <summary>
/// What the Search indexes page calls. Loads each source on its own so one failure (mongot down,
/// disk unreadable) still leaves the rest of the page useful, and turns server errors into messages.
/// </summary>
public sealed class SearchIndexManager(
    ISearchIndexCatalog catalog,
    IMongotClient mongot,
    IDiskSpaceProbe disk,
    TimeProvider time)
{
    public static IReadOnlyList<SearchIndexTemplate> Templates => SearchIndexTemplates.All;

    public async Task<SearchIndexOverview> LoadAsync(CancellationToken ct)
    {
        var problems = new List<string>();

        var indexesTask = Attempt(() => catalog.ListAllAsync(ct), "Could not list search indexes", problems);
        var diskTask = Attempt(() => disk.ReadAsync(ct), "Could not read disk usage", problems);
        var readiness = await mongot.GetReadinessAsync(ct);
        var samples = readiness == MongotReadiness.Unreachable
            ? null
            : await Attempt(() => mongot.GetMetricsAsync(ct), "Could not read mongot metrics", problems);

        var listing = await indexesTask;
        var indexes = listing?.Indexes ?? [];
        if (listing is not null)
        {
            problems.AddRange(listing.Failures);
        }
        var usage = await diskTask;

        return SearchIndexOverviewBuilder.Build(
            indexes,
            samples is null ? null : SearchIndexMetrics.FromSamples(samples),
            usage is { } u ? DiskAssessment.Evaluate(u) : null,
            readiness,
            problems,
            time.GetUtcNow());
    }

    public async Task<IReadOnlyList<MongoNamespace>> ListCollectionsAsync(CancellationToken ct) =>
        await Attempt(() => catalog.ListCollectionsAsync(ct), "", []) ?? [];

    public Task<OperationResult> CreateAsync(SearchIndexDraft draft, CancellationToken ct) =>
        SaveAsync(draft, (db, coll, spec) => catalog.CreateAsync(db, coll, spec, ct));

    /// <summary>Changes the definition. Name and type are fixed once an index exists.</summary>
    public Task<OperationResult> UpdateAsync(SearchIndexDraft draft, CancellationToken ct) =>
        SaveAsync(draft, (db, coll, spec) => catalog.UpdateAsync(db, coll, spec, ct));

    public async Task<OperationResult> DropAsync(string database, string collection, string name, CancellationToken ct)
    {
        try
        {
            await catalog.DropAsync(database, collection, name, ct);
            return OperationResult.Ok();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return OperationResult.Fail([e.Message]);
        }
    }

    private static async Task<OperationResult> SaveAsync(SearchIndexDraft draft, Func<string, string, SearchIndexSpec, Task> send)
    {
        var trimmed = draft with { Database = draft.Database?.Trim() ?? "", Collection = draft.Collection?.Trim() ?? "" };
        var validation = SearchIndexDefinitionValidator.Validate(trimmed);
        if (!validation.IsValid)
        {
            return OperationResult.Fail(validation.Errors, validation.Warnings);
        }
        try
        {
            await send(trimmed.Database, trimmed.Collection, trimmed.ToSpec());
            return OperationResult.Ok(validation.Warnings);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return OperationResult.Fail([e.Message], validation.Warnings);
        }
    }

    private static async Task<T?> Attempt<T>(Func<Task<T>> load, string what, List<string> problems)
    {
        try
        {
            return await load();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (what.Length > 0)
            {
                lock (problems)
                {
                    problems.Add($"{what}: {e.Message}");
                }
            }
            return default;
        }
    }
}
