using System.Text.Json.Serialization;
using DbOversight.Core.Indexes;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Setup;
using DbOversight.Core.Queries;
using DbOversight.Core.QueryCheck;
using DbOversight.Core.Resources;
using DbOversight.Infrastructure;
using DbOversight.Infrastructure.Backups;
using DbOversight.Infrastructure.Metrics;
using DbOversight.Infrastructure.Mongo;
using DbOversight.Infrastructure.Mongot;
using DbOversight.Web;
using DbOversight.Web.Endpoints;
using DbOversight.Web.Components;
using DbOversight.Web.Setup;
using DbOversight.Web.Queries;

var builder = WebApplication.CreateBuilder(args);
var formerSettings = builder.Configuration.AddFormerSettings();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    // The default of 32 KB drops the connection when a search with a long vector is pasted into the Search tester.
    .AddHubOptions(o => o.MaximumReceiveMessageSize = 1024 * 1024);
builder.Services.AddDbOversightInfrastructure(
    builder.Configuration.GetSection("DbOversight:Mongot").Get<MongotOptions>(),
    builder.Configuration.GetSection(MongoOptions.SectionName).Get<MongoOptions>(),
    builder.Configuration.GetSection("DbOversight:Metrics").Get<MetricsOptions>(),
    builder.Configuration.GetSection(SetupOptions.SectionName).Get<SetupOptions>(),
    builder.Configuration.GetSection(BackupOptions.SectionName).Get<BackupOptions>(),
    builder.Configuration.GetSection("DbOversight:Resources").Get<ResourceUsageOptions>());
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

if (formerSettings.Count > 0)
{
    app.Logger.LogWarning("These settings use the app's former name. They still work, but rename LocalAtlas to DbOversight in: {Settings}",
        string.Join(", ", formerSettings));
}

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
