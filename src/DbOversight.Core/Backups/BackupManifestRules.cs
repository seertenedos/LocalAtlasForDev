namespace DbOversight.Core.Backups;

/// <summary>
/// Checks a manifest read from disk or an upload before it is trusted: backup.json can be hand-edited or come
/// from elsewhere, and restore drops the databases it names.
/// </summary>
public static class BackupManifestRules
{
    /// <summary>The manifest with missing lists made empty and null elements dropped, so the page can always show it.</summary>
    public static BackupManifest Normalize(BackupManifest m) => m with
    {
        Databases = (m.Databases ?? []).OfType<string>().ToList(),
        Collections = (m.Collections ?? []).OfType<DumpedCollection>().ToList(),
        SearchIndexes = (m.SearchIndexes ?? []).OfType<SavedSearchIndex>().ToList(),
        Warnings = (m.Warnings ?? []).OfType<string>().ToList(),
    };

    /// <summary>Why the manifest cannot be used, or null when it can. <paramref name="isRestorable"/> says which databases may be replaced.</summary>
    public static string? Problem(BackupManifest m, Func<string, bool> isRestorable)
    {
        if (m.Databases is null || m.Databases.Any(d => d is null))
        {
            return "backup.json has no valid list of databases.";
        }
        if (m.CreatedAt == default)
        {
            return "backup.json has no creation time.";
        }
        var bad = m.Databases.Where(d => !BackupZipLayout.IsDatabaseName(d) || !isRestorable(d)).ToList();
        if (bad.Count > 0)
        {
            return $"The backup lists {string.Join(", ", bad)}, which this app never restores.";
        }
        if (m.SearchIndexes is null || m.SearchIndexes.Any(i => i is null || string.IsNullOrEmpty(i.Name) || string.IsNullOrEmpty(i.Collection)
                || string.IsNullOrEmpty(i.DefinitionJson) || string.IsNullOrEmpty(i.Database)))
        {
            return "backup.json has an incomplete search index entry.";
        }
        var outside = m.SearchIndexes.Where(i => !m.Databases.Contains(i.Database)).Select(i => i.Key).ToList();
        if (outside.Count > 0)
        {
            return $"backup.json has search indexes outside its databases ({string.Join(", ", outside)}).";
        }
        return null;
    }
}
