using DbOversight.Core.Backups;
using DbOversight.Infrastructure.Backups;
using DbOversight.Infrastructure.Mongo;

namespace DbOversight.Infrastructure.Tests.Backups;

/// <summary>Runs a shell script in place of mongodump, so these need a Unix shell.</summary>
public sealed class MongoToolRunnerTests : IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly string _tools = Path.Combine(Path.GetTempPath(), "la-tools-" + Guid.NewGuid().ToString("N"));
    private readonly MongoOptions _mongo = new() { Host = "db", Port = 27018, User = "admin", Password = "p@ss:w/rd'x" };

    public MongoToolRunnerTests() => Directory.CreateDirectory(_tools);

    public void Dispose() => Directory.Delete(_tools, recursive: true);

    private void Script(string name, string body)
    {
        var path = Path.Combine(_tools, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private MongoToolRunner Runner(string? libs = null) => new(_mongo, new BackupOptions { ToolsDirectory = _tools, ToolsLibraryDirectory = libs });

    [Fact]
    public void The_connection_goes_in_a_config_file_with_the_password_escaped()
    {
        var config = MongoToolRunner.BuildConfig(_mongo);
        Assert.Equal(
            "uri: 'mongodb://admin:p%40ss%3Aw%2Frd%27x@db:27018/?authSource=admin&directConnection=true&appName=DbOversight'\n",
            config);
    }

    [Fact]
    public void Without_a_user_the_uri_has_no_credentials()
    {
        Assert.Equal("uri: 'mongodb://localhost:27017/?authSource=admin&directConnection=true&appName=DbOversight'\n",
            MongoToolRunner.BuildConfig(new MongoOptions()));
    }

    [Fact]
    public async Task Runs_the_tool_with_a_config_file_streams_both_outputs_and_returns_the_exit_code()
    {
        if (OperatingSystem.IsWindows()) return;
        Script("mongodump", """
            for a in "$@"; do echo "arg:$a"; done
            cfg=$(echo "$1" | sed 's/^--config=//')
            echo "cfg:$(cat "$cfg")" >&2
            echo "mode:$(stat -c %a "$cfg")"
            exit 3
            """);
        var seen = new List<string>();

        var run = await Runner().RunAsync(MongoTool.Dump, ["--db=app", "--gzip"], l => { lock (seen) seen.Add(l); }, Ct);

        Assert.Equal(3, run.ExitCode);
        Assert.Contains("arg:--db=app", run.Output);
        Assert.Contains("arg:--gzip", run.Output);
        Assert.Contains("mode:600", run.Output);
        Assert.Contains(run.Output, l => l.StartsWith("cfg:uri: 'mongodb://admin:"));
        Assert.Equal(run.Output.Order(), seen.Order());
        var configArg = run.Output.Single(l => l.StartsWith("arg:--config=")).Substring("arg:--config=".Length);
        Assert.False(File.Exists(configArg), "the config file holding the password is deleted afterwards");
    }

    [Fact]
    public async Task The_library_folder_is_given_to_the_tool_process_only()
    {
        if (OperatingSystem.IsWindows()) return;
        Script("mongodump", "echo \"libs:$LD_LIBRARY_PATH\"");

        var run = await Runner("/opt/mongodb-tools/lib").RunAsync(MongoTool.Dump, [], _ => { }, Ct);

        Assert.Equal(["libs:/opt/mongodb-tools/lib"], run.Output);
        Assert.NotEqual("/opt/mongodb-tools/lib", Environment.GetEnvironmentVariable("LD_LIBRARY_PATH"));
    }

    [Fact]
    public async Task Restore_runs_mongorestore()
    {
        if (OperatingSystem.IsWindows()) return;
        Script("mongorestore", "echo restoring; exit 0");

        var run = await Runner().RunAsync(MongoTool.Restore, [], _ => { }, Ct);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(["restoring"], run.Output);
    }

    [Fact]
    public async Task A_missing_tool_is_a_failed_run_that_says_where_it_looked()
    {
        var run = await Runner().RunAsync(MongoTool.Dump, [], _ => { }, Ct);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(_tools, Assert.Single(run.Output));
    }

    [Fact]
    public async Task Cancelling_stops_the_tool()
    {
        if (OperatingSystem.IsWindows()) return;
        Script("mongodump", "echo started; sleep 30");
        using var cts = new CancellationTokenSource();

        var task = Runner().RunAsync(MongoTool.Dump, [], l => { if (l == "started") cts.Cancel(); }, cts.Token);

        var started = DateTime.UtcNow;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
    }
}
