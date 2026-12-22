using System.Globalization;
using System.Text;
using MongoDB.Bson;
using MongoDB.Bson.IO;

namespace DbOversight.Core.Search;

/// <summary>
/// BSON as JSON for reading and editing: indented, simple arrays (such as vectors) on one line, and 0.1 rather
/// than the driver's 0.10000000000000001. It parses back to the same values.
/// </summary>
public static class JsonText
{
    private static readonly JsonWriterSettings Compact = new() { OutputMode = JsonOutputMode.RelaxedExtendedJson };

    public static string Format(BsonValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var text = new StringBuilder();
        Write(value, 0, text);
        return text.ToString();
    }

    /// <summary>For places with room for one line only, such as an _id in a sentence.</summary>
    public static string OneLine(BsonValue value) => value.IsBsonDocument || value.IsBsonArray ? value.ToJson(Compact) : Format(value);

    private static void Write(BsonValue value, int depth, StringBuilder text)
    {
        switch (value)
        {
            case BsonDocument { ElementCount: > 0 } d:
                WriteBlock('{', '}', d.Elements.ToList(), depth, text, e =>
                {
                    text.Append(new BsonString(e.Name).ToJson(Compact)).Append(": ");
                    Write(e.Value, depth + 1, text);
                });
                break;
            case BsonArray a when a.Any(v => v.IsBsonDocument || v.IsBsonArray):
                WriteBlock<BsonValue>('[', ']', a.ToList(), depth, text, v => Write(v, depth + 1, text));
                break;
            case BsonArray a:
                text.Append('[').AppendJoin(", ", a.Select(Scalar)).Append(']');
                break;
            default:
                text.Append(Scalar(value));
                break;
        }
    }

    private static void WriteBlock<T>(char open, char close, IReadOnlyCollection<T> items, int depth, StringBuilder text, Action<T> write)
    {
        text.Append(open);
        var separator = "\n";
        foreach (var item in items)
        {
            text.Append(separator).Append(' ', (depth + 1) * 2);
            write(item);
            separator = ",\n";
        }
        text.Append('\n').Append(' ', depth * 2).Append(close);
    }

    private static string Scalar(BsonValue value)
    {
        if (!value.IsDouble || !double.IsFinite(value.AsDouble))
        {
            return value.ToJson(Compact);
        }
        var number = value.AsDouble.ToString("R", CultureInfo.InvariantCulture);
        return number.AsSpan().ContainsAny('.', 'E') ? number : number + ".0"; // keeps it a double
    }
}
