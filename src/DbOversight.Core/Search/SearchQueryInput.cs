namespace DbOversight.Core.Search;

public enum SearchMatch { Words, Phrase, Autocomplete }

/// <summary>What the Search tester's form holds. Json, when UseJson is set, replaces the other search fields.</summary>
public sealed class SearchQueryInput
{
    public const int MaxLimit = 50;
    private const int DefaultLimit = 10;

    public string Text { get; set; } = "";
    /// <summary>Comma-separated field paths. Empty means every text field in the index.</summary>
    public string Fields { get; set; } = "";
    public SearchMatch Match { get; set; } = SearchMatch.Words;
    public bool Fuzzy { get; set; }

    public string VectorPath { get; set; } = "";
    /// <summary>The _id of the document to find similar ones to. Empty means any document that has a vector.</summary>
    public string SimilarToId { get; set; } = "";

    public bool UseJson { get; set; }
    public string Json { get; set; } = "";

    public int Limit { get; set; } = DefaultLimit;
    /// <summary>A cleared box arrives as 0, which means the default.</summary>
    public int EffectiveLimit => Limit < 1 ? DefaultLimit : Math.Min(Limit, MaxLimit);
}
