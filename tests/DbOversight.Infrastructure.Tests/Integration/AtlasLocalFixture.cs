using System.Runtime.CompilerServices;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DbOversight.Infrastructure.Mongo;
using MongoDB.Driver;

namespace DbOversight.Infrastructure.Tests.Integration;

/// <summary>
/// Runs only where DB_OVERSIGHT_INTEGRATION=1 (the CI integration job), because it needs Docker and pulls
/// the same atlas-local image compose pins.
/// </summary>
public sealed class IntegrationFactAttribute : FactAttribute
{
    public IntegrationFactAttribute([CallerFilePath] string? file = null, [CallerLineNumber] int line = -1)
        : base(file, line)
    {
        if (Environment.GetEnvironmentVariable("DB_OVERSIGHT_INTEGRATION") != "1")
        {
            Skip = "Set DB_OVERSIGHT_INTEGRATION=1 with Docker running to run integration tests.";
        }
    }
}

/// <summary>One atlas-local container shared by every integration test.</summary>
public sealed class AtlasLocalFixture : IAsyncLifetime
{
    public const string User = "admin";
    public const string Password = "itpassword";
    public static readonly string Image = $"mongodb/mongodb-atlas-local:{Environment.GetEnvironmentVariable("MONGODB_VERSION") ?? "9.0.9"}";

    private IContainer? _container;

    public MongoOptions Options { get; private set; } = new();
    public IMongoClient Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("DB_OVERSIGHT_INTEGRATION") != "1")
        {
            return;
        }
        _container = new ContainerBuilder(Image)
            .WithEnvironment("MONGODB_INITDB_ROOT_USERNAME", User)
            .WithEnvironment("MONGODB_INITDB_ROOT_PASSWORD", Password)
            .WithEnvironment("JDK_JAVA_OPTIONS", "-Xms256m -Xmx256m")
            .WithPortBinding(27017, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted(
                "mongosh", "--quiet", "-u", User, "-p", Password, "--authenticationDatabase", "admin",
                // Writable primary and mongotUser both exist only once the image's init script has finished.
                "--eval", "const h = db.adminCommand('hello'); if (!h.isWritablePrimary || db.getSiblingDB('admin').getUser('mongotUser') === null) quit(1)"))
            .Build();
        await _container.StartAsync();
        Options = new MongoOptions
        {
            Host = _container.Hostname,
            Port = _container.GetMappedPublicPort(27017),
            User = User,
            Password = Password,
        };
        Client = new MongoClient(Options.ToClientSettings());
    }

    /// <summary>A client that is not the app: its operations must show up in the profiler.</summary>
    public IMongoClient OtherClient() =>
        new MongoClient(new MongoOptions { Host = Options.Host, Port = Options.Port, User = User, Password = Password, ApplicationName = "SomeDevApp" }.ToClientSettings());

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class AtlasLocalCollection : ICollectionFixture<AtlasLocalFixture>
{
    public const string Name = "atlas-local";
}
