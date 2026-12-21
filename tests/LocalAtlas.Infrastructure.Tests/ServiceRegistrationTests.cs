using LocalAtlas.Core.Ports;
using LocalAtlas.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace LocalAtlas.Infrastructure.Tests;

public class ServiceRegistrationTests
{
    [Fact]
    public void Registered_ports_resolve()
    {
        var sp = new ServiceCollection().AddLocalAtlasInfrastructure().BuildServiceProvider(validateScopes: true);
        Assert.NotNull(sp.GetRequiredService<IMongotClient>());
        Assert.NotNull(sp.GetRequiredService<IMetricHistory>());
    }
}
