using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using MongoDB.Bson;

namespace DbOversight.Core.Search;

/// <summary>
/// What a test search produced. Notes explain surprises, such as why nothing matched. MatchCount is null for
/// vector searches, which have no total. MetaJson is set only when the search asked for facets.
/// </summary>
public sealed record SearchQueryResult(
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Notes,
    IReadOnlyList<SearchHitView> Hits,
    TimeSpan RoundTrip,
    string StageName,
    string StageJson,
    long? MatchCount = null,
    bool MatchCountIsLowerBound = false,
    string? MetaJson = null,
    SearchTiming? Timing = null)
{
    public bool Succeeded => Errors.Count == 0;

    public static SearchQueryResult Fail(params IReadOnlyList<string> errors) => new(errors, [], [], TimeSpan.Zero, "", "");
}

/// <summary>What the Search tester page calls: builds the stage, runs it, and explains the outcome.</summary>
public sealed class SearchQueryTester(ISearchIndexCatalog catalog, ISearchQueryRunner runner)
{
    public Task<SearchIndexListing> ListIndexesAsync(CancellationToken ct) => catalog.ListAllAsync(ct);

    /// <summary>
    /// The other namespaces that list this same index. MongoDB lists the indexes of a collection and of its views
    /// on each of them, without saying where an index belongs, and searching the wrong one gives few or no results.
    /// </summary>
    public static IReadOnlyList<string> AlsoListedOn(SearchIndexInfo index, IEnumerable<SearchIndexInfo> all)
    {
        ArgumentNullException.ThrowIfNull(index);
        return index.Id is null ? [] : all.Where(i => i.Id == index.Id && (i.Database, i.Collection) != (index.Database, index.Collection))
            .Select(i => $"{i.Database}.{i.Collection}").ToList();
    }

