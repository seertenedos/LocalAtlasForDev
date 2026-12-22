namespace DbOversight.Core.Setup;

/// <summary>Version rules from the Community Search compatibility page: Search needs MongoDB Server 8.3 or later.</summary>
public static class Compatibility
{
    private static readonly Version MinimumMongod = new(8, 3);

    /// <summary>Null when supported, otherwise a warning to show.</summary>
    public static string? CheckMongod(string version)
    {
        var core = version.Split('-', 2)[0];
        if (!Version.TryParse(core, out var parsed))
        {
            return $"DB Oversight could not read the mongod version \"{version}\", so it cannot check Search compatibility.";
        }
        return parsed < MinimumMongod
            ? $"mongod {version} is older than 8.3, the first server version MongoDB Search supports. Search indexes will not work."
            : null;
    }
}
