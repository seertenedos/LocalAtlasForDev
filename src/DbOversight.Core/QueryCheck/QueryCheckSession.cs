using DbOversight.Core.Ports;
using DbOversight.Core.Queries;
using DbOversight.Core.Setup;
using MongoDB.Bson;
using MongoDB.Bson.IO;

namespace DbOversight.Core.QueryCheck;

/// <summary>
/// Watches the profiler between a start and a finish, and reports the collection scans made in between.
/// One check runs at a time; starting again replaces it.
/// <para>
/// A build gate must never pass because it was not looking. So each read leaves a marker query in the profiler, and
/// the next read expects to find it. If it is gone, entries were lost with it (the buffer wrapped, the database was
/// dropped, or profiling was turned off) and the check cannot pass.
/// </para>
/// </summary>
public sealed class QueryCheckSession(IMongoAdmin admin, SetupOptions options, TimeProvider time)
{
    /// <summary>A check that nobody finished stops by itself after this long.</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(6);

    /// <summary>Profiler entries can land slightly out of time order, so each read goes back this far again.</summary>
    private static readonly TimeSpan Overlap = TimeSpan.FromSeconds(2);
    private static readonly JsonWriterSettings RelaxedJson = new() { OutputMode = JsonOutputMode.RelaxedExtendedJson };

    private sealed class Watched(string name)
    {
        public string Name { get; } = name;
        /// <summary>The marker the next read must find. Null while recording is not known to be on.</summary>
        public string? Marker;
        public DateTimeOffset Start, Newest;
        /// <summary>Entries already taken that the overlap will read again.</summary>
        public Dictionary<string, DateTimeOffset> Seen = [];
        public long Queries;
    }

    /// <summary>Runs grouped for the report, which shows the one that read the most.</summary>
    private sealed class Scans(string query, string? note, string? suggestedIndex, ProfiledOperation first)
    {
        public string Query { get; } = query;
        public string? Note { get; } = note;
        public string? SuggestedIndex { get; } = suggestedIndex;
        public ProfiledOperation Worst = first;
        public long Runs;
    }

    private sealed class Run(DateTimeOffset startedAt, bool named, HashSet<string> databasesAtStart)
    {
        public DateTimeOffset StartedAt { get; } = startedAt;
        /// <summary>The caller chose the databases, so others are left alone.</summary>
        public bool Named { get; } = named;
        public HashSet<string> DatabasesAtStart { get; } = databasesAtStart;
        public Dictionary<string, Watched> Watched { get; } = [];
        public Dictionary<(ScanVerdict Verdict, string Shape, string? Note), Scans> Scans { get; } = [];
        public List<string> Gaps { get; } = [];

        public void AddGap(string gap)
        {
            if (!Gaps.Contains(gap)) Gaps.Add(gap);
        }
    }

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Run? _run;

