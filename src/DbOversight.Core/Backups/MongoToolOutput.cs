using System.Globalization;
using System.Text.RegularExpressions;

namespace DbOversight.Core.Backups;

/// <summary>Reads the lines mongodump and mongorestore print (format of database tools 100.x).</summary>
public static partial class MongoToolOutput
{
    public static DumpedCollection? ParseDumped(string line)
    {
        var m = Dumped().Match(line);
        if (!m.Success)
        {
            return null;
        }
        var ns = m.Groups["ns"].Value;
        var dot = ns.IndexOf('.');
        return dot <= 0
            ? null
            : new DumpedCollection(ns[..dot], ns[(dot + 1)..], long.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture));
    }

    public static RestoreSummary? ParseRestoreSummary(IEnumerable<string> lines)
    {
        foreach (var line in lines.Reverse())
        {
            var m = Restored().Match(line);
            if (m.Success)
            {
                return new RestoreSummary(
                    long.Parse(m.Groups["ok"].Value, CultureInfo.InvariantCulture),
                    long.Parse(m.Groups["failed"].Value, CultureInfo.InvariantCulture));
            }
        }
        return null;
    }

    /// <summary>The line without the tool's own timestamp, which the page does not need.</summary>
    public static string ForDisplay(string line) => Timestamp().Replace(line, "");

    [GeneratedRegex(@"done dumping `(?<ns>[^`]+)` \((?<n>\d+) documents?\)")]
    private static partial Regex Dumped();

    [GeneratedRegex(@"(?<ok>\d+) document\(s\) restored successfully\. (?<failed>\d+) document\(s\) failed to restore\.")]
    private static partial Regex Restored();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T[0-9:.]+[+-]\d{4}\t")]
    private static partial Regex Timestamp();
}
