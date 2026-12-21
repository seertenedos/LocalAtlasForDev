namespace LocalAtlas.Core.Queries;

public static class LocalAtlasApp
{
    /// <summary>The application name the app's own MongoDB connection uses, so its queries can be left out of reports.</summary>
    public const string Name = "LocalAtlas";

    /// <summary>
    /// Application names of the stack's own helpers: mongot keeping search indexes in step ("mongot steady state
    /// sync") and the tools behind the Backups page. Their queries are real but nobody's code to fix.
    /// </summary>
    private static readonly string[] HelperNames = ["mongot", "mongodump", "mongorestore"];

    public static bool IsStackHelper(string? appName) =>
        appName is not null && HelperNames.Any(n =>
            appName.Equals(n, StringComparison.Ordinal) || appName.StartsWith(n + " ", StringComparison.Ordinal));
}
