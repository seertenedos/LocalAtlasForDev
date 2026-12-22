using DbOversight.Core.Backups;
using Microsoft.AspNetCore.Http.Features;

namespace DbOversight.Web.Endpoints;

/// <summary>
/// HTTP access to backups, for scripts and CI: list, create, restore, delete and download as a zip.
/// </summary>
public static class BackupEndpoints
{
    /// <summary>
    /// Required on every request that changes something. A browser will not send a custom header to another
    /// origin without a CORS preflight, which this app never grants, so a web page cannot trigger a restore.
    /// </summary>
    public const string RequestHeader = "X-DbOversight";

    /// <summary>The header's name up to version 0.1, still accepted so existing scripts keep working.</summary>
    public const string FormerRequestHeader = "X-LocalAtlas";

    public sealed record CreateBackupRequest(string? Note);

    public static IEndpointRouteBuilder MapBackupEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/backups");

        group.MapGet("/", (BackupService backups, CancellationToken ct) => backups.ListAsync(ct));

        group.MapPost("/", async (HttpRequest request, BackupService backups) =>
        {
            CreateBackupRequest? body = null;
            if (request.HasJsonContentType())
            {
                try
                {
                    body = await request.ReadFromJsonAsync<CreateBackupRequest>();
                }
                catch (System.Text.Json.JsonException e)
                {
                    return Results.BadRequest(new { error = $"The body is not valid JSON: {e.Message}" });
                }
            }
            // Not the request's token: a client that gives up should not leave a half-written backup behind.
            return ToResult(await backups.CreateAsync(body?.Note, CancellationToken.None));
        }).AddEndpointFilter(RequireHeader);

        // The zip as the raw request body: curl --data-binary @backup.zip -H 'Content-Type: application/zip'.
        group.MapPost("/upload", async (HttpContext http, BackupService backups) =>
        {
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            {
                // Kestrel's 30 MB default is far below a real backup; the import enforces the app's own limit.
                size.MaxRequestBodySize = backups.UploadLimits.MaxZipBytes + 1;
            }
            var outcome = await backups.ImportAsync(http.Request.Body, http.RequestAborted);
            return outcome is { Succeeded: false, Busy: false } ? Results.BadRequest(outcome) : ToResult(outcome);
        }).AddEndpointFilter(RequireHeader);

        group.MapPost("/{id}/restore", async (string id, bool? backupFirst, BackupService backups, CancellationToken ct) =>
        {
            if (await Lookup(id, backups, ct) is { } problem)
            {
                return problem;
            }
            return ToResult(await backups.RestoreAsync(id, backupFirst ?? true, CancellationToken.None));
        }).AddEndpointFilter(RequireHeader);

        group.MapDelete("/{id}", async (string id, BackupService backups, CancellationToken ct) =>
        {
            if (await Lookup(id, backups, ct) is { } problem)
            {
                return problem;
            }
            return ToResult(await backups.DeleteAsync(id, ct));
        }).AddEndpointFilter(RequireHeader);

        group.MapGet("/{id}/download", async (string id, BackupService backups, CancellationToken ct) =>
        {
            if (await Lookup(id, backups, ct) is { } problem)
            {
                return problem;
            }
            return Results.Stream(
                stream => backups.WriteZipAsync(id, stream, ct), "application/zip", fileDownloadName: $"db-oversight-backup-{id}.zip");
        });

        return app;
    }

    private static async Task<IResult?> Lookup(string id, BackupService backups, CancellationToken ct)
    {
        if (!BackupIds.IsValid(id))
        {
            return Results.BadRequest(new { error = $"\"{id}\" is not a backup id." });
        }
        var all = await backups.ListAsync(ct);
        return all.Any(m => m.Id == id) ? null : Results.NotFound(new { error = $"There is no backup {id}." });
    }

    private static IResult ToResult(BackupOutcome outcome) => outcome switch
    {
        { Succeeded: true } => Results.Ok(outcome),
        { Busy: true } => Results.Json(outcome, statusCode: StatusCodes.Status409Conflict),
        _ => Results.Json(outcome, statusCode: StatusCodes.Status500InternalServerError),
    };

    internal static async ValueTask<object?> RequireHeader(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var headers = context.HttpContext.Request.Headers;
        if (!headers.ContainsKey(RequestHeader) && !headers.ContainsKey(FormerRequestHeader))
        {
            return Results.BadRequest(new { error = $"Send the header \"{RequestHeader}: 1\" with requests that change something." });
        }
        return await next(context);
    }
}
