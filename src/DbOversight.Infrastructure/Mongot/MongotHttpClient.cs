using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;

namespace DbOversight.Infrastructure.Mongot;

public sealed class MongotHttpClient(HttpClient http, MongotOptions options) : IMongotClient
{
    public async Task<MongotReadiness> GetReadinessAsync(CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(new Uri(options.HealthBaseAddress, "/ready"), ct);
            return response.IsSuccessStatusCode ? MongotReadiness.Ready : MongotReadiness.NotServing;
        }
        catch (HttpRequestException)
        {
            return MongotReadiness.Unreachable;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // HttpClient.Timeout surfaces as a cancellation the caller did not ask for.
            return MongotReadiness.Unreachable;
        }
    }

    public async Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct)
    {
        using var response = await http.GetAsync(new Uri(options.MetricsBaseAddress, "/metrics"), ct);
        response.EnsureSuccessStatusCode();
        return PrometheusTextParser.Parse(await response.Content.ReadAsStringAsync(ct));
    }
}
