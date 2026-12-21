using System.Globalization;
using LocalAtlas.Core.Indexes;

namespace LocalAtlas.Web.Queries;

/// <summary>Text formatting shared by the Slow queries and Index advice pages.</summary>
public static class Display
{
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    public static string Runs(long value) => value == 1 ? "1 run" : $"{Number(value)} runs";

    public static string Ratio(double value) => value.ToString(value >= 100 ? "N0" : "0.#", CultureInfo.InvariantCulture);

    public static string Millis(double value) => value.ToString(value >= 10 ? "N0" : "0.##", CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    public static string Keys(IEnumerable<IndexKey> keys) => "{ " + string.Join(", ", keys.Select(k => $"{k.Field}: {k.Kind}")) + " }";

    public static string Duration(TimeSpan value) =>
        value.TotalDays >= 2 ? $"{(int)value.TotalDays} days"
        : value.TotalHours >= 2 ? $"{(int)value.TotalHours} hours"
        : $"{Math.Max(1, (int)value.TotalMinutes)} minutes";
}
