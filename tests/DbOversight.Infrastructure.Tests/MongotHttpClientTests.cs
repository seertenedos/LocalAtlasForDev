using System.Net;
using DbOversight.Core.Models;
using DbOversight.Infrastructure.Mongot;

namespace DbOversight.Infrastructure.Tests;

public class MongotHttpClientTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }

    private static MongotHttpClient Create(StubHandler h)
        => new(new HttpClient(h), new MongotOptions());

    [Fact]
    public async Task Ready_is_true_on_200_and_hits_the_ready_endpoint()
    {
        var h = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        Assert.Equal(MongotReadiness.Ready, await Create(h).GetReadinessAsync(default));
        Assert.Equal(new Uri("http://localhost:8080/ready"), Assert.Single(h.Requests));
    }

    [Fact]
    public async Task Reachable_but_503_is_not_serving()
        => Assert.Equal(MongotReadiness.NotServing,
            await Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))).GetReadinessAsync(default));

    [Fact]
    public async Task Connection_failure_is_unreachable()
        => Assert.Equal(MongotReadiness.Unreachable,
            await Create(new StubHandler(_ => throw new HttpRequestException("refused"))).GetReadinessAsync(default));

    [Fact]
    public async Task Timeout_is_unreachable_not_an_exception()
        => Assert.Equal(MongotReadiness.Unreachable,
            await Create(new StubHandler(_ => throw new TaskCanceledException("timeout"))).GetReadinessAsync(default));

    [Fact]
    public async Task Caller_cancellation_still_propagates()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var client = Create(new StubHandler(_ => throw new OperationCanceledException(cts.Token)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetReadinessAsync(cts.Token));
    }

    [Fact]
    public async Task Metrics_are_parsed_from_the_metrics_endpoint()
    {
        var h = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("a{x=\"1\"} 2\n") });
        var s = Assert.Single(await Create(h).GetMetricsAsync(default));
        Assert.Equal("a", s.Name);
        Assert.Equal(2d, s.Value);
        Assert.Equal(new Uri("http://localhost:9946/metrics"), Assert.Single(h.Requests));
    }

    [Fact]
    public async Task Metrics_failure_surfaces_the_status()
        => await Assert.ThrowsAsync<HttpRequestException>(
            () => Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))).GetMetricsAsync(default));
}
