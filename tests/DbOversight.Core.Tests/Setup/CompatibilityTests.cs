using DbOversight.Core.Setup;

namespace DbOversight.Core.Tests.Setup;

public class CompatibilityTests
{
    [Theory]
    [InlineData("9.0.9")]
    [InlineData("8.3.0")]
    [InlineData("10.0.0-rc1")]
    public void Supported_servers_get_no_warning(string version) => Assert.Null(Compatibility.CheckMongod(version));

    [Theory]
    [InlineData("8.2.1")]
    [InlineData("7.0.14")]
    public void Older_servers_are_warned(string version) => Assert.Contains("8.3", Compatibility.CheckMongod(version));

    [Theory]
    [InlineData("")]
    [InlineData("banana")]
    public void Unparseable_versions_are_flagged(string version) => Assert.Contains("could not read", Compatibility.CheckMongod(version));
}
