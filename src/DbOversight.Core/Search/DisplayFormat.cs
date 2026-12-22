using System.Globalization;
using DbOversight.Core.Models;

namespace DbOversight.Core.Search;

/// <summary>How numbers and statuses read on the page. Kept here so the wording is unit tested.</summary>
public static class DisplayFormat
{
    private const string Missing = "–";
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public static string Bytes(double? bytes)
    {
        if (bytes is not { } b)
        {
            return Missing;
        }
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var unit = 0;
        while (b >= 1024 && unit < units.Length - 1)
        {
            b /= 1024;
            unit++;
        }
        return unit == 0 ? $"{b.ToString("0", Culture)} B" : $"{b.ToString("0.0", Culture)} {units[unit]}";
    }

    public static string Count(double? value) => value is { } v ? v.ToString("#,0", Culture) : Missing;

    public static string Lag(double? ms) => ms switch
    {
        null => Missing,
        < 1000 => $"{ms.Value.ToString("0", Culture)} ms",
        < 60_000 => $"{(ms.Value / 1000).ToString("0.0", Culture)} s",
        _ => $"{(ms.Value / 60_000).ToString("0.0", Culture)} min",
    };

    /// <summary>CSS tone for the status badge.</summary>
    public static string StatusTone(SearchIndexStatus status) => status switch
    {
        SearchIndexStatus.Ready => "ok",
        SearchIndexStatus.Pending or SearchIndexStatus.Building or SearchIndexStatus.Deleting => "busy",
        SearchIndexStatus.Failed or SearchIndexStatus.DoesNotExist => "bad",
        _ => "warn",
    };

    public static string StatusLabel(SearchIndexStatus status) => status switch
    {
        SearchIndexStatus.DoesNotExist => "DOES NOT EXIST",
        _ => status.ToString().ToUpperInvariant(),
    };

    public static string TypeLabel(SearchIndexType type) => type == SearchIndexType.VectorSearch ? "Vector search" : "Search";
}
