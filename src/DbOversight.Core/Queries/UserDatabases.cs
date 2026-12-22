namespace DbOversight.Core.Queries;

public static class UserDatabases
{
    /// <summary>
    /// admin, local and config belong to the server, and names that start with "__" are internal
    /// (mongot keeps __mdb_internal_search). The app reports on the rest.
    /// </summary>
    public static bool IsSystem(string database) =>
        database is "admin" or "local" or "config" || database.StartsWith("__", StringComparison.Ordinal);
}
