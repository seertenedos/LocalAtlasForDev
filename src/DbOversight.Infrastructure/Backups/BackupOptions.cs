namespace DbOversight.Infrastructure.Backups;

/// <summary>Where backups are kept and where the database tools are. Bound from "DbOversight:Backups".</summary>
public sealed class BackupOptions
{
    public const string SectionName = "DbOversight:Backups";

    /// <summary>Folder holding one subfolder per backup. Compose mounts the backups volume at /backups.</summary>
    public string Directory { get; set; } = "backups";

    /// <summary>Folder with mongodump and mongorestore. Null means find them on PATH. The app image sets it.</summary>
    public string? ToolsDirectory { get; set; }

    /// <summary>Largest backup zip accepted for upload, in MB.</summary>
    public long MaxUploadMb { get; set; } = 4096;

    /// <summary>
    /// Extra shared libraries the tools need (libgssapi_krb5 and friends, absent from the chiseled image). Set as
    /// LD_LIBRARY_PATH for the tool processes only, never for the app itself.
    /// </summary>
    public string? ToolsLibraryDirectory { get; set; }
}
