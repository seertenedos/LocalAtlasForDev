using System.Text.Json.Serialization;
using LocalAtlas.Core.Indexes;
using LocalAtlas.Core.Models;
using LocalAtlas.Core.Ports;
using LocalAtlas.Core.Setup;
using LocalAtlas.Core.Queries;
using LocalAtlas.Core.QueryCheck;
using LocalAtlas.Core.Resources;
using LocalAtlas.Infrastructure;
using LocalAtlas.Infrastructure.Backups;
using LocalAtlas.Infrastructure.Metrics;
using LocalAtlas.Infrastructure.Mongo;
using LocalAtlas.Infrastructure.Mongot;
using LocalAtlas.Web.Endpoints;
using LocalAtlas.Web.Components;
using LocalAtlas.Web.Setup;
using LocalAtlas.Web.Queries;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    // The default of 32 KB drops the connection when a search with a long vector is pasted into the Search tester.
    .AddHubOptions(o => o.MaximumReceiveMessageSize = 1024 * 1024);
builder.Services.AddLocalAtlasInfrastructure(
    builder.Configuration.GetSection("LocalAtlas:Mongot").Get<MongotOptions>(),
    builder.Configuration.GetSection(MongoOptions.SectionName).Get<MongoOptions>(),
    builder.Configuration.GetSection("LocalAtlas:Metrics").Get<MetricsOptions>(),
    builder.Configuration.GetSection(SetupOptions.SectionName).Get<SetupOptions>(),
    builder.Configuration.GetSection(BackupOptions.SectionName).Get<BackupOptions>(),
    builder.Configuration.GetSection("LocalAtlas:Resources").Get<ResourceUsageOptions>());
builder.Services.AddHostedService<SetupRunner>();
// Enums as names in the JSON endpoints, so scripts read "Backup" rather than 0.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Slow queries: one in-memory log for the app, filled from the profiler by a background poller.
builder.Services.AddSingleton<SlowQueryLog>();
builder.Services.AddSingleton(sp => new SlowQueryMonitor(
    sp.GetRequiredService<IMongoAdmin>(), sp.GetRequiredService<SlowQueryLog>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddHostedService<SlowQueryPoller>();
// The CI check reads the profiler itself: it covers one test run, and it must notice lost entries.
builder.Services.AddSingleton<QueryCheckSession>();
builder.Services.AddHostedService<QueryCheckPoller>();
builder.Services.AddSingleton<IndexChanger>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

// Plain HTTP on purpose: the app is bound to loopback by compose for local development.
app.MapStaticAssets();
app.MapGet("/healthz", () => Results.Ok("ok"));
// Proves the app can reach mongot through the shared network namespace, and that mongot is serving.
app.MapGet("/healthz/mongot", async (IMongotClient mongot, CancellationToken ct) =>
{
    var readiness = await mongot.GetReadinessAsync(ct);
    return readiness == MongotReadiness.Ready
        ? Results.Ok(readiness.ToString())
        : Results.Text(readiness.ToString(), statusCode: StatusCodes.Status503ServiceUnavailable);
});
// 200 once every setup step has passed, 503 with the steps until then. Used by the compose check in CI.
app.MapGet("/healthz/setup", (SetupState state) =>
{
    var report = state.LastReport;
    var body = new
    {
        allDone = report?.AllDone ?? false,
        finishedAt = report?.FinishedAt,
        mongod = report?.Versions?.Mongod,
        compatibilityWarning = report?.CompatibilityWarning,
        steps = state.Steps.Select(s => new { s.Name, State = s.State.ToString(), s.Detail, s.Error }),
    };
    return Results.Json(body, statusCode: report?.AllDone == true ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
});
app.MapBackupEndpoints();
app.MapQueryCheckEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

public partial class Program;
