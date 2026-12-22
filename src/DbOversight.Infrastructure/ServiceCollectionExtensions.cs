using DbOversight.Core.Backups;
using DbOversight.Core.Health;
using DbOversight.Core.Metrics;
using DbOversight.Core.Ports;
using DbOversight.Core.Resources;
using DbOversight.Core.Setup;
using DbOversight.Core.Search;
using DbOversight.Infrastructure.Backups;
using DbOversight.Infrastructure.Metrics;
using DbOversight.Infrastructure.Mongo;
using DbOversight.Infrastructure.Mongot;
using DbOversight.Infrastructure.Resources;
using DbOversight.Infrastructure.Search;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;

namespace DbOversight.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers the adapters. Options default to the compose stack's values when not given.</summary>
    public static IServiceCollection AddDbOversightInfrastructure(
        this IServiceCollection services, MongotOptions? mongot = null, MongoOptions? mongo = null,
        MetricsOptions? metrics = null, SetupOptions? setup = null,
        BackupOptions? backups = null, ResourceUsageOptions? resources = null)
    {
        services.AddSingleton(mongot ?? new MongotOptions());
        services.AddHttpClient<IMongotClient, MongotHttpClient>()
            .ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(5));

        services.AddSingleton(mongo ?? new MongoOptions());
        // One client for the app's lifetime, as the driver recommends. Creating it does not connect.
        services.TryAddSingleton<IMongoClient>(sp => new MongoClient(sp.GetRequiredService<MongoOptions>().ToClientSettings()));

        services.AddSingleton<IMongoAdmin, MongoAdmin>();
        services.AddSingleton(setup ?? new SetupOptions());
        services.AddSingleton<ISearchProbe, MongoSearchProbe>();
        services.AddSingleton<SetupSequence>();
        services.AddSingleton<SetupState>();
        services.AddSingleton<ISearchIndexCatalog, MongoSearchIndexCatalog>();
        // dbStats reports the filesystem mongod writes to, which is what mongot's disk limit watches.
        services.AddSingleton<IDiskSpaceProbe, MongoDiskUsageProbe>();
        services.AddSingleton<SearchIndexManager>();
        services.AddSingleton<ISearchQueryRunner, MongoSearchQueryRunner>();
        services.AddSingleton<SearchQueryTester>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IMetricHistory>(sp =>
            new InMemoryMetricHistory(TimeSpan.FromHours(6), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(metrics ?? new MetricsOptions());
        services.AddSingleton<MetricsCollector>();
        services.AddSingleton<DatabaseHealthMonitor>();
        services.AddHostedService<MetricsPollingService>();

        // Memory and disk used by mongod versus mongot, for the Overview and for sizing Atlas.
        services.AddSingleton(resources ?? new ResourceUsageOptions());
        services.AddSingleton<ResourceUsageMonitor>();
        services.AddHostedService<ResourceUsagePollingService>();

        services.AddSingleton(backups ?? new BackupOptions());
        services.AddSingleton<IBackupStore, FileSystemBackupStore>();
        services.AddSingleton<IMongoTools, MongoToolRunner>();
        services.AddSingleton(sp => new BackupServiceOptions
        {
            // The setup check's own scratch database is not user data.
            ExcludedDatabases = [sp.GetRequiredService<SetupOptions>().ProbeDatabase],
            MaxUploadBytes = sp.GetRequiredService<BackupOptions>().MaxUploadMb * 1024 * 1024,
        });
        services.AddSingleton<BackupService>();
        return services;
    }
}
