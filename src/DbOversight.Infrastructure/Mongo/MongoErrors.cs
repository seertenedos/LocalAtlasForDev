using DbOversight.Core.Ports;
using MongoDB.Driver;

namespace DbOversight.Infrastructure.Mongo;

/// <summary>Translates driver exceptions into the classified <see cref="MongoAdminException"/> Core understands.</summary>
public static class MongoErrors
{
    // Server error codes: https://www.mongodb.com/docs/manual/reference/error-codes/
    private static readonly HashSet<int> UnauthorizedCodes = [13, 18]; // Unauthorized, AuthenticationFailed
    private static readonly HashSet<int> UnsupportedCodes = [59, 115, 224, 40324]; // CommandNotFound, CommandNotSupported, QueryFeatureNotAllowed, unknown pipeline stage

    private const string AuthFailed = "Authentication failed.";

    public static MongoAdminException Translate(Exception e) => e switch
    {
        MongoAdminException already => already,
        // The driver's own message names the SASL mechanism; the server's reason is only in the inner exception.
        MongoAuthenticationException => new(MongoAdminFailure.Unauthorized, AuthFailed, null, e),
        MongoCommandException c when UnauthorizedCodes.Contains(c.Code) => new(MongoAdminFailure.Unauthorized, c.ErrorMessage ?? c.Message, c.Code, e),
        MongoCommandException c when UnsupportedCodes.Contains(c.Code) => new(MongoAdminFailure.Unsupported, c.ErrorMessage ?? c.Message, c.Code, e),
        MongoCommandException c => new(MongoAdminFailure.CommandFailed, c.ErrorMessage ?? c.Message, c.Code, e),
        // Server selection timeouts carry the whole cluster description; an auth failure hides inside it.
        TimeoutException when e.Message.Contains("Authentication", StringComparison.OrdinalIgnoreCase) =>
            new(MongoAdminFailure.Unauthorized, AuthFailed, null, e),
        TimeoutException => new(MongoAdminFailure.Unreachable, "Timed out connecting to mongod.", null, e),
        MongoConnectionException => new(MongoAdminFailure.Unreachable, e.Message, null, e),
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

}
