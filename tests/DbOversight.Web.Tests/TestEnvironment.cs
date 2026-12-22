using System.Runtime.CompilerServices;

namespace DbOversight.Web.Tests;

internal static class TestEnvironment
{
    // Keeps the setup runner from dialling a real mongod in every WebApplicationFactory test.
    [ModuleInitializer]
    internal static void DisableBackgroundSetup() =>
        Environment.SetEnvironmentVariable("DbOversight__Setup__RunInBackground", "false");
}
