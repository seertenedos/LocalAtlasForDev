using DbOversight.Core.Backups;
using DbOversight.Core.Models;

namespace DbOversight.Core.Tests.Backups;

public class BackupManifestRulesTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
    private static bool AnyUser(string db) => db != "admin";

    private static BackupManifest M(IReadOnlyList<string>? dbs = null, IReadOnlyList<SavedSearchIndex>? indexes = null) =>
        new("20261220-100000", T, null, 1, dbs ?? ["app"], [], indexes ?? [], [], null);

    [Fact]
    public void A_good_manifest_has_no_problem() =>
        Assert.Null(BackupManifestRules.Problem(M(indexes: [new("app", "items", "default", SearchIndexType.Search, "{}")]), AnyUser));

    [Fact]
    public void Null_lists_and_elements_are_problems_and_normalize_away()
    {
        var broken = M() with { SearchIndexes = null!, Warnings = null! };
        Assert.NotNull(BackupManifestRules.Problem(broken, AnyUser));
        Assert.NotNull(BackupManifestRules.Problem(M(dbs: [null!]), AnyUser));
        Assert.NotNull(BackupManifestRules.Problem(M(indexes: [null!]), AnyUser));
        var fixedUp = BackupManifestRules.Normalize(broken with { Databases = null!, Collections = [null!] });
        Assert.Empty(fixedUp.SearchIndexes);
        Assert.Empty(fixedUp.Warnings);
        Assert.Empty(fixedUp.Databases);
        Assert.Empty(fixedUp.Collections);
    }

    [Fact]
    public void Protected_or_path_like_database_names_are_problems()
    {
        Assert.Contains("admin", BackupManifestRules.Problem(M(dbs: ["app", "admin"]), AnyUser));
        Assert.NotNull(BackupManifestRules.Problem(M(dbs: ["../x"]), AnyUser));
    }

    [Fact]
    public void Search_indexes_must_belong_to_the_backed_up_databases()
    {
        var p = BackupManifestRules.Problem(M(indexes: [new("admin", "system.users", "x", SearchIndexType.Search, "{}")]), AnyUser);
        Assert.Contains("outside its databases", p);
        Assert.NotNull(BackupManifestRules.Problem(M(indexes: [new("app", "items", "", SearchIndexType.Search, "{}")]), AnyUser));
    }

    [Fact]
    public void A_missing_creation_time_is_a_problem() =>
        Assert.NotNull(BackupManifestRules.Problem(M() with { CreatedAt = default }, AnyUser));
}
