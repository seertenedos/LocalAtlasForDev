using System.Net;
using DbOversight.Core.Ports;
using DbOversight.Infrastructure.Mongo;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;

namespace DbOversight.Infrastructure.Tests;

public class MongoErrorsTests
{
    private static readonly ConnectionId Connection = new(new ServerId(new ClusterId(), new DnsEndPoint("localhost", 27017)));

    private static MongoCommandException Command(int code, string message) =>
        new(Connection, message, new BsonDocument("x", 1), new BsonDocument { ["ok"] = 0, ["code"] = code, ["errmsg"] = message });

    [Theory]
    [InlineData(13, MongoAdminFailure.Unauthorized)]
    [InlineData(18, MongoAdminFailure.Unauthorized)]
    [InlineData(59, MongoAdminFailure.Unsupported)]
    [InlineData(40324, MongoAdminFailure.Unsupported)]
    [InlineData(2, MongoAdminFailure.CommandFailed)]
    public void Command_errors_are_classified_by_code(int code, MongoAdminFailure expected)
    {
        var e = MongoErrors.Translate(Command(code, "server says no"));
        Assert.Equal(expected, e.Failure);
        Assert.Equal(code, e.Code);
        Assert.Equal("server says no", e.Message);
    }

    [Fact]
    public void Authentication_failure_is_unauthorized_with_a_plain_message()
    {
        // The real driver message, seen in CI against atlas-local.
        var e = MongoErrors.Translate(new MongoAuthenticationException(Connection, "Unable to authenticate using sasl protocol mechanism SCRAM-SHA-256."));
        Assert.Equal(MongoAdminFailure.Unauthorized, e.Failure);
        Assert.Equal("Authentication failed.", e.Message);
    }

    [Fact]
    public void Connection_failure_is_unreachable() =>
        Assert.Equal(MongoAdminFailure.Unreachable,
            MongoErrors.Translate(new MongoConnectionException(Connection, "refused")).Failure);

    [Fact]
    public void Server_selection_timeout_is_unreachable_with_a_short_message()
    {
        var e = MongoErrors.Translate(new TimeoutException("A timeout occurred after 5000ms selecting a server ... long cluster description"));
        Assert.Equal(MongoAdminFailure.Unreachable, e.Failure);
        Assert.Equal("Timed out connecting to mongod.", e.Message);
    }

    [Fact]
    public void Server_selection_timeout_caused_by_bad_credentials_says_so()
    {
        var e = MongoErrors.Translate(new TimeoutException("... MongoAuthenticationException: Unable to authenticate using sasl ..."));
        Assert.Equal(MongoAdminFailure.Unauthorized, e.Failure);
        Assert.Equal("Authentication failed.", e.Message);
    }

    [Fact]
    public void Other_exceptions_are_command_failures_and_classified_ones_pass_through()
    {
        Assert.Equal(MongoAdminFailure.CommandFailed, MongoErrors.Translate(new FormatException("bad")).Failure);
        var already = new MongoAdminException(MongoAdminFailure.Unsupported, "x");
        Assert.Same(already, MongoErrors.Translate(already));
    }

    [Fact]
    public async Task Guard_translates_but_lets_cancellation_through()
    {
        var e = await Assert.ThrowsAsync<MongoAdminException>(() => MongoErrors.Guard(() => throw Command(13, "no")));
        Assert.Equal(MongoAdminFailure.Unauthorized, e.Failure);
        await Assert.ThrowsAsync<OperationCanceledException>(() => MongoErrors.Guard(() => throw new OperationCanceledException()));
        Assert.Equal(5, await MongoErrors.Guard(() => Task.FromResult(5)));
    }
}
