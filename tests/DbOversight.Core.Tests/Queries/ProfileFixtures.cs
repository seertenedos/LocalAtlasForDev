using DbOversight.Core.Queries;

namespace DbOversight.Core.Tests.Queries;

/// <summary>Real system.profile entries captured from MongoDB 9.0.9 (see Fixtures/profile-9.0.9.jsonl).</summary>
internal static class ProfileFixtures
{
    private static readonly string[] Lines =
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "profile-9.0.9.jsonl"));

    /// <summary>The first captured entry with this op whose JSON contains the given text.</summary>
    public static string Raw(string op, string containing) =>
        Lines.First(l => l.StartsWith($"{{\"op\":\"{op}\"", StringComparison.Ordinal) && l.Contains(containing, StringComparison.Ordinal));

    public static ProfiledOperation Parsed(string op, string containing) =>
        ProfileEntryParser.Parse(Raw(op, containing)) ?? throw new InvalidOperationException("Fixture was ignored by the parser");

    public static IEnumerable<ProfiledOperation> All() =>
        Lines.Select(ProfileEntryParser.Parse).Where(o => o is not null)!;

    /// <summary>Builds a find entry by hand for cases the capture does not hold.</summary>
    public static ProfiledOperation Find(
        string filter, string? sort = null, string plan = "COLLSCAN", long docs = 1000, long keys = 0, long returned = 10,
        bool sortStage = false, string? extra = null, string ns = "shop.orders", string? app = "orders-api")
    {
        var sortPart = sort is null ? "" : $",\"sort\":{sort}";
        var extraPart = extra is null ? "" : "," + extra;
        var json = $$"""
            {"op":"query","ns":"{{ns}}","command":{"find":"{{ns.Split('.')[1]}}","filter":{{filter}}{{sortPart}}{{extraPart}},"$db":"{{ns.Split('.')[0]}}"},
             "keysExamined":{{keys}},"docsExamined":{{docs}},"nreturned":{{returned}},"hasSortStage":{{(sortStage ? "true" : "false")}},
             "millis":3,"micros":3200,"planSummary":"{{plan}}","ts":{"$date":"2026-12-21T05:00:00.000Z"},"appName":"{{app}}"}
            """;
        return ProfileEntryParser.Parse(json) ?? throw new InvalidOperationException("Hand-built entry was ignored by the parser");
    }

    public static ProfiledOperation Aggregate(string pipeline, string? plan = "COLLSCAN", long docs = 1000, long returned = 10, bool sortStage = false)
    {
        var planPart = plan is null ? "" : $",\"planSummary\":\"{plan}\"";
        var json = $$"""
            {"op":"command","ns":"shop.orders","command":{"aggregate":"orders","pipeline":{{pipeline}},"cursor":{},"$db":"shop"},
             "keysExamined":0,"docsExamined":{{docs}},"nreturned":{{returned}},"hasSortStage":{{(sortStage ? "true" : "false")}},
             "queryShapeHash":"ABCDEF","millis":1,"micros":1200{{planPart}},"ts":{"$date":"2026-12-21T05:00:00.000Z"},"appName":"orders-api"}
            """;
        return ProfileEntryParser.Parse(json) ?? throw new InvalidOperationException("Hand-built entry was ignored by the parser");
    }
}
