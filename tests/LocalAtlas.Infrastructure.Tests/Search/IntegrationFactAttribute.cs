namespace LocalAtlas.Infrastructure.Tests.Search;

/// <summary>
/// Runs only when LOCALATLAS_IT_MONGO holds a connection string to a running stack (the compose job in CI).
/// Elsewhere the test shows as skipped, not passed.
/// </summary>
public sealed class IntegrationFactAttribute : FactAttribute
{
    public const string Variable = "LOCALATLAS_IT_MONGO";

    public static string? ConnectionString => Environment.GetEnvironmentVariable(Variable);

    public IntegrationFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            Skip = $"Set {Variable} to a running LocalAtlas stack to run this test.";
        }
    }
}
