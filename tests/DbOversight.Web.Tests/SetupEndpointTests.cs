using System.Net;
using System.Text.Json;
using DbOversight.Core.Models;
using DbOversight.Core.Setup;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DbOversight.Web.Tests;

public class SetupEndpointTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private (HttpClient, SetupState) ClientWithState()
    {
        var state = new SetupState();
        var client = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton(state))).CreateClient();
        return (client, state);
    }

    [Fact]
    public async Task Before_the_first_run_it_is_503_with_pending_steps()
    {
        var (client, _) = ClientWithState();
        var response = await client.GetAsync("/healthz/setup");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.GetProperty("allDone").GetBoolean());
        Assert.Equal(SetupSteps.All.Count, json.RootElement.GetProperty("steps").GetArrayLength());
    }

    [Fact]
    public async Task After_a_passing_run_it_is_200()
    {
        var (client, state) = ClientWithState();
        state.Complete(new SetupReport(
            SetupSteps.All.Select(n => new SetupStepResult(n, StepState.Done)).ToArray(),
            new ServerVersions("9.0.9", null), null, DateTimeOffset.UtcNow));
        var response = await client.GetAsync("/healthz/setup");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("9.0.9", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Setup_page_renders_interactively()
    {
        var html = await factory.CreateClient().GetStringAsync("/setup");
        Assert.Contains("Setup", html);
        Assert.Contains("<!--Blazor:", html);
    }
}
