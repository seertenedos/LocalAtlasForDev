using LocalAtlas.Infrastructure.Mongo;
using Microsoft.Extensions.Configuration;

namespace LocalAtlas.Infrastructure.Tests;

public class MongoOptionsTests
{
    [Fact]
    public void Defaults_match_the_compose_stack()
    {
        var o = new MongoOptions();
        Assert.Equal("localhost", o.Host);
        Assert.Equal(27017, o.Port);
        Assert.Equal("admin", o.AuthDatabase);
        Assert.Equal("LocalAtlas", o.ApplicationName);
    }

    [Fact]
    public void Binds_from_the_LocalAtlas_Mongo_section()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LocalAtlas:Mongo:Host"] = "db",
            ["LocalAtlas:Mongo:Port"] = "27018",
            ["LocalAtlas:Mongo:User"] = "u",
            ["LocalAtlas:Mongo:Password"] = "p",
        }).Build();
        var o = config.GetSection(MongoOptions.SectionName).Get<MongoOptions>()!;
        Assert.Equal(("db", 27018, "u", "p"), (o.Host, o.Port, o.User, o.Password));
    }

    [Fact]
    public void Client_settings_connect_directly_with_credentials_and_app_name()
    {
        var s = new MongoOptions { Host = "h", Port = 1234, User = "u", Password = "p" }.ToClientSettings();
        Assert.True(s.DirectConnection);
        Assert.Equal("h", s.Server.Host);
        Assert.Equal(1234, s.Server.Port);
        Assert.Equal("u", s.Credential.Username);
        Assert.Equal("admin", s.Credential.Source);
        Assert.Equal("LocalAtlas", s.ApplicationName);
    }

    [Fact]
    public void Client_settings_omit_credentials_when_no_user_is_set()
    {
        Assert.Null(new MongoOptions().ToClientSettings().Credential);
    }

    [Fact]
    public void Password_never_appears_in_ToString()
    {
        Assert.DoesNotContain("secret", new MongoOptions { User = "u", Password = "secret" }.ToString());
    }
}
