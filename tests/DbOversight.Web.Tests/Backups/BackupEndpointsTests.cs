using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DbOversight.Core.Backups;
using DbOversight.Core.Ports;
using DbOversight.Core.Tests;
using DbOversight.Core.Tests.Backups;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DbOversight.Web.Tests.Backups;

public class BackupEndpointsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly FakeBackupStore _store = new();
    private readonly FakeMongoTools _tools = new();
    private readonly FakeMongoAdmin _admin = new();

    private HttpClient Client(bool withHeader = true)
    {
        var client = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<BackupService>();
            s.AddSingleton(new BackupService(_store, _tools, _admin, new FakeSearchCatalog(), TimeProvider.System,
                new BackupServiceOptions { SearchIndexRetryDelay = TimeSpan.Zero }));
        })).CreateClient();
        if (withHeader)
        {
            client.DefaultRequestHeaders.Add("X-DbOversight", "1");
        }
        return client;
    }

    private static BackupManifest Manifest(string id) =>
        new(id, BackupIds.TryParseTime(id)!.Value, null, 10, ["app"], [new DumpedCollection("app", "items", 2)], [], [], "9.0.9");

    [Fact]
    public async Task Lists_backups_as_json()
    {
        _store.Add(Manifest("20261220-100000"));

        using var json = JsonDocument.Parse(await Client(withHeader: false).GetStringAsync("/api/backups"));

        Assert.Equal("20261220-100000", json.RootElement[0].GetProperty("id").GetString());
        Assert.Equal(2, json.RootElement[0].GetProperty("documents").GetInt64());
    }

    [Fact]
    public async Task Creates_a_backup_with_an_optional_note()
    {
        _admin.Collections["app"] = ["items"];

        var response = await Client().PostAsJsonAsync("/api/backups", new { note = "from ci" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("succeeded").GetBoolean());
        var id = json.RootElement.GetProperty("backupId").GetString()!;
        Assert.Equal("from ci", _store.Saved[id].Note);
    }

    [Fact]
    public async Task Creates_a_backup_with_no_body()
    {
        var response = await Client().PostAsync("/api/backups", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_failed_operation_is_a_500_with_the_outcome()
    {
        _admin.Collections["app"] = ["items"];
        _tools.Handler = (_, _) => new ToolRun(1, ["nope"]);

        var response = await Client().PostAsync("/api/backups", null);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("mongodump failed", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Malformed_json_is_a_400()
    {
        var response = await Client().PostAsync("/api/backups", new StringContent("{ nope", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Requests_for_another_host_name_are_refused_against_dns_rebinding()
    {
        var client = Client(withHeader: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/backups");
        request.Headers.Host = "attacker.example";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Uploads_a_zip_body()
    {
        _store.ImportResult = Manifest("20261220-100000");
        var content = new ByteArrayContent([1, 2, 3]);
        content.Headers.ContentType = new("application/zip");

        var response = await Client().PostAsync("/api/backups/upload", content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("20261220-100000", _store.Saved.Keys);
    }

    [Fact]
    public async Task An_invalid_upload_is_a_400_and_upload_needs_the_header()
    {
        _store.ImportError = new BackupImportException("The upload is not a zip file.");
        var response = await Client().PostAsync("/api/backups/upload", new ByteArrayContent([1]));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("not a zip", await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, (await Client(withHeader: false).PostAsync("/api/backups/upload", new ByteArrayContent([1]))).StatusCode);
    }

    [Fact]
    public async Task Restores_a_backup()
    {
        _store.Add(Manifest("20261220-100000"));

        var response = await Client().PostAsync("/api/backups/20261220-100000/restore?backupFirst=false", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(MongoTool.Dump, _tools.Runs.Select(r => r.Tool));
    }

    [Fact]
    public async Task Restore_takes_a_backup_first_unless_told_not_to()
    {
        _store.Add(Manifest("20261220-100000"));

        await Client().PostAsync("/api/backups/20261220-100000/restore", null);

        Assert.Equal(2, _store.Saved.Count);
    }

    [Fact]
    public async Task Unknown_and_invalid_ids_are_404_and_400()
    {
        var client = Client();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/backups/20261220-100000/restore", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/backups/nonsense/restore", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/backups/20261220-100000")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/backups/20261220-100000/download")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/backups/nonsense/download")).StatusCode);
    }

    [Fact]
    public async Task Deletes_a_backup()
    {
        _store.Add(Manifest("20261220-100000"));

        var response = await Client().DeleteAsync("/api/backups/20261220-100000");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task Downloads_a_backup_as_a_zip()
    {
        _store.Add(Manifest("20261220-100000"));

        var response = await Client(withHeader: false).GetAsync("/api/backups/20261220-100000/download");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("db-oversight-backup-20261220-100000.zip", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal("PK-fake", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Changes_need_the_app_header_so_another_web_page_cannot_trigger_them()
    {
        _store.Add(Manifest("20261220-100000"));
        var client = Client(withHeader: false);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/backups", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/backups/20261220-100000/restore", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync("/api/backups/20261220-100000")).StatusCode);
        Assert.Empty(_tools.Runs);
        Assert.Single(_store.Saved);
    }
}
