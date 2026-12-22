using DbOversight.Core.Ports;
using DbOversight.Core.Search;
using DbOversight.Infrastructure.Search;
using DbOversight.Infrastructure;
using DbOversight.Infrastructure.Mongo;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace DbOversight.Infrastructure.Tests;

public class ServiceRegistrationTests
{
    [Fact]
    public void Registered_ports_resolve()
    {
        var sp = new ServiceCollection().AddDbOversightInfrastructure().BuildServiceProvider(validateScopes: true);
        Assert.NotNull(sp.GetRequiredService<IMongotClient>());
        Assert.NotNull(sp.GetRequiredService<IMetricHistory>());
        Assert.NotNull(sp.GetRequiredService<IMongoAdmin>());
        Assert.NotNull(sp.GetRequiredService<ISearchProbe>());
        Assert.NotNull(sp.GetRequiredService<DbOversight.Core.Setup.SetupSequence>());
        Assert.Same(sp.GetRequiredService<DbOversight.Core.Setup.SetupState>(), sp.GetRequiredService<DbOversight.Core.Setup.SetupState>());
    }

    [Fact]
    public void Mongo_client_uses_the_given_options()
    {
        var sp = new ServiceCollection()
            .AddDbOversightInfrastructure(mongo: new MongoOptions { Host = "db", Port = 27999 })
            .BuildServiceProvider(validateScopes: true);
        var client = sp.GetRequiredService<IMongoClient>();
        Assert.Equal("db", client.Settings.Server.Host);
        Assert.Equal(27999, client.Settings.Server.Port);
        Assert.Same(client, sp.GetRequiredService<IMongoClient>());
    }

    [Fact]
    public void Search_index_services_resolve_to_the_mongo_adapters()
    {
        var sp = new ServiceCollection().AddDbOversightInfrastructure().BuildServiceProvider(validateScopes: true);
        Assert.IsType<MongoSearchIndexCatalog>(sp.GetRequiredService<ISearchIndexCatalog>());
        Assert.IsType<MongoDiskUsageProbe>(sp.GetRequiredService<IDiskSpaceProbe>());
        Assert.NotNull(sp.GetRequiredService<SearchIndexManager>());
    }

    [Fact]
    public void Backup_services_resolve_to_the_file_system_and_tool_adapters()
    {
        var sp = new ServiceCollection()
            .AddDbOversightInfrastructure(backups: new DbOversight.Infrastructure.Backups.BackupOptions { Directory = "/x" })
            .BuildServiceProvider(validateScopes: true);
        Assert.IsType<DbOversight.Infrastructure.Backups.FileSystemBackupStore>(sp.GetRequiredService<IBackupStore>());
        Assert.IsType<DbOversight.Infrastructure.Backups.MongoToolRunner>(sp.GetRequiredService<IMongoTools>());
        Assert.Same(sp.GetRequiredService<DbOversight.Core.Backups.BackupService>(), sp.GetRequiredService<DbOversight.Core.Backups.BackupService>());
        Assert.Equal(["db_oversight_setup"], sp.GetRequiredService<DbOversight.Core.Backups.BackupServiceOptions>().ExcludedDatabases);
    }

    [Fact]
    public void Resource_usage_services_resolve()
    {
        var sp = new ServiceCollection().AddDbOversightInfrastructure().BuildServiceProvider(validateScopes: true);
        Assert.Same(sp.GetRequiredService<DbOversight.Core.Resources.ResourceUsageMonitor>(),
            sp.GetRequiredService<DbOversight.Core.Resources.ResourceUsageMonitor>());
        Assert.Equal(TimeSpan.FromSeconds(30), sp.GetRequiredService<DbOversight.Core.Resources.ResourceUsageOptions>().PollInterval);
    }
}
