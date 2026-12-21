using LocalAtlas.Core.Metrics;
using LocalAtlas.Core.Ports;
using LocalAtlas.Infrastructure.Metrics;
using LocalAtlas.Infrastructure.Mongot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LocalAtlas.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers adapters that exist so far. Mongo adapters arrive with the setup package.</summary>
    public static IServiceCollection AddLocalAtlasInfrastructure(this IServiceCollection services, MongotOptions? mongot = null,
        MetricsOptions? metrics = null)
    {
        services.AddSingleton(mongot ?? new MongotOptions());
        services.AddHttpClient<IMongotClient, MongotHttpClient>()
            .ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(5));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IMetricHistory>(sp =>
            new InMemoryMetricHistory(TimeSpan.FromHours(6), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(metrics ?? new MetricsOptions());
        services.AddSingleton<IDiskSpaceProbe, DriveInfoDiskProbe>();
        services.AddSingleton<MetricsCollector>();
        services.AddHostedService<MetricsPollingService>();
        return services;
    }
}
