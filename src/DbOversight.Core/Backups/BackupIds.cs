using System.Globalization;
using System.Text.RegularExpressions;

namespace DbOversight.Core.Backups;

/// <summary>
/// Backup ids are the UTC creation time, yyyyMMdd-HHmmss, with -2, -3 for more in the same second.
/// They name folders, so only ids of exactly this shape are ever accepted from a request.
/// </summary>
public static partial class BackupIds
{
    private const string TimeFormat = "yyyyMMdd-HHmmss";

    public static string Next(DateTimeOffset now, IEnumerable<string> existing)
    {
        var taken = existing.ToHashSet(StringComparer.Ordinal);
        var id = now.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);
        if (!taken.Contains(id))
        {
            return id;
        }
        for (var n = 2; ; n++)
        {
            var candidate = $"{id}-{n}";
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    public static bool IsValid(string? id) => id is not null && Shape().IsMatch(id);

    public static DateTimeOffset? TryParseTime(string id) =>
        IsValid(id) && DateTime.TryParseExact(id[..TimeFormat.Length], TimeFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)
            ? new DateTimeOffset(t, TimeSpan.Zero)
            : null;

    [GeneratedRegex(@"^\d{8}-\d{6}(-\d{1,4})?$")]
    private static partial Regex Shape();
}
