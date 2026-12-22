using DbOversight.Infrastructure.Backups;
using DbOversight.Infrastructure.Mongo;
using Microsoft.Extensions.Configuration;

namespace DbOversight.Web.Tests;

public class FormerSettingsTests
{
    private static ConfigurationManager With(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(settings.Select(s => KeyValuePair.Create(s.Key, (string?)s.Value)));
        return configuration;
    }

    [Fact]
    public void Settings_under_the_former_name_still_apply()
    {
        var configuration = With(("LocalAtlas:Mongo:Host", "db"), ("LocalAtlas:Mongo:Password", "secret"));

        var former = configuration.AddFormerSettings();

        var options = configuration.GetSection(MongoOptions.SectionName).Get<MongoOptions>()!;
        Assert.Equal("db", options.Host);
        Assert.Equal("secret", options.Password);
        Assert.Equal(["LocalAtlas__Mongo__Host", "LocalAtlas__Mongo__Password"], former);
    }

    [Fact]
    public void A_former_name_overrides_the_value_the_image_sets()
    {
        var configuration = With(("DbOversight:Backups:Directory", "/backups"), ("LocalAtlas:Backups:Directory", "/mine"));

        configuration.AddFormerSettings();

        Assert.Equal("/mine", configuration.GetSection(BackupOptions.SectionName).Get<BackupOptions>()!.Directory);
    }

    [Fact]
    public void Current_names_are_left_alone()
    {
        var configuration = With(("DbOversight:Mongo:Host", "db"));

        Assert.Empty(configuration.AddFormerSettings());
        Assert.Equal("db", configuration["DbOversight:Mongo:Host"]);
    }
}
