using DbOversight.Core.Models;
using DbOversight.Infrastructure.Search;
using MongoDB.Bson;

namespace DbOversight.Infrastructure.Tests.Search;

public class SearchIndexDocumentMapperTests
{
    // Recorded from mongodb-atlas-local 9.0.9 (mongot 1.80.0) in the compose spike.
    private const string ReadySearch = """
        {
          id: '6b28a89959eef91a24011995',
          name: 'default',
          type: 'search',
          status: 'READY',
          queryable: true,
          latestDefinitionVersion: { version: 0, createdAt: ISODate('2026-12-21T04:18:33.000Z') },
          latestDefinition: { mappings: { dynamic: true } },
          statusDetail: [
            {
              hostname: '6b28a89559eef91a24011986',
              status: 'READY',
              queryable: true,
              mainIndex: {
                status: 'READY',
                queryable: true,
                definitionVersion: { version: 0, createdAt: ISODate('2026-12-21T04:18:33.000Z') },
                definition: { mappings: { dynamic: true, fields: {} } }
              }
            }
          ]
        }
        """;

    [Fact]
    public void Maps_a_ready_search_index()
    {
        var info = SearchIndexDocumentMapper.Map("app", "items", BsonDocument.Parse(ReadySearch));

        Assert.Equal("app", info.Database);
        Assert.Equal("items", info.Collection);
        Assert.Equal("default", info.Name);
        Assert.Equal("6b28a89959eef91a24011995", info.Id);
        Assert.Equal(SearchIndexType.Search, info.Type);
        Assert.Equal(SearchIndexStatus.Ready, info.Status);
        Assert.True(info.Queryable);
        Assert.Null(info.StatusMessage);
        var definition = BsonDocument.Parse(info.DefinitionJson);
        Assert.True(definition["mappings"]["dynamic"].AsBoolean);
        Assert.Contains("\n", info.DefinitionJson); // indented for the editor
    }

    [Fact]
    public void Maps_vector_type()
    {
        var doc = BsonDocument.Parse("""{ id: 'v1', name: 'vec', type: 'vectorSearch', status: 'BUILDING', queryable: false, latestDefinition: { fields: [] } }""");
        var info = SearchIndexDocumentMapper.Map("app", "items", doc);
        Assert.Equal(SearchIndexType.VectorSearch, info.Type);
        Assert.Equal(SearchIndexStatus.Building, info.Status);
        Assert.False(info.Queryable);
    }

    [Fact]
    public void Tolerates_missing_fields()
    {
        var info = SearchIndexDocumentMapper.Map("app", "items", BsonDocument.Parse("{ name: 'x' }"));
        Assert.Equal(SearchIndexStatus.Unknown, info.Status);
        Assert.False(info.Queryable);
        Assert.Null(info.Id);
        Assert.Equal("{ }", info.DefinitionJson.Replace("\n", " ").Trim());
    }

    [Fact]
    public void Failure_message_is_taken_from_the_top_level_or_status_detail()
    {
        var top = BsonDocument.Parse("{ name: 'x', status: 'FAILED', message: 'bad analyzer' }");
        Assert.Equal("bad analyzer", SearchIndexDocumentMapper.Map("a", "b", top).StatusMessage);

        var nested = BsonDocument.Parse("{ name: 'x', status: 'FAILED', statusDetail: [ { status: 'FAILED', mainIndex: { status: 'FAILED', message: 'field too big' } } ] }");
        Assert.Equal("field too big", SearchIndexDocumentMapper.Map("a", "b", nested).StatusMessage);

        var staged = BsonDocument.Parse("{ name: 'x', status: 'READY', statusDetail: [ { stagedIndex: { status: 'FAILED', message: 'new version failed' } } ] }");
        Assert.Equal("new version failed", SearchIndexDocumentMapper.Map("a", "b", staged).StatusMessage);
    }

    [Fact]
    public void Disk_usage_comes_from_dbStats_filesystem_fields()
    {
        var stats = BsonDocument.Parse("{ db: 'admin', fsUsedSize: 44737867776, fsTotalSize: 76878503936.0, ok: 1 }");
        var usage = MongoDiskUsageProbe.FromDbStats(stats);
        Assert.NotNull(usage);
        Assert.Equal(76878503936, usage!.Value.TotalBytes);
        Assert.Equal(76878503936 - 44737867776, usage.Value.FreeBytes);
    }

    [Fact]
    public void Disk_usage_is_null_when_dbStats_lacks_filesystem_fields()
    {
        Assert.Null(MongoDiskUsageProbe.FromDbStats(BsonDocument.Parse("{ ok: 1 }")));
        Assert.Null(MongoDiskUsageProbe.FromDbStats(BsonDocument.Parse("{ fsUsedSize: 1, fsTotalSize: 0 }")));
    }
}
