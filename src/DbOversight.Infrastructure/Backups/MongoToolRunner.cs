using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using DbOversight.Core.Backups;
using DbOversight.Core.Ports;
using DbOversight.Infrastructure.Mongo;

namespace DbOversight.Infrastructure.Backups;

/// <summary>
/// Starts mongodump or mongorestore. The connection string, password included, goes in a temporary config
/// file readable only by this user and deleted afterwards, so it never shows in a process list.
/// </summary>
public sealed class MongoToolRunner(MongoOptions mongo, BackupOptions options) : IMongoTools
{
    public async Task<ToolRun> RunAsync(MongoTool tool, IReadOnlyList<string> arguments, Action<string> onOutput, CancellationToken ct)
    {
        var executable = ExecutablePath(tool);
        var configPath = Path.Combine(Path.GetTempPath(), $"db-oversight-{Guid.NewGuid():N}.yaml");
        var output = new List<string>();
        void Collect(string line)
        {
            lock (output)
            {
                output.Add(line);
            }
            onOutput(line);
        }

        try
        {
            WriteConfig(configPath);
            var start = new ProcessStartInfo(executable)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            if (options.ToolsLibraryDirectory is { } libs)
            {
                start.Environment["LD_LIBRARY_PATH"] = libs;
            }
            start.ArgumentList.Add($"--config={configPath}");
            foreach (var a in arguments)
            {
                start.ArgumentList.Add(a);
            }

            using var process = new Process { StartInfo = start };
            try
            {
                process.Start();
            }
            catch (Win32Exception e)
            {
                var where = options.ToolsDirectory is null ? "on PATH" : $"in {options.ToolsDirectory}";
                return new ToolRun(-1, [$"Could not start {ToolName(tool)} {where}: {e.Message}"]);
            }

            var stdout = PumpAsync(process.StandardOutput, Collect);
            var stderr = PumpAsync(process.StandardError, Collect);
            try
            {
                await process.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
            await Task.WhenAll(stdout, stderr);
            lock (output)
            {
                return new ToolRun(process.ExitCode, output.ToList());
            }
        }
        finally
        {
            File.Delete(configPath);
        }
    }

    /// <summary>The YAML config the tools read with --config. Public for tests.</summary>
    public static string BuildConfig(MongoOptions mongo)
    {
        var credentials = string.IsNullOrEmpty(mongo.User)
            ? ""
            : $"{Uri.EscapeDataString(mongo.User)}:{Uri.EscapeDataString(mongo.Password ?? "")}@";
        // appName is the app's own, so the profiler and Slow queries ignore the tools' reads and writes too.
        var uri = $"mongodb://{credentials}{mongo.Host}:{mongo.Port}/?authSource={Uri.EscapeDataString(mongo.AuthDatabase)}" +
                  $"&directConnection=true&appName={Uri.EscapeDataString(mongo.ApplicationName)}";
        // Every character YAML treats specially inside single quotes is percent-encoded above, except ' itself.
        return $"uri: '{uri.Replace("'", "''")}'\n";
    }

    private void WriteConfig(string path)
    {
        var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        using var writer = new StreamWriter(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), fileOptions);
        writer.Write(BuildConfig(mongo));
    }

    private string ExecutablePath(MongoTool tool)
    {
        var name = ToolName(tool) + (OperatingSystem.IsWindows() ? ".exe" : "");
        return options.ToolsDirectory is null ? name : Path.Combine(options.ToolsDirectory, name);
    }

    private static string ToolName(MongoTool tool) => tool == MongoTool.Restore ? "mongorestore" : "mongodump";

    private static async Task PumpAsync(StreamReader reader, Action<string> onLine)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            onLine(line);
        }
    }
}
