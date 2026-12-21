using System.Net;
using LocalAtlas.Infrastructure.Mongot;

namespace LocalAtlas.Infrastructure.Tests;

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
        Assert.True(await Create(h).IsReadyAsync(default));
        Assert.Equal(new Uri("http://localhost:8080/ready"), Assert.Single(h.Requests));
    }

    [Fact]
    public async Task Ready_is_false_on_503()
        => Assert.False(await Create(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))).IsReadyAsync(default));

    [Fact]
    public async Task Ready_is_false_when_connection_fails()
        => Assert.False(await Create(new StubHandler(_ => throw new HttpRequestException("refused"))).IsReadyAsync(default));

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
