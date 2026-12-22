namespace DbOversight.Core.Backups;

/// <summary>
/// Command lines for the MongoDB database tools. Connection details are not here: the runner passes them in a
/// config file so the password never appears in a process list.
/// </summary>
public static class MongoToolArguments
{
    /// <summary>Never restored, even if a dump somehow holds them: server databases and internal ones such as mongot's.</summary>
    public static readonly IReadOnlyList<string> ProtectedNamespaces = ["admin.*", "config.*", "local.*", "__*.*"];

    /// <summary>
    /// One database per run, as gzipped files. mongodump has no namespace exclusion for a whole-server dump, so
    /// the service runs it once per user database into the same folder.
    /// </summary>
    public static IReadOnlyList<string> Dump(string database, string outputDirectory) =>
        [$"--db={database}", $"--out={outputDirectory}", "--gzip"];

    /// <summary>
    /// --drop replaces each collection in the dump rather than merging documents into it. --nsInclude limits the
    /// restore to the databases the manifest names, so the dump folder cannot restore more than was checked.
    /// A dry run reads the dump and connects without writing, to prove the restore can run before anything is dropped.
    /// </summary>
    public static IReadOnlyList<string> Restore(string dumpDirectory, IReadOnlyList<string> databases, bool dryRun = false) =>
    [
        $"--dir={dumpDirectory}", "--gzip", "--drop",
        .. databases.Select(db => $"--nsInclude={db}.*"),
        .. ProtectedNamespaces.Select(ns => $"--nsExclude={ns}"),
        .. dryRun ? ["--dryRun"] : Array.Empty<string>(),
    ];
}
