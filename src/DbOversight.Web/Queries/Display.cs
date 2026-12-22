using System.Globalization;
using DbOversight.Core.Indexes;

namespace DbOversight.Web.Queries;

/// <summary>Text formatting shared by the Slow queries and Index advice pages.</summary>
public static class Display
{
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    public static string Runs(long value) => value == 1 ? "1 run" : $"{Number(value)} runs";

    public static string Ratio(double value) => value.ToString(value >= 100 ? "N0" : "0.#", CultureInfo.InvariantCulture);

    public static string Millis(double value) => value.ToString(value >= 10 ? "N0" : "0.##", CultureInfo.InvariantCulture);

    public static string Keys(IEnumerable<IndexKey> keys) => "{ " + string.Join(", ", keys.Select(k => $"{k.Field}: {k.Kind}")) + " }";

    public static string Duration(TimeSpan value) =>
        value.TotalDays >= 2 ? $"{(int)value.TotalDays} days"
        : value.TotalHours >= 2 ? $"{(int)value.TotalHours} hours"
        : (int)value.TotalMinutes <= 1 ? "1 minute"
        : $"{(int)value.TotalMinutes} minutes";
}
