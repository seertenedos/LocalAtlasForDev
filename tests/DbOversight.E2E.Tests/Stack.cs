using System.Runtime.CompilerServices;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit.Sdk;
using Xunit.v3;

// One stack, shared state (search indexes, profiler): run one test at a time.
[assembly: Parallelization(Mode = ParallelMode.None)]

namespace DbOversight.E2E.Tests;

/// <summary>
/// A test that drives the app in a real browser against an already running compose stack. Runs only where
/// DB_OVERSIGHT_E2E=1, because it writes to that stack. See "Tests" in README.md.
/// </summary>
public sealed class E2EFactAttribute : FactAttribute
{
    public E2EFactAttribute([CallerFilePath] string? file = null, [CallerLineNumber] int line = -1)
        : base(file, line)
    {
        // Fail fast: a page that cannot connect should not hold the run for minutes.
        Timeout = 45_000;
        if (!Stack.Enabled)
        {
            Skip = "Set DB_OVERSIGHT_E2E=1 with the compose stack running to run the browser tests.";
        }
    }
}

/// <summary>Where the running stack is, and direct access to its database for test data.</summary>
public static class Stack
{
    public static bool Enabled => Setting("DB_OVERSIGHT_E2E", "") == "1";

    public static string BaseUrl => Setting("DB_OVERSIGHT_BASE_URL", "http://127.0.0.1:5080");

    /// <summary>The project folder, where screenshots and failure details are written.</summary>
    public static string ProjectFolder { get; } = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));

    private static readonly Lazy<IMongoClient> SharedClient = new(() => Connect("db-oversight-e2e"));

    public static IMongoClient Mongo => SharedClient.Value;

    /// <summary>Connects as the admin user, under the name that the profiler records for each query.</summary>
    public static IMongoClient Connect(string applicationName)
    {
        var user = Uri.EscapeDataString(Setting("DB_OVERSIGHT_ADMIN_USER", "admin"));
        var password = Uri.EscapeDataString(Setting("DB_OVERSIGHT_ADMIN_PASSWORD", "devpassword"));
        var port = Setting("DB_OVERSIGHT_MONGO_PORT", "27017");
        var settings = MongoClientSettings.FromConnectionString(Setting(
            "DB_OVERSIGHT_IT_MONGO", $"mongodb://{user}:{password}@127.0.0.1:{port}/?authSource=admin&directConnection=true"));
        settings.ApplicationName = applicationName;
        return new MongoClient(settings);
    }

    /// <summary>
    /// The app turns profiling on for new databases every 30 seconds, so a database made just after that waits
    /// the full 30. A query run before then is never recorded.
    /// </summary>
    public static Task WaitForProfilingAsync(IMongoDatabase database) => WaitUntilAsync(
        $"profiling is on for {database.DatabaseNamespace.DatabaseName}",
        TimeSpan.FromSeconds(60),
        async () => (await database.RunCommandAsync<BsonDocument>(new BsonDocument("profile", -1)))["was"].ToInt32() == 2);

    /// <summary>Checks once a second until the condition holds.</summary>
    public static async Task WaitUntilAsync(string what, TimeSpan timeout, Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Waited {timeout.TotalSeconds:0} seconds, but not yet true: {what}.");
            }
            await Task.Delay(1000);
        }
    }

    private static string Setting(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;
}

/// <summary>Test data for one test class: a database filled before its first test and dropped after its last.</summary>
public abstract class DatabaseFixture(string name) : IAsyncLifetime
{
    protected IMongoDatabase Database => Stack.Mongo.GetDatabase(name);

    protected abstract Task SeedAsync();

    public async ValueTask InitializeAsync()
    {
        if (Stack.Enabled)
        {
            await Stack.Mongo.DropDatabaseAsync(name); // left over from a run that was stopped
            await SeedAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Stack.Enabled)
        {
            await Stack.Mongo.DropDatabaseAsync(name);
        }
        GC.SuppressFinalize(this);
    }
}
