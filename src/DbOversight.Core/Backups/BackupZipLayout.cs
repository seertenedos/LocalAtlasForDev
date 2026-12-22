using System.Text.RegularExpressions;

namespace DbOversight.Core.Backups;

/// <summary>An uploaded backup zip that cannot be accepted. The message says why, for the page.</summary>
public sealed class BackupImportException(string message) : Exception(message);

/// <summary>
/// Caps on an uploaded zip: its own size, the total it unpacks to (against zip bombs, counted while
/// extracting rather than trusting the sizes the zip declares) and its number of entries.
/// </summary>
public sealed record BackupImportLimits(long MaxZipBytes, long MaxExtractedBytes, int MaxEntries);

/// <summary>
/// Which entries an uploaded backup zip may hold, and where each goes. Only the layout the app writes is
/// accepted: backup.json and dump/&lt;database&gt;/&lt;file&gt;.gz, either at the top of the zip or under one folder
/// (the download's layout). Anything else, including any path that could leave the backup folder, is refused.
/// </summary>
public static partial class BackupZipLayout
{
    public const string ManifestName = "backup.json";

    /// <summary>The folder every entry sits under ("" for none), found from where backup.json is.</summary>
    public static string FindTopFolder(IEnumerable<string> entryNames)
    {
        var manifests = entryNames.Select(Normalize)
            .Where(n => n == ManifestName || (n.EndsWith("/" + ManifestName, StringComparison.Ordinal) && n.Count(c => c == '/') == 1))
            .ToList();
        return manifests.Count switch
        {
            1 => manifests[0] == ManifestName ? "" : manifests[0][..manifests[0].IndexOf('/')],
            0 => throw new BackupImportException($"The zip has no {ManifestName}, so it is not a DB Oversight backup."),
            _ => throw new BackupImportException($"The zip holds more than one {ManifestName}. Upload one backup at a time."),
        };
    }

    /// <summary>
    /// The entry's path inside the backup folder, always with forward slashes, or null for a folder entry.
    /// Throws <see cref="BackupImportException"/> for anything outside the layout.
    /// </summary>
    public static string? Map(string entryName, string topFolder)
    {
        var name = Normalize(entryName);
        if (topFolder.Length > 0)
        {
            if (name == topFolder + "/")
            {
                return null;
            }
            if (!name.StartsWith(topFolder + "/", StringComparison.Ordinal))
            {
                throw Refused(entryName);
            }
            name = name[(topFolder.Length + 1)..];
        }
        if (name is ManifestName)
        {
            return name;
        }
        var parts = name.Split('/');
        if (parts.Any(p => p is "." or ".."))
        {
            throw Refused(entryName);
        }
        switch (parts)
        {
            case ["dump", ""]:
                return null;
            case ["dump", var db, ""] when IsDatabaseName(db):
                return null;
            case ["dump", var db, var file] when IsDatabaseName(db) && IsDumpFile(file):
                return name;
            default:
                throw Refused(entryName);
        }
    }

    /// <summary>MongoDB's rules for database names, minus anything a file system could read as a path.</summary>
    public static bool IsDatabaseName(string name) => name.Length is > 0 and <= 64 && DatabaseName().IsMatch(name);

    private static bool IsDumpFile(string name) =>
        name.Length is > 3 and <= 255 && name.EndsWith(".gz", StringComparison.Ordinal) && DumpFile().IsMatch(name) && !name.StartsWith('.');

    private static string Normalize(string entryName) => entryName.Replace('\\', '/');

    private static BackupImportException Refused(string entryName) =>
        new($"The zip contains \"{entryName}\", which is not part of a DB Oversight backup. Nothing was imported.");

    [GeneratedRegex(@"^[^/\\. ""$*<>:|?\x00-\x1f]+$")]
    private static partial Regex DatabaseName();

    [GeneratedRegex(@"^[^/\\:*?""<>|\x00-\x1f]+$")]
    private static partial Regex DumpFile();
}