    public async Task<SearchQueryResult> RunAsync(SearchIndexInfo index, SearchQueryInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(input);
        try
        {
            // MongoDB answers a search on a missing index with no results rather than an error, so look first.
            var current = (await catalog.ListAsync(index.Database, index.Collection, ct)).FirstOrDefault(i => i.Name == index.Name);
            if (current is null)
            {
                return SearchQueryResult.Fail($"The index {index.Name} no longer exists on {index.Database}.{index.Collection}.");
            }
            if (!current.Queryable)
            {
                return SearchQueryResult.Fail(
                    $"The index {index.Name} cannot answer searches yet. Its status is {DisplayFormat.StatusLabel(current.Status)}.");
            }

            var notes = new List<string>();
            var errors = new List<string>();
            var stage = await BuildAsync(current, input, notes, errors, ct);
            return stage is null ? SearchQueryResult.Fail(errors) : await RunAsync(current, input, stage, notes, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return SearchQueryResult.Fail(CleanError(e.Message));
        }
    }

    /// <summary>The form as JSON, to carry on editing by hand. Null, with an error, when the form is not complete.</summary>
    public async Task<string?> ToJsonAsync(SearchIndexInfo index, SearchQueryInput input, List<string> errors, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(input);
        try
        {
            var stage = await BuildAsync(index, input, [], errors, ct);
            return stage is null ? null : JsonText.Format(stage);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            errors.Add(CleanError(e.Message));
            return null;
        }
    }

    private async Task<BsonDocument?> BuildAsync(
        SearchIndexInfo index, SearchQueryInput input, List<string> notes, List<string> errors, CancellationToken ct)
    {
        if (input.UseJson)
        {
            return SearchStageBuilder.FromJson(index, input.Json, errors);
        }
        if (index.Type == SearchIndexType.Search)
        {
            return SearchStageBuilder.FromForm(index.Name, input, errors);
        }

        var path = input.VectorPath.Trim();
        if (path.Length == 0)
        {
            errors.Add("Enter the vector field to search.");
            return null;
        }
        var ids = SearchStageBuilder.ParseIds(input.SimilarToId);
        var sample = await runner.FindVectorAsync(index.Database, index.Collection, path, SearchIndexFields.Dimensions(index, path), ids, ct);
        if (sample is null)
        {
            errors.Add(ids.Count == 0
                ? $"No document in {index.Database}.{index.Collection} has a usable vector in '{path}'."
                : $"No document with _id {input.SimilarToId.Trim()} has a usable vector in '{path}'.");
            return null;
        }
        notes.Add($"Comparing with the vector of document {SearchHitView.IdText(sample.DocumentId)}.");
        return SearchStageBuilder.SimilarTo(index.Name, path, sample.Vector, input.EffectiveLimit);
    }

    private async Task<SearchQueryResult> RunAsync(
        SearchIndexInfo index, SearchQueryInput input, BsonDocument stage, List<string> notes, CancellationToken ct)
    {
        var request = new SearchQueryRequest(index.Database, index.Collection, index.Type, stage, input.EffectiveLimit);
        SearchRun run;
        try
        {
            run = await runner.RunAsync(request, ct);
        }
        // The form always asks for highlights, but mongot refuses the whole search when a field cannot give them.
        catch (Exception e) when (!input.UseJson && stage.Contains("highlight")
            && e.Message.Contains("Highlights cannot be generated", StringComparison.Ordinal))
        {
            stage.Remove("highlight");
            notes.Add("Matched words are not marked, because this index cannot highlight the chosen field.");
            run = await runner.RunAsync(request, ct);
        }

        SearchTiming? timing = null;
        try
        {
            timing = SearchTiming.Read(await runner.ExplainAsync(request, ct));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            notes.Add($"No timing breakdown: {CleanError(e.Message)}");
        }

        if (index.Status != SearchIndexStatus.Ready)
        {
            notes.Add($"The index status is {DisplayFormat.StatusLabel(index.Status)}, so results may be incomplete or come from its previous version.");
        }
        if (timing is { DroppedByLookup: > 0 })
        {
            notes.Add($"{timing.DroppedByLookup} matches were dropped because their documents are gone from the collection. The index is still catching up.");
        }
        if (run.Hits.Count == 0)
        {
            notes.AddRange(WhyNothingMatched(index, input, timing));
        }

        var count = run.Meta is { } m && m.TryGetValue("count", out var c) && c.IsBsonDocument ? c.AsBsonDocument : null;
        var total = Number(count, "total");
        var isSearch = index.Type == SearchIndexType.Search;
        return new SearchQueryResult(
            [], notes,
            run.Hits.Select((h, i) => SearchHitView.From(h, i + 1)).ToList(),
            run.RoundTrip,
            SearchStageBuilder.StageName(index.Type),
            JsonText.Format(SearchHitView.Shorten(stage)),
            total ?? Number(count, "lowerBound") ?? (isSearch && run.Hits.Count == 0 ? 0 : null),
            MatchCountIsLowerBound: total is null && count is not null,
            MetaJson: run.Meta?.Contains("facet") == true ? JsonText.Format(run.Meta) : null,
            Timing: timing);
    }

    private static IEnumerable<string> WhyNothingMatched(SearchIndexInfo index, SearchQueryInput input, SearchTiming? timing)
    {
        if (timing?.IndexedDocuments == 0)
        {
            yield return "The index holds no documents. Check that the collection has data and that the index maps fields it contains.";
            yield break;
        }
        if (input.UseJson || index.Type != SearchIndexType.Search)
        {
            yield break;
        }
        var fields = SearchIndexFields.Read(index);
        if (fields.Dynamic || input.Match == SearchMatch.Autocomplete)
        {
            yield break;
        }
        if (fields.Text.Count == 0)
        {
            yield return fields.Autocomplete.Count > 0
                ? $"This index has no plain text fields. Try Autocomplete on {string.Join(" or ", fields.Autocomplete)}."
                : "This index has no text fields, so words cannot match. Use the JSON query for numbers, dates and exact values.";
        }
        else
        {
            yield return $"The index covers only these text fields: {string.Join(", ", fields.Text)}. Text elsewhere is not found.";
        }
    }

    private static long? Number(BsonDocument? d, string name) =>
        d is not null && d.TryGetValue(name, out var v) && v.IsNumeric ? v.ToInt64() : null;

    /// <summary>Keeps mongot's own words and drops the server's wrapping ("... :: caused by :: reason").</summary>
    private static string CleanError(string message)
    {
        const string marker = ":: caused by ::";
        var at = message.LastIndexOf(marker, StringComparison.Ordinal);
        return at < 0 ? message : message[(at + marker.Length)..].Trim();
    }
}
