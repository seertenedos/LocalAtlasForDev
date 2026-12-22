using Microsoft.Playwright;
using Microsoft.Playwright.Xunit.v3;

namespace DbOversight.E2E.Tests;

/// <summary>
/// Gives each test a fresh browser page on the app. A failed test leaves a screenshot in test-results, and with
/// DB_OVERSIGHT_TRACE=1 also a trace to step through at https://trace.playwright.dev.
/// </summary>
public abstract class AppPageTest : PageTest
{
    // Downloads the browser that this Playwright version needs. Does nothing when it is already there.
    private static readonly Lazy<int> BrowserInstall = new(() => Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]));

    private static bool Tracing => Environment.GetEnvironmentVariable("DB_OVERSIGHT_TRACE") == "1";

    public override BrowserNewContextOptions ContextOptions() => new(base.ContextOptions()) { BaseURL = Stack.BaseUrl };

    public override async ValueTask InitializeAsync()
    {
        Assert.True(BrowserInstall.Value == 0, "Playwright could not install its browser. The reason is in the output above.");
        await base.InitializeAsync();
        SetDefaultExpectTimeout(10_000);
        Context.SetDefaultTimeout(10_000);
        if (Tracing)
        {
            await Context.Tracing.StartAsync(new() { Screenshots = true, Snapshots = true, Sources = true });
        }
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            if (!TestOk())
            {
                await SaveFailureAsync();
            }
        }
        finally
        {
            await base.DisposeAsync();
        }
        GC.SuppressFinalize(this);
    }

    private async Task SaveFailureAsync()
    {
        var file = Path.Combine(Stack.ProjectFolder, "test-results", TestContext.Current.TestMethod?.MethodName ?? GetType().Name);
        try
        {
            await Page.ScreenshotAsync(new() { Path = file + ".png", FullPage = true });
            if (Tracing)
            {
                await Context.Tracing.StopAsync(new() { Path = file + ".zip" });
            }
        }
        catch (Exception e) when (e is PlaywrightException or TimeoutException)
        {
            // The test's own failure matters more than a missing screenshot of it.
            TestContext.Current.TestOutputHelper?.WriteLine($"No failure details saved: {e.Message}");
        }
    }
}
