using System.Net;
using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DbOversight.Web.Tests;

public class MongotHealthEndpointTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed class FakeMongot(MongotReadiness readiness) : IMongotClient
    {
        public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(readiness);
        public Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<MetricSample>>([]);
    }

    private HttpClient ClientWith(MongotReadiness readiness) => factory.WithWebHostBuilder(b =>
        b.ConfigureServices(s => s.AddSingleton<IMongotClient>(new FakeMongot(readiness)))).CreateClient();

    [Fact]
    public async Task Ready_is_200()
        => Assert.Equal(HttpStatusCode.OK, (await ClientWith(MongotReadiness.Ready).GetAsync("/healthz/mongot")).StatusCode);

    [Theory]
    [InlineData(MongotReadiness.NotServing)]
    [InlineData(MongotReadiness.Unreachable)]
    public async Task Anything_else_is_503_with_the_state_in_the_body(MongotReadiness readiness)
    {
        var response = await ClientWith(readiness).GetAsync("/healthz/mongot");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(readiness.ToString(), await response.Content.ReadAsStringAsync());
    }
}
