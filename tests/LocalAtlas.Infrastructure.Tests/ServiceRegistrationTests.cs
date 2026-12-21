using LocalAtlas.Core.Ports;
using LocalAtlas.Core.Search;
using LocalAtlas.Infrastructure.Search;
using LocalAtlas.Infrastructure;
using LocalAtlas.Infrastructure.Mongo;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace LocalAtlas.Infrastructure.Tests;

public class ServiceRegistrationTests
{
    [Fact]
    public void Registered_ports_resolve()
    {
        var sp = new ServiceCollection().AddLocalAtlasInfrastructure().BuildServiceProvider(validateScopes: true);
        Assert.NotNull(sp.GetRequiredService<IMongotClient>());
        Assert.NotNull(sp.GetRequiredService<IMetricHistory>());
        Assert.NotNull(sp.GetRequiredService<IMongoAdmin>());
        Assert.NotNull(sp.GetRequiredService<ISearchProbe>());
        Assert.NotNull(sp.GetRequiredService<LocalAtlas.Core.Setup.SetupSequence>());
        Assert.Same(sp.GetRequiredService<LocalAtlas.Core.Setup.SetupState>(), sp.GetRequiredService<LocalAtlas.Core.Setup.SetupState>());
    }

    [Fact]
    public void Mongo_client_uses_the_given_options()
    {
        var sp = new ServiceCollection()
            .AddLocalAtlasInfrastructure(mongo: new MongoOptions { Host = "db", Port = 27999 })
            .BuildServiceProvider(validateScopes: true);
        var client = sp.GetRequiredService<IMongoClient>();
        Assert.Equal("db", client.Settings.Server.Host);
        Assert.Equal(27999, client.Settings.Server.Port);
        Assert.Same(client, sp.GetRequiredService<IMongoClient>());
    }

    [Fact]
    public void Search_index_services_resolve_to_the_mongo_adapters()
    {
        var sp = new ServiceCollection().AddLocalAtlasInfrastructure().BuildServiceProvider(validateScopes: true);
        Assert.IsType<MongoSearchIndexCatalog>(sp.GetRequiredService<ISearchIndexCatalog>());
        Assert.IsType<MongoDiskUsageProbe>(sp.GetRequiredService<IDiskSpaceProbe>());
        Assert.NotNull(sp.GetRequiredService<SearchIndexManager>());
    }
}
