using LocalAtlas.Core.Ports;
using MongoDB.Driver;

namespace LocalAtlas.Infrastructure.Mongo;

/// <summary>Translates driver exceptions into the classified <see cref="MongoAdminException"/> Core understands.</summary>
public static class MongoErrors
{
    // Server error codes: https://www.mongodb.com/docs/manual/reference/error-codes/
    private static readonly HashSet<int> UnauthorizedCodes = [13, 18]; // Unauthorized, AuthenticationFailed
    private static readonly HashSet<int> UnsupportedCodes = [59, 115, 224, 40324]; // CommandNotFound, CommandNotSupported, QueryFeatureNotAllowed, unknown pipeline stage

    public static MongoAdminException Translate(Exception e) => e switch
    {
        MongoAdminException already => already,
        MongoAuthenticationException => new(MongoAdminFailure.Unauthorized, e.Message, null, e),
        MongoCommandException c when UnauthorizedCodes.Contains(c.Code) => new(MongoAdminFailure.Unauthorized, c.ErrorMessage ?? c.Message, c.Code, e),
        MongoCommandException c when UnsupportedCodes.Contains(c.Code) => new(MongoAdminFailure.Unsupported, c.ErrorMessage ?? c.Message, c.Code, e),
        MongoCommandException c => new(MongoAdminFailure.CommandFailed, c.ErrorMessage ?? c.Message, c.Code, e),
        MongoConnectionException or TimeoutException => new(MongoAdminFailure.Unreachable, UnreachableMessage(e), null, e),
        _ => new(MongoAdminFailure.CommandFailed, e.Message, null, e),
    };

    /// <summary>Runs <paramref name="action"/> and rethrows any driver failure as a <see cref="MongoAdminException"/>.</summary>
    public static async Task<T> Guard<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception e) when (e is not OperationCanceledException and not MongoAdminException)
        {
            throw Translate(e);
        }
    }

    public static Task Guard(Func<Task> action) => Guard(async () => { await action(); return true; });

    // Server selection timeouts carry a long cluster description; an auth failure hides inside it.
    private static string UnreachableMessage(Exception e) =>
        e is TimeoutException && e.Message.Contains("Authentication failed", StringComparison.Ordinal)
            ? "Authentication failed."
            : e is TimeoutException ? "Timed out connecting to mongod." : e.Message;
}
