using System.Runtime.CompilerServices;

namespace DbOversight.Infrastructure.Tests.Search;

/// <summary>
/// Runs only when DB_OVERSIGHT_IT_MONGO holds a connection string to a running stack (the compose job in CI).
/// Elsewhere the test shows as skipped, not passed.
/// </summary>
public sealed class IntegrationFactAttribute : FactAttribute
{
    public const string Variable = "DB_OVERSIGHT_IT_MONGO";

    public static string? ConnectionString => Environment.GetEnvironmentVariable(Variable);

    public IntegrationFactAttribute([CallerFilePath] string? file = null, [CallerLineNumber] int line = -1)
        : base(file, line)
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            Skip = $"Set {Variable} to a running DB Oversight stack to run this test.";
        }
    }
}
