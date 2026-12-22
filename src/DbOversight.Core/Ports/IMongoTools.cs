using DbOversight.Core.Backups;

namespace DbOversight.Core.Ports;

/// <summary>Runs mongodump or mongorestore against the configured mongod.</summary>
public interface IMongoTools
{
    /// <summary>
    /// Runs the tool to completion. Each line it prints goes to <paramref name="onOutput"/> as it arrives. A tool
    /// that cannot be started is reported as a failed run (non-zero exit code) with the reason, not an exception.
    /// </summary>
    Task<ToolRun> RunAsync(MongoTool tool, IReadOnlyList<string> arguments, Action<string> onOutput, CancellationToken ct);
}
