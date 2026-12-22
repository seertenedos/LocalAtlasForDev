using DbOversight.Core.Ports;

namespace DbOversight.Core.Indexes;

/// <summary>What happened to a change, in words for the page.</summary>
public sealed record IndexChangeResult(bool Succeeded, string Message);

/// <summary>
/// The index changes the page offers. Each can be taken back: a created index can be hidden or dropped, and a hidden one
/// unhidden. Dropping is left to the developer, because getting a dropped index back means building it again.
/// </summary>
public sealed class IndexChanger(IMongoAdmin admin)
{
    public async Task<IndexChangeResult> CreateAsync(
        string database, string collection, string name, IReadOnlyList<IndexKey> keys, CancellationToken ct) =>
        await TryAsync($"create {name}", async () =>
        {
            // MongoDB would quietly create a collection that is gone, for example one dropped since the page loaded.
            if (!(await admin.ListCollectionsAsync(database, ct)).Contains(collection))
            {
                return new(false, $"Could not create {name}: the collection {database}.{collection} no longer exists.");
            }
            await admin.CreateIndexAsync(database, collection, name, keys, ct);
            return new(true, $"Created {name} on {database}.{collection}. Clear the list on Slow queries and run your queries again to see the difference.");
        });

    public Task<IndexChangeResult> HideAsync(string database, string collection, string name, CancellationToken ct) =>
        TryAsync($"hide {name}", async () =>
        {
            await admin.SetIndexHiddenAsync(database, collection, name, hidden: true, ct);
            return new(true, $"Hid {name} on {database}.{collection}. Queries no longer use it. Run your application, and unhide it if anything fails or gets slower.");
        });

    public Task<IndexChangeResult> UnhideAsync(string database, string collection, string name, CancellationToken ct) =>
        TryAsync($"unhide {name}", async () =>
        {
            await admin.SetIndexHiddenAsync(database, collection, name, hidden: false, ct);
            return new(true, $"{name} on {database}.{collection} is back in use. No rebuild was needed.");
        });

    private static async Task<IndexChangeResult> TryAsync(string change, Func<Task<IndexChangeResult>> action)
    {
        try
        {
            return await action();
        }
        catch (MongoAdminException e)
        {
            return new(false, $"Could not {change}: {e.Message}");
        }
    }
}
