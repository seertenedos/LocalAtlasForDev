using DbOversight.Core.Models;

namespace DbOversight.Core.Search;

/// <summary>A starting definition offered by the editor.</summary>
public sealed record SearchIndexTemplate(string Key, string Title, string Description, SearchIndexType Type, string DefinitionJson);

/// <summary>Starter definitions. Each is checked by the validator in the tests.</summary>
public static class SearchIndexTemplates
{
    public static IReadOnlyList<SearchIndexTemplate> All { get; } =
    [
        new("dynamic", "Search: index every field",
            "Dynamic mapping. Quickest to start with; indexes every supported field, so the index is larger.",
            SearchIndexType.Search,
            """
            {
              "mappings": {
                "dynamic": true
              }
            }
            """),
        new("static", "Search: chosen fields with autocomplete",
            "Static mapping. Only the listed fields are indexed. Edit the field names to match your documents.",
            SearchIndexType.Search,
            """
            {
              "analyzer": "lucene.standard",
              "mappings": {
                "dynamic": false,
                "fields": {
                  "title": [
                    { "type": "string" },
                    { "type": "autocomplete", "tokenization": "edgeGram", "minGrams": 2, "maxGrams": 15 }
                  ],
                  "description": { "type": "string" },
                  "category": { "type": "token" },
                  "price": { "type": "number" },
                  "createdAt": { "type": "date" }
                }
              }
            }
            """),
        new("vector", "Vector search: embeddings with a filter",
            "One vector field plus a filter field. Set numDimensions to your embedding model's size.",
            SearchIndexType.VectorSearch,
            """
            {
              "fields": [
                { "type": "vector", "path": "embedding", "numDimensions": 1536, "similarity": "cosine" },
                { "type": "filter", "path": "category" }
              ]
            }
            """),
    ];
}
