using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace DbOversight.E2E.Tests;

public class SetupTests : AppPageTest
{
    [E2EFact(Timeout = 75_000)]
    public async Task Setup_page_reports_everything_set_up_with_the_server_version()
    {
        await Page.GotoAsync("/setup");
        await Expect(Page.GetByText("Everything is set up.")).ToBeVisibleAsync(new() { Timeout = 60_000 });
        await Expect(Page.Locator("[data-test='mongod-version']")).ToHaveTextAsync(new Regex(@"^9\."));
    }
}

public class SetupInAnotherTimeZoneTests : AppPageTest
{
    private const string Zone = "Australia/Sydney";

    public override BrowserNewContextOptions ContextOptions() => new(base.ContextOptions()) { TimezoneId = Zone };

    [E2EFact]
    public async Task Times_are_shown_in_the_time_zone_of_the_browser()
    {
        await Page.GotoAsync("/setup");
        var time = Page.Locator("time[data-local-time]").First;
        await Expect(time).ToHaveAttributeAsync("title", new Regex(" UTC$"));
        // A background check can move the time between two reads, so read both again until they agree.
        await Expect(async () =>
        {
            var utc = DateTimeOffset.Parse((await time.GetAttributeAsync("datetime"))!, CultureInfo.InvariantCulture);
            var local = TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.FindSystemTimeZoneById(Zone));
            await Expect(time).ToHaveTextAsync(local.ToString("HH:mm:ss", CultureInfo.InvariantCulture), new() { Timeout = 500 });
        }).ToPassAsync(new() { Timeout = 10_000 });
    }
}
