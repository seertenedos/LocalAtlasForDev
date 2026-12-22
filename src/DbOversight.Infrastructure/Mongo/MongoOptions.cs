using MongoDB.Driver;

namespace DbOversight.Infrastructure.Mongo;

/// <summary>
/// How the app reaches mongod. Bound from "DbOversight:Mongo"; compose sets these through
/// DbOversight__Mongo__* environment variables.
/// </summary>
public sealed class MongoOptions
{
    public const string SectionName = "DbOversight:Mongo";

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 27017;
    public string? User { get; set; }
    public string? Password { get; set; }
    public string AuthDatabase { get; set; } = "admin";

    /// <summary>Sent as appName so the app can skip its own operations in the profiler.</summary>
    public string ApplicationName { get; set; } = "DbOversight";

    /// <summary>directConnection=true: the replica set advertises a hostname only valid inside the container.</summary>
    public MongoClientSettings ToClientSettings()
    {
        var settings = new MongoClientSettings
        {
            Server = new MongoServerAddress(Host, Port),
            DirectConnection = true,
            ApplicationName = ApplicationName,
            ServerSelectionTimeout = TimeSpan.FromSeconds(5),
            ConnectTimeout = TimeSpan.FromSeconds(5),
        };
        if (!string.IsNullOrEmpty(User))
        {
            settings.Credential = MongoCredential.CreateCredential(AuthDatabase, User, Password ?? string.Empty);
        }
        return settings;
    }

    public override string ToString() => $"{User ?? "(no user)"}@{Host}:{Port}/{AuthDatabase}";
}
