using DbOversight.Core.Indexes;

namespace DbOversight.Core.Tests.Indexes;

/// <summary>Short ways to write indexes in tests. Keys("a", "-b") means { a: 1, b: -1 }.</summary>
internal static class Ix
{
    public static IReadOnlyList<IndexKey> Keys(params string[] fields) =>
        fields.Select(f => f.StartsWith('-') ? new IndexKey(f[1..], "-1") : new IndexKey(f, "1")).ToList();

    public static IndexInfo Index(string name, params string[] fields) => new() { Name = name, Keys = Keys(fields) };

    public static IndexInfo Id => new() { Name = "_id_", Keys = Keys("_id") };

    public static string Text(IEnumerable<IndexKey> keys) => string.Join(", ", keys.Select(k => $"{k.Field}:{k.Kind}"));
}
