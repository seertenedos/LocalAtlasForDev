using Bunit;
using DbOversight.Core.Models;
using DbOversight.Core.Setup;
using Microsoft.Extensions.DependencyInjection;
using SetupPage = DbOversight.Web.Components.Pages.Setup;

namespace DbOversight.Web.Tests;

public class SetupPageTests : BunitContext
{
    private readonly SetupState _state = new();

    public SetupPageTests() => Services.AddSingleton(_state);

    private static SetupReport Report(string? warning = null, params SetupStepResult[] overrides)
    {
        var steps = SetupSteps.All.Select(n => overrides.FirstOrDefault(o => o.Name == n) ?? new SetupStepResult(n, StepState.Done)).ToArray();
        return new SetupReport(steps, new ServerVersions("9.0.9", null), warning, DateTimeOffset.UtcNow);
    }

    [Fact]
    public void Before_the_first_run_every_step_is_waiting()
    {
        var page = Render<SetupPage>();
        Assert.Contains("Running the first checks", page.Markup);
        Assert.Equal(SetupSteps.All.Count, page.FindAll("[data-test=step]").Count);
        Assert.All(page.FindAll("[data-test=step]"), li => Assert.Contains("Waiting", li.TextContent));
    }

    [Fact]
    public void A_passing_report_shows_versions_and_done_steps()
    {
        _state.Complete(Report());
        var page = Render<SetupPage>();
        Assert.Contains("Everything is set up", page.Markup);
        Assert.Equal("9.0.9", page.Find("[data-test=mongod-version]").TextContent);
        Assert.Empty(page.FindAll(".step.failed"));
    }

    [Fact]
    public void A_failed_step_shows_its_raw_error_and_a_compatibility_warning_shows()
    {
        _state.Complete(Report("mongod 8.0.4 is older than 8.3",
            new SetupStepResult(SetupSteps.MongotReady, StepState.Failed, Error: "mongot answered but is not ready. The disk is 90% used")));
        var page = Render<SetupPage>();
        Assert.Contains("Some steps have not passed yet", page.Markup);
        Assert.Contains("The disk is 90% used", page.Find(".step.failed pre.error").TextContent);
        Assert.Contains("older than 8.3", page.Find("[role=alert]").TextContent);
    }

    [Fact]
    public void Updates_live_when_the_runner_reports()
    {
        var page = Render<SetupPage>();
        _state.Report([new SetupStepResult(SetupSteps.Connect, StepState.Running)]);
        page.WaitForAssertion(() => Assert.Contains("Running", page.Find("[data-test=step]").TextContent));
    }

    [Fact]
    public async Task Run_checks_again_asks_the_runner()
    {
        _state.Complete(Report());
        Render<SetupPage>().Find("button").Click();
        Assert.True(await _state.WaitForRunRequestAsync(TimeSpan.FromSeconds(1), CancellationToken.None));
    }

    [Fact]
    public void Button_is_disabled_while_a_run_is_in_progress()
    {
        _state.Report([new SetupStepResult(SetupSteps.Connect, StepState.Running)]);
        Assert.True(Render<SetupPage>().Find("button").HasAttribute("disabled"));
    }
}
