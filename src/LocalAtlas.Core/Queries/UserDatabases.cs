namespace LocalAtlas.Core.Queries;

public static class UserDatabases
{
    /// <summary>admin, local and config belong to the server. The app reports on the rest.</summary>
    public static bool IsSystem(string database) => database is "admin" or "local" or "config";
}
