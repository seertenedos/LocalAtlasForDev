using DbOversight.Core.Resources;

namespace DbOversight.Core.Tests.Resources;

public class SizingGuideTests
{
    private const long MB = 1024 * 1024;
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    private static ResourceUsage Usage(
        IReadOnlyList<DatabaseSize>? dbs = null, MongotResources? mongot = null, MongodMemory? mongod = null) =>
        new(T0, mongod, dbs, mongot, []);

    [Fact]
    public void Cluster_storage_hint_uses_data_and_indexes_on_disk()
    {
        var hints = SizingGuide.Hints(Usage(dbs: [new DatabaseSize("shop", 10, 900 * MB, 300 * MB, 100 * MB)]));

        var h = Assert.Single(hints, h => h.Topic == SizingTopic.ClusterStorage);
        Assert.Contains("400.0 MB", h.Text);   // storage + indexes
        Assert.Contains("900.0 MB", h.Text);   // logical data size, uncompressed
    }

    [Fact]
    public void Cluster_memory_hint_names_index_size_and_atlas_cache_rule()
    {
        var hints = SizingGuide.Hints(Usage(
            dbs: [new DatabaseSize("shop", 10, 900 * MB, 300 * MB, 100 * MB)],
            mongod: new MongodMemory(200 * MB, 50 * MB, 512 * MB)));

        var h = Assert.Single(hints, h => h.Topic == SizingTopic.ClusterMemory);
        Assert.Contains("100.0 MB", h.Text);
        Assert.Contains("half", h.Text);
        Assert.Contains("512.0 MB", h.Text); // the local cap, so readers know local memory is capped
    }

    [Fact]
    public void Search_disk_hint_allows_double_for_rebuilds()
    {
        var hints = SizingGuide.Hints(Usage(mongot: new MongotResources(
            new MongotMemory(null, null, null, null), IndexFilesBytes: 300 * MB, IndexSizeBytes: 300 * MB, IndexCount: 2, IndexedDocuments: 10)));

        var h = Assert.Single(hints, h => h.Topic == SizingTopic.SearchStorage);
        Assert.Contains("300.0 MB", h.Text);
        Assert.Contains("600.0 MB", h.Text);
    }

    [Fact]
    public void Search_memory_hint_names_heap_and_index_files()
    {
        var hints = SizingGuide.Hints(Usage(mongot: new MongotResources(
            new MongotMemory(700 * MB, 200 * MB, 512 * MB, 80 * MB), 300 * MB, 300 * MB, 2, 10)));

        var h = Assert.Single(hints, h => h.Topic == SizingTopic.SearchMemory);
        Assert.Contains("700.0 MB", h.Text);
        Assert.Contains("512.0 MB", h.Text);
        Assert.Contains("300.0 MB", h.Text);
    }

    [Fact]
    public void No_figures_means_no_hints()
    {
        Assert.Empty(SizingGuide.Hints(Usage()));
    }

    [Fact]
    public void No_user_databases_gives_no_cluster_hints()
    {
        Assert.DoesNotContain(SizingGuide.Hints(Usage(dbs: [])), h => h.Topic is SizingTopic.ClusterStorage or SizingTopic.ClusterMemory);
    }
}
