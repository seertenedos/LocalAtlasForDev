using DbOversight.Core.Ports;
using DbOversight.Core.Queries;
using DbOversight.Core.QueryCheck;
using Microsoft.AspNetCore.Mvc;

namespace DbOversight.Web.Endpoints;

/// <summary>
/// A gate for an application's own CI build: start, run the tests, finish. Finish answers 200 only when the tests
/// made no collection scan, so `curl --fail-with-body` fails the build. See docs/query-check.md.
/// </summary>
public static class QueryCheckEndpoints
{
    public static IEndpointRouteBuilder MapQueryCheckEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/query-check").AddEndpointFilter(BackupEndpoints.RequireHeader);

        group.MapPost("/start", async ([FromQuery] string[]? database, QueryCheckSession check, CancellationToken ct) =>
        {
            var names = database ?? [];
            if (names.FirstOrDefault(n => !IsDatabaseName(n)) is { } bad)
                return Text($"\"{bad}\" is not the name of a database this check can watch.", StatusCodes.Status400BadRequest);
            try
            {
                var watched = await check.StartAsync(names, ct);
                return Text(watched.Count > 0
                    ? $"Query check started for {string.Join(", ", watched)}."
                    : "Query check started, but there are no databases yet. Add ?database=NAME for each one the tests will create.");
            }
            catch (MongoAdminException e)
            {
                return Text($"The query check could not start: {e.Message}", StatusCodes.Status503ServiceUnavailable);
            }
        });

        group.MapPost("/finish", async ([FromQuery] string[]? allow, bool? allowGaps, string? format, QueryCheckSession check, CancellationToken ct) =>
        {
            var allowed = allow ?? [];
            if (allowed.FirstOrDefault(a => a.IndexOf('.') <= 0 || a.EndsWith('.')) is { } bad)
                return Text($"\"{bad}\" is not a collection. Write allow=database.collection.", StatusCodes.Status400BadRequest);

            var report = await check.FinishAsync(allowed, allowGaps ?? false, ct);
            if (report is null)
                return Text("No query check is running. Start one before the tests; restarting the app also ends it.", StatusCodes.Status409Conflict);
            var status = report.Verdict == QueryCheckVerdict.Passed ? StatusCodes.Status200OK : StatusCodes.Status422UnprocessableEntity;
            return format == "json" ? Results.Json(report, statusCode: status) : Text(report.ToText(), status);
        });

        return app;
    }

    private static bool IsDatabaseName(string name) =>
        name.Length is > 0 and < 64 && name.IndexOfAny(['/', '\\', '.', ' ', '"', '$', '*', '<', '>', ':', '|', '?', '\0']) < 0
        && !UserDatabases.IsSystem(name);

    private static IResult Text(string text, int status = StatusCodes.Status200OK) =>
        Results.Text(text.TrimEnd() + "\n", statusCode: status);
}