    /// <summary>
    /// Turns recording on and starts the check. Databases that do not exist yet can be named.
    /// With no names it covers every database that exists now. Returns the databases covered.
    /// Throws <see cref="MongoAdminException"/> when recording could not be turned on.
    /// </summary>
    public async Task<IReadOnlyList<string>> StartAsync(IReadOnlyCollection<string> databases, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _run = null;
            var existing = await UserDatabasesAsync(ct);
            var run = new Run(time.GetUtcNow(), databases.Count > 0, [.. existing]);
            foreach (var name in databases.Count > 0 ? databases.Distinct() : existing)
            {
                var watched = new Watched(name);
                if (!await RecordAsync(watched, ct))
                    throw new MongoAdminException(MongoAdminFailure.CommandFailed, $"Profiling could not be turned on for {name}.");
                run.Watched[name] = watched;
            }
            _run = run;
            return run.Watched.Keys.Order(StringComparer.Ordinal).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Takes in new profiler entries. Call it often while a check runs; it does nothing otherwise.</summary>
    public async Task PollAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_run is null) return;
            if (time.GetUtcNow() - _run.StartedAt > MaxDuration)
            {
                _run = null;
                return;
            }
            await ReadAllAsync(_run, ct);
        }
        catch (MongoAdminException)
        {
            // The next successful read finds out through the marker whether anything was lost meanwhile.
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <param name="allowedCollections">Collections, as database.collection, whose scans do not fail the check.</param>
    /// <param name="allowGaps">Pass even when some queries may have been missed. A run that saw none still does not pass.</param>
    /// <returns>Null when no check is running.</returns>
    public async Task<QueryCheckReport?> FinishAsync(IReadOnlyCollection<string> allowedCollections, bool allowGaps, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_run is not { } run) return null;
            var notChecked = new List<string>();
            try
            {
                await ReadAllAsync(run, ct);
                if (run.Named)
                    notChecked = (await UserDatabasesAsync(ct)).Where(d => !run.DatabasesAtStart.Contains(d) && !run.Watched.ContainsKey(d)).ToList();
            }
            catch (MongoAdminException e)
            {
                run.AddGap($"The profiler could not be read at the end: {e.Message}");
            }
            _run = null;
            return Report(run, allowedCollections, allowGaps, notChecked);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<string>> UserDatabasesAsync(CancellationToken ct) =>
        (await admin.ListDatabasesAsync(ct)).Where(d => !UserDatabases.IsSystem(d) && d != options.ProbeDatabase).ToList();

    private async Task ReadAllAsync(Run run, CancellationToken ct)
    {
        if (!run.Named)
        {
            foreach (var name in await UserDatabasesAsync(ct))
            {
                if (run.Watched.ContainsKey(name)) continue;
                run.Watched[name] = new Watched(name);
                run.AddGap($"{name}: created after the check started, so its first queries were not recorded. Name it when you start the check.");
            }
        }
        foreach (var watched in run.Watched.Values) await ReadAsync(run, watched, ct);
    }

    /// <summary>Makes sure the profiler records everything in this database, and leaves the first marker.</summary>
    private async Task<bool> RecordAsync(Watched watched, CancellationToken ct)
    {
        var size = options.ProfileSizeMb * 1024L * 1024L;
        if (await admin.GetProfileCollectionSizeAsync(watched.Name, ct) != size)
            await admin.ResizeProfileCollectionAsync(watched.Name, size, ct);
        await admin.SetProfilingAsync(watched.Name, 2, null, ct);

        var marker = NewMarker();
        await admin.WriteProfileMarkerAsync(watched.Name, marker, ct);
        // The server's own clock, so the app's clock does not matter.
        if (await admin.FindProfileMarkerAsync(watched.Name, marker, ct) is not { } at) return false;
        watched.Marker = marker;
        watched.Start = watched.Newest = at;
        return true;
    }

    private async Task ReadAsync(Run run, Watched watched, CancellationToken ct)
    {
        if (watched.Marker is null)
        {
            await RecordAsync(watched, ct);
            return;
        }

        // In this order, so that whatever was recorded after the last marker is either read here or known to be lost.
        var next = NewMarker();
        await admin.WriteProfileMarkerAsync(watched.Name, next, ct);
        var from = watched.Newest - Overlap;
        var entries = await admin.ReadProfileAsync(watched.Name, from > watched.Start ? from : watched.Start, int.MaxValue, ct);
        // The old marker proves that nothing was lost, the new one that recording is still on.
        var intact = await admin.FindProfileMarkerAsync(watched.Name, watched.Marker, ct) is not null
            && await admin.FindProfileMarkerAsync(watched.Name, next, ct) is not null;

        var views = entries.Count > 0 ? await admin.ListViewsAsync(watched.Name, ct) : [];
        Take(run, watched, entries, views);
        if (intact)
        {
            watched.Marker = next;
            return;
        }

        var stillOn = (await admin.GetProfilingStatusAsync(watched.Name, ct)).Level == 2;
        run.AddGap(stillOn
            ? $"{watched.Name}: the profile buffer was overwritten or replaced before it was read. Raise DB_OVERSIGHT_PROFILE_SIZE_MB (now {options.ProfileSizeMb}), or load test data before you start the check."
            : $"{watched.Name}: recording stopped, because the database was dropped or its profiling was turned off. Empty the collections instead of dropping the database, or drop it before you start the check.");
        watched.Marker = null;
        await RecordAsync(watched, ct);
    }

    private static string NewMarker() => $"db-oversight-query-check-{Guid.NewGuid():N}";

    private static void Take(Run run, Watched watched, IReadOnlyList<BsonDocument> entries, IReadOnlyList<ViewDefinition> views)
    {
        foreach (var entry in entries)
        {
            if (!entry.TryGetValue("ts", out var ts) || !ts.IsValidDateTime) continue;
            var at = new DateTimeOffset(ts.ToUniversalTime());
            var json = entry.ToJson(RelaxedJson);
            if (!watched.Seen.TryAdd(json, at)) continue;
            if (at > watched.Newest) watched.Newest = at;
            Judge(run, watched, entry, json, views);
        }
        watched.Seen = watched.Seen.Where(s => s.Value >= watched.Newest - Overlap).ToDictionary();
    }

    private static void Judge(Run run, Watched watched, BsonDocument entry, string json, IReadOnlyList<ViewDefinition> views)
    {
        var app = entry.TryGetValue("appName", out var name) && name.IsString ? name.AsString : null;
        if (DbOversightApp.IsOwn(app) || DbOversightApp.IsStackHelper(app)) return;

        // The profiler cuts a large command down to a piece of text, so its filter is unknown.
        if (UnreadableEntry.From(entry) is { } unreadable)
        {
            watched.Queries++;
            if (unreadable.Scanned) Add(run, ScanVerdict.Scan, unreadable.Query, unreadable.Query, unreadable.Note, null, unreadable.Operation, isRun: true);
            return;
        }
        if (ProfileEntryParser.Parse(json) is not { } op) return;

        if (!op.IsGetMore) watched.Queries++;
        var expanded = ViewDefinition.Expand(op, views);
        var (verdict, note) = CollectionScanRule.Judge(expanded);
        if (verdict == ScanVerdict.None) return;

        var shape = QueryShape.From(op);
        var isView = !ReferenceEquals(expanded, op);
        if (isView) note = $"{op.Collection} is a view, so the index belongs on the collection behind it. {note}".TrimEnd();
        Add(run, verdict, shape.Key, shape.Summary, note,
            verdict == ScanVerdict.Scan && !isView ? QueryCheckReport.SuggestIndex(shape) : null, op, !op.IsGetMore);
    }

    private static void Add(Run run, ScanVerdict verdict, string key, string query, string? note, string? index, ProfiledOperation op, bool isRun)
    {
        if (!run.Scans.TryGetValue((verdict, $"{op.Database}.{op.Collection}|{key}", note), out var scans))
            run.Scans[(verdict, $"{op.Database}.{op.Collection}|{key}", note)] = scans = new Scans(query, note, index, op);
        if (isRun) scans.Runs++;
        if (op.DocsExamined > scans.Worst.DocsExamined) scans.Worst = op;
    }

    private static QueryCheckReport Report(Run run, IReadOnlyCollection<string> allowedCollections, bool allowGaps, IReadOnlyList<string> notChecked)
    {
        var queries = run.Watched.Values.Sum(w => w.Queries);
        if (run.Named)
        {
            foreach (var silent in run.Watched.Values.Where(w => w.Queries == 0))
                run.AddGap($"{silent.Name}: no queries were recorded. Check that the tests use this database name and this MongoDB.");
        }
        else if (queries == 0)
        {
            run.AddGap("No queries were recorded. Check that the tests use this MongoDB, and name their database when you start the check.");
        }

        List<ScannedQuery> Of(ScanVerdict verdict) => run.Scans.Where(s => s.Key.Verdict == verdict)
            .OrderByDescending(s => s.Value.Worst.DocsExamined).ThenBy(s => s.Key.Shape, StringComparer.Ordinal)
            .Select(s => s.Value)
            .Select(s => new ScannedQuery
            {
                Database = s.Worst.Database,
                Collection = s.Worst.Collection,
                Query = s.Query,
                Runs = Math.Max(s.Runs, 1),
                DocsExamined = s.Worst.DocsExamined,
                Returned = s.Worst.Returned,
                AppName = s.Worst.AppName,
                Note = s.Note,
                SuggestedIndex = s.SuggestedIndex,
            }).ToList();

        var scans = Of(ScanVerdict.Scan).ToLookup(s => allowedCollections.Contains(s.Namespace));
        return new QueryCheckReport
        {
            Verdict = scans[false].Any() ? QueryCheckVerdict.Failed
                : queries == 0 || (run.Gaps.Count > 0 && !allowGaps) ? QueryCheckVerdict.Incomplete
                : QueryCheckVerdict.Passed,
            Databases = run.Watched.Keys.Order(StringComparer.Ordinal).ToList(),
            QueriesChecked = queries,
            Scans = scans[false].ToList(),
            Allowed = scans[true].ToList(),
            WholeCollectionReads = Of(ScanVerdict.WholeCollection),
            Gaps = run.Gaps,
            NotChecked = notChecked,
        };
    }
}
