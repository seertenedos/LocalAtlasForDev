using LocalAtlas.Core.Metrics;
using LocalAtlas.Core.Ports;

namespace LocalAtlas.Infrastructure.Mongot;

public sealed class MongotHttpClient(HttpClient http, MongotOptions options) : IMongotClient
{
    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(new Uri(options.HealthBaseAddress, "/ready"), ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct)
    {
        using var response = await http.GetAsync(new Uri(options.MetricsBaseAddress, "/metrics"), ct);
        response.EnsureSuccessStatusCode();
        return PrometheusTextParser.Parse(await response.Content.ReadAsStringAsync(ct));
    }
}
