using LocalAtlas.Core.Models;
using LocalAtlas.Core.Ports;
using LocalAtlas.Infrastructure;
using LocalAtlas.Infrastructure.Metrics;
using LocalAtlas.Infrastructure.Mongo;
using LocalAtlas.Infrastructure.Mongot;
using LocalAtlas.Web.Components;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddLocalAtlasInfrastructure(
    builder.Configuration.GetSection("LocalAtlas:Mongot").Get<MongotOptions>(),
    builder.Configuration.GetSection(MongoOptions.SectionName).Get<MongoOptions>(),
    builder.Configuration.GetSection("LocalAtlas:Metrics").Get<MetricsOptions>());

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
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

public partial class Program;
