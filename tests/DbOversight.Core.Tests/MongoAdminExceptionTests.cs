using DbOversight.Core.Ports;

namespace DbOversight.Core.Tests;

public class MongoAdminExceptionTests
{
    [Fact]
    public void Carries_failure_kind_code_message_and_cause()
    {
        var inner = new InvalidOperationException("x");
        var e = new MongoAdminException(MongoAdminFailure.Unauthorized, "not authorized", 13, inner);
        Assert.Equal((MongoAdminFailure.Unauthorized, 13, "not authorized"), (e.Failure, e.Code, e.Message));
        Assert.Same(inner, e.InnerException);
    }
}
