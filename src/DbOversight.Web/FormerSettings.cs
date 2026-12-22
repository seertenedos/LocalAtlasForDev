namespace DbOversight.Web;

/// <summary>
/// Up to version 0.1 the app was called LocalAtlas and read its settings from the "LocalAtlas" section
/// (LocalAtlas__* environment variables). Compose files written for it must keep working.
/// </summary>
public static class FormerSettings
{
    private const string FormerPrefix = "LocalAtlas:";
    private const string Prefix = "DbOversight:";

    /// <summary>
    /// Copies settings given under the former name to the current one and returns their former names, never their
    /// values. They win over the current name, because the image sets some of those itself and nobody sets a
    /// former name by accident.
    /// </summary>
    public static IReadOnlyList<string> AddFormerSettings(this IConfigurationManager configuration)
    {
        var former = configuration.AsEnumerable()
            .Where(s => s.Value is not null && s.Key.StartsWith(FormerPrefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
        configuration.AddInMemoryCollection(
            former.Select(s => KeyValuePair.Create(Prefix + s.Key[FormerPrefix.Length..], s.Value)));
        return former.Select(s => s.Key.Replace(":", "__")).Order(StringComparer.Ordinal).ToList();
    }
}
