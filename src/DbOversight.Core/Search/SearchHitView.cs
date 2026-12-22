using System.Text.RegularExpressions;
using DbOversight.Core.Models;
using MongoDB.Bson;

namespace DbOversight.Core.Search;

public sealed record HighlightPart(string Text, bool IsHit);

/// <summary>A piece of one field with the matched words marked.</summary>
public sealed record HighlightLine(string Path, IReadOnlyList<HighlightPart> Parts);

/// <summary>One line of the score calculation. Depth is how far it is nested.</summary>
public sealed record ScoreLine(int Depth, double Value, string Description);

/// <summary>A hit ready to show: long vectors and texts are cut so one document cannot flood the page.</summary>
public sealed record SearchHitView(
    int Rank, string Id, double? Score, string DocumentJson, IReadOnlyList<HighlightLine> Highlights, IReadOnlyList<ScoreLine> ScoreLines)
{
    private const int MaxArray = 20;
    private const int MaxText = 500;

    public static SearchHitView From(SearchHit hit, int rank)
    {
        ArgumentNullException.ThrowIfNull(hit);
        var lines = new List<ScoreLine>();
        AddScoreLines(hit.ScoreDetails, 0, lines);
        return new SearchHitView(
            rank,
            hit.Document.TryGetValue("_id", out var id) ? IdText(id) : "(no _id)",
            hit.Score,
            JsonText.Format(Shorten(hit.Document)),
            ReadHighlights(hit.Highlights),
            lines);
    }

    public static string IdText(BsonValue id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.IsString ? id.AsString : id.IsObjectId ? id.AsObjectId.ToString() : JsonText.OneLine(id);
    }

    /// <summary>A copy with long arrays, texts and binary values replaced by a note of their size.</summary>
    public static BsonValue Shorten(BsonValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        switch (value.BsonType)
        {
            case BsonType.Document:
                return new BsonDocument(value.AsBsonDocument.Select(e => new BsonElement(e.Name, Shorten(e.Value))));
            case BsonType.Array:
                var array = value.AsBsonArray;
                if (array.Count > MaxArray)
                {
                    return array.All(v => v.IsNumeric)
                        ? $"[{array.Count} numbers]"
                        : new BsonArray(array.Take(MaxArray).Select(Shorten)) { $"… {array.Count - MaxArray} more" };
                }
                return new BsonArray(array.Select(Shorten));
            case BsonType.String when value.AsString.Length > MaxText:
                return $"{value.AsString[..MaxText]}… ({value.AsString.Length} characters)";
            case BsonType.Binary when value.AsBsonBinaryData.Bytes.Length > 64:
                return $"[{value.AsBsonBinaryData.Bytes.Length} bytes]";
            default:
                return value;
        }
    }

    private static List<HighlightLine> ReadHighlights(BsonArray? highlights) =>
        (highlights ?? [])
        .Where(h => h.IsBsonDocument && h.AsBsonDocument.Contains("texts") && h["texts"].IsBsonArray)
        .Select(h => new HighlightLine(
            PathText(h.AsBsonDocument.GetValue("path", "")),
            h["texts"].AsBsonArray.OfType<BsonDocument>()
                .Select(t => new HighlightPart(t.GetValue("value", "").ToString() ?? "", t.GetValue("type", "") == "hit"))
                .ToList()))
        .ToList();

    /// <summary>A path is a name, or { value, multi } for a multi-analyzer field.</summary>
    private static string PathText(BsonValue path) =>
        path.IsBsonDocument ? path.AsBsonDocument.GetValue("value", "").ToString() ?? "" : path.ToString() ?? "";

    private static void AddScoreLines(BsonDocument? node, int depth, List<ScoreLine> lines)
    {
        if (node is null || !node.TryGetValue("value", out var value) || !value.IsNumeric)
        {
            return;
        }
        var description = node.GetValue("description", "").ToString() ?? "";
        lines.Add(new ScoreLine(depth, value.ToDouble(), CleanDescription(description)));
        if (node.TryGetValue("details", out var details) && details.IsBsonArray)
        {
            foreach (var child in details.AsBsonArray.OfType<BsonDocument>())
            {
                AddScoreLines(child, depth + 1, lines);
            }
        }
    }

    /// <summary>Lucene stores "$type:string/title"; the person's field is "title".</summary>
    private static string CleanDescription(string text) =>
        Regex.Replace(text, @"\$type:\w+/", "").TrimEnd(':');
}
