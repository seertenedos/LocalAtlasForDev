using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace DbOversight.E2E.Tests;

public class OverviewTests : AppPageTest
{
    [E2EFact(Timeout = 120_000)]
    public async Task Overview_shows_the_state_of_the_stack_and_live_charts()
    {
        await Page.GotoAsync("/");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Level = 1, Name = "Overview" })).ToBeVisibleAsync();
        // Waits for the first poll, then both must be up in the finished stack.
        await Expect(Page.Locator("[data-card='Database']")).ToContainTextAsync("Running", new() { Timeout = 60_000 });
        await Expect(Page.Locator("[data-card='Search']")).ToContainTextAsync("Ready", new() { Timeout = 60_000 });
        await Expect(Page.Locator("[data-card='Disk']")).ToContainTextAsync("% used");
        await Expect(Page.Locator("[data-card='Why is it slow?']")).ToBeVisibleAsync();

        // Figures read from a live mongod and mongot, under the names those versions really use.
        string[] charts =
        [
            "mongod:commands_per_second", "mongod:docs_examined_per_second", "mongod:connections",
            "mongod:cache_used_bytes", "mongod:queued", "mongot:heap_used_bytes", "mongot:cpu_percent",
        ];
        foreach (var series in charts)
        {
            await Expect(Page.Locator($"figure[data-series='{series}'] path[data-points*=' ']").First)
                .ToBeAttachedAsync(new() { Timeout = 40_000 });
        }
        await Expect(Page.Locator("figure[data-series='mongot:heap_used_bytes'] [data-chart-latest]"))
            .ToHaveTextAsync(new Regex(@" of \d"));

        // mongot's own series sit in a closed section, with short readable titles.
        await Page.Locator("#more-search-charts summary").ClickAsync();
        await Expect(Page.Locator("figure[data-series^='mongot:mongot_jvm_memory_used_bytes']").First).ToBeVisibleAsync();
        await Expect(Page.GetByText(new Regex("^mongot heap: ")).First).ToBeVisibleAsync();
        await Expect(Page.GetByText("mongot_jvm_memory_used_bytes")).ToHaveCountAsync(0);

        // Memory and disk, database vs search, read from a live mongod and mongot.
        var size = new Regex(@"\d+(\.\d)? (MB|GB)");
        var resident = Page.Locator("#resources tr[data-row='resident'] td");
        await Expect(resident.Nth(0)).ToHaveTextAsync(size, new() { Timeout = 60_000 });
        await Expect(resident.Nth(1)).ToHaveTextAsync(size);
        await Expect(Page.Locator("#resources tr[data-row='cache'] td").Nth(1)).ToContainTextAsync(" of ");
    }

    [E2EFact(Timeout = 90_000)]
    public async Task Charts_show_values_under_the_pointer_and_for_the_arrow_keys_and_change_range()
    {
        await Page.GotoAsync("/");
        var chart = Page.Locator("figure[data-series='mongod:connections'] svg");
        await Expect(chart).ToBeVisibleAsync(new() { Timeout = 40_000 });
        // The values hide when the page scrolls or the chart moves from under the pointer, which can happen while it loads.
        await Expect(async () =>
        {
            await Page.Mouse.MoveAsync(0, 0);
            await chart.HoverAsync(new() { Timeout = 2000 });
            await Expect(Page.Locator(".chart-tip")).ToHaveTextAsync(new Regex(@"^\d\d:\d\d:\d\d\d+$"), new() { Timeout = 1000 });
        }).ToPassAsync(new() { Timeout = 15_000 });
        await Page.Mouse.MoveAsync(0, 0);
        await Expect(Page.Locator(".chart-tip")).ToHaveCountAsync(0);

        var range = Page.GetByRole(AriaRole.Button, new() { Name = "15 minutes" });
        await Expect(async () =>
        {
            await range.ClickAsync();
            await Expect(range).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = 1000 });
        }).ToPassAsync(new() { Timeout = 15_000 });

        // The left arrow steps back from the newest point. The chart may refresh in between, so try again until it matches.
        await Expect(async () =>
        {
            await chart.FocusAsync();
            await Page.Keyboard.PressAsync("Escape");
            await Page.Keyboard.PressAsync("ArrowLeft");
            var expected = await chart.EvaluateAsync<string>("""
                svg => {
                  const points = svg.querySelector('path[data-points]').dataset.points.split(' ');
                  const at = new Date((Number(svg.dataset.from) + Number(points[points.length - 2].split(',')[0])) * 1000);
                  return [at.getHours(), at.getMinutes(), at.getSeconds()].map(n => String(n).padStart(2, '0')).join(':');
                }
                """);
            await Expect(Page.Locator(".chart-tip div").First).ToHaveTextAsync(expected, new() { Timeout = 500 });
        }).ToPassAsync(new() { Timeout = 15_000 });
    }

    [E2EFact]
    public async Task Overview_fits_a_phone_screen()
    {
        await Page.SetViewportSizeAsync(390, 800);
        await Page.GotoAsync("/");
        await Expect(Page.Locator("#resources table").First).ToBeVisibleAsync(new() { Timeout = 40_000 });
        var overflow = await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - window.innerWidth");
        Assert.True(overflow <= 0, $"The page is {overflow} pixels wider than the screen.");
    }
}
