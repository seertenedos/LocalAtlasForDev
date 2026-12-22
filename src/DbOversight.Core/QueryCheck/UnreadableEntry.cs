using System.Text.RegularExpressions;
using DbOversight.Core.Queries;
using MongoDB.Bson;

namespace DbOversight.Core.QueryCheck;

/// <summary>
/// A profiler entry whose query cannot be read: a command too large for the profiler to keep, or a kind of operation
/// the app has no model for, such as mapReduce. If it scanned, it counts as a scan, because nothing shows it was meant.
/// </summary>
internal sealed partial record UnreadableEntry(ProfiledOperation Operation, string Query, string Note, bool Scanned)
{
    private const int MaxText = 120;
    private static readonly string[] ReadableCommands = ["find", "aggregate", "count", "distinct", "findAndModify"];

    /// <summary>Null when the entry can be read normally, or is no query.</summary>
    public static UnreadableEntry? From(BsonDocument entry)
    {
        var ns = Text(entry, "ns");
        var dot = ns.IndexOf('.');
        if (dot <= 0 || ns[(dot + 1)..].StartsWith("system.", StringComparison.Ordinal)) return null;

        var op = Text(entry, "op");
        var command = (entry.GetValue(op == "getmore" ? "originatingCommand" : "command", BsonNull.Value) as BsonDocument) ?? [];
        var cut = Text(command, "$truncated");
        var planScanned = Text(entry, "planSummary").Contains("COLLSCAN", StringComparison.Ordinal);
        var docs = Number(entry, "docsExamined");
        var keys = Number(entry, "keysExamined");

        if (cut.Length == 0)
        {
            var known = op is "update" or "remove" or "bulkWrite" || ReadableCommands.Any(command.Contains);
            if (known || !planScanned) return null;
        }
        else if (!planScanned && docs == 0 && op == "insert")
        {
            return null; // a large insert is no query
        }

        // An aggregation that read more documents than index keys scanned a joined collection (see CollectionScanRule).
        var isAggregate = Aggregate().IsMatch(cut);
        var joinScanned = isAggregate && docs > keys && !cut.Contains("$search", StringComparison.Ordinal) && !cut.Contains("$vectorSearch", StringComparison.Ordinal);
        var changeStream = cut.Contains("$changeStream", StringComparison.Ordinal);

        var text = cut.Length > 0 ? cut : command.ToString();
        return new UnreadableEntry(
            new ProfiledOperation
            {
                Database = ns[..dot],
                Collection = ns[(dot + 1)..],
                Kind = QueryKind.Find, // not shown
                DocsExamined = docs,
                KeysExamined = keys,
                Returned = Number(entry, "nreturned") + Number(entry, "nMatched") + Number(entry, "ndeleted"),
                AppName = Text(entry, "appName") is { Length: > 0 } app ? app : null,
                CommandJson = text,
            },
            $"{op} {(text.Length > MaxText ? text[..MaxText] + "..." : text)}",
            cut.Length > 0
                ? "The command was too large for the profiler to keep, so its filter is not known."
                : "This check cannot read this kind of operation, so it cannot tell whether an index would help.",
            (planScanned || joinScanned) && !changeStream);
    }

    private static string Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString ? value.AsString : "";

    private static long Number(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsNumeric ? value.ToInt64() : 0;

    [GeneratedRegex(@"^\{\s*aggregate:")]
    private static partial Regex Aggregate();
}
