namespace DbOversight.Core.Queries;

public static class DbOversightApp
{
    /// <summary>The application name the app's own MongoDB connection uses, so its queries can be left out of reports.</summary>
    public const string Name = "DbOversight";

    /// <summary>The name used up to version 0.1. The profiler can still hold entries from before an upgrade.</summary>
    private const string FormerName = "LocalAtlas";

    /// <summary>
    /// Application names of the stack's own helpers: mongot keeping search indexes in step ("mongot steady state
    /// sync") and the tools behind the Backups page. Their queries are real but nobody's code to fix.
    /// </summary>
    private static readonly string[] HelperNames = ["mongot", "mongodump", "mongorestore"];

    /// <summary>Whether a query came from this app itself.</summary>
    public static bool IsOwn(string? appName) => appName is Name or FormerName;

    public static bool IsStackHelper(string? appName) =>
        appName is not null && HelperNames.Any(n =>
            appName.Equals(n, StringComparison.Ordinal) || appName.StartsWith(n + " ", StringComparison.Ordinal));
}
