using System.Text.Json;
using System.Text.Json.Nodes;
using DbOversight.Core.Models;

namespace DbOversight.Core.Backups;

public enum SearchIndexRestoreAction { Create, Update, Replace, Unchanged }

public sealed record SearchIndexRestoreStep(SavedSearchIndex Index, SearchIndexRestoreAction Action);

/// <summary>Decides, for each saved search index, what brings the server back to the saved definition.</summary>
public static class SearchIndexRestorePlanner
{
    public static IReadOnlyList<SearchIndexRestoreStep> Plan(IReadOnlyList<SavedSearchIndex> saved, IReadOnlyList<SearchIndexInfo> current)
    {
        var byKey = current
            .GroupBy(i => $"{i.Database}.{i.Collection}/{i.Name}", StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return saved.Select(s =>
        {
            if (!byKey.TryGetValue(s.Key, out var existing))
            {
                return new SearchIndexRestoreStep(s, SearchIndexRestoreAction.Create);
            }
            // updateSearchIndex cannot change an index's type, so a type change means drop and create.
            var action = existing.Type != s.Type ? SearchIndexRestoreAction.Replace
                : SameDefinition(existing.DefinitionJson, s.DefinitionJson) ? SearchIndexRestoreAction.Unchanged
                : SearchIndexRestoreAction.Update;
            return new SearchIndexRestoreStep(s, action);
        }).ToList();
    }

    /// <summary>Compares as JSON, so key order and spacing do not count.</summary>
    public static bool SameDefinition(string a, string b)
    {
        try
        {
            return JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b));
        }
        catch (JsonException)
        {
            return string.Equals(a, b, StringComparison.Ordinal);
        }
    }
}
