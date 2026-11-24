using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using ValuePulse.Backend.IntegrationTests.Infrastructure;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

[Collection("Integration")]
public class ExplorerControllerTests : IClassFixture<TestWebFactory>
{
    private readonly ApiTestClient _client;
    private readonly SnapshotManager _snapshots;
    private readonly TestDataHelper _data;

    public ExplorerControllerTests(TestWebFactory factory)
    {
        _client   = new ApiTestClient(factory.CreateApiClient());
        _snapshots = new SnapshotManager();
        _data     = new TestDataHelper(_client);
    }

    // ── GET /explorer ─────────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task List_ReturnsCollectionEnvelopeWithMeta()
    {
        var res = await _client.GetRawAsync("/explorer");
        res.AssertSuccess();

        var body = JsonNode.Parse(res.RawBody);
        body.Should().NotBeNull();

        // CollectionApiResponse<ExplorerQueryModel> shape
        body!["meta"].Should().NotBeNull("response must have meta");
        body["data"].Should().NotBeNull("response must have data array");

        // If items exist, validate their shape
        var items = body["data"]!.AsArray();
        if (items.Count > 0)
        {
            TestDataHelper.AssertExplorerQueryShape(items[0]!);
        }

        await _snapshots.ApproveRawAsync("explorer/list_output", res.RawBody);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task List_FilterByRealProduct_ReturnsFilteredResults()
    {
        var productId = await _data.GetFirstProductIdAsync();
        if (string.IsNullOrEmpty(productId)) return;

        var res = await _client.GetRawAsync(
            $"/explorer?filters[from]=product&filters[entity]={productId}");

        res.AssertSuccess();
        var body = JsonNode.Parse(res.RawBody);
        body!["meta"].Should().NotBeNull();
        body["data"].Should().NotBeNull();
    }

    // ── POST /explorer (with real product) ────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Create_RealProductSource_ReturnsCreatedWithHydratedEntity()
    {
        var productId = await _data.GetFirstProductIdAsync();
        if (string.IsNullOrEmpty(productId)) return;

        var payload = new
        {
            name         = "IntTest Explorer – Real Product",
            note         = "Created by integration test",
            input        = "SELECT 1 AS test",
            sourceFrom   = "product",
            sourceEntity = productId,
            pinned       = false
        };

        var res = await _client.PostRawAsync("/explorer", payload);
        res.AssertSuccess();

        var body = JsonNode.Parse(res.RawBody);
        var id   = ExtractId(body);
        id.Should().NotBeNullOrEmpty("Created explorer query should have an ID");

        try
        {
            // Now GET the created item and verify hydrated entity shape
            var getRes = await _client.GetRawAsync($"/explorer/{id}");
            getRes.AssertSuccess();

            var detail = JsonNode.Parse(getRes.RawBody);
            // DocumentApiResponse wraps in { meta, data }
            var item = detail?["data"] ?? detail;
            if (item != null)
            {
                TestDataHelper.AssertExplorerQueryShape(item);

                // Verify product entity hydration
                var entity = item["source"]?["entity"];
                if (entity != null)
                {
                    entity["id"].Should().NotBeNull("entity.id must be hydrated");
                    entity["name"].Should().NotBeNull("entity.name must be hydrated");
                    entity["status"].Should().NotBeNull("entity.status must be hydrated");

                    // Department should be hydrated
                    var dept = entity["department"];
                    if (dept != null)
                    {
                        dept["name"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                            "entity.department.name should be a full object, not just an ID string");
                    }

                    // Certification should be hydrated
                    var cert = entity["certification"];
                    if (cert != null)
                    {
                        cert["status"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                            "entity.certification.status should be hydrated");
                    }

                    // Connection with platform
                    var conn = entity["connection"];
                    if (conn != null)
                    {
                        conn["id"].Should().NotBeNull("connection.id should be hydrated");
                        var plat = conn["platform"];
                        if (plat != null)
                        {
                            plat["key"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                                "connection.platform.key should be hydrated");
                            plat["label"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                                "connection.platform.label should be hydrated");
                        }
                    }
                }

                await _snapshots.ApproveRawAsync("explorer/create_real_product_shape", getRes.RawBody);
            }
        }
        finally
        {
            await TryDeleteAsync(id);
        }
    }

    // ── GET /explorer/{id} ────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetById_NonExistentId_ReturnsNotFound()
    {
        var res = await _client.GetRawAsync("/explorer/999999999");
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── PUT /explorer/{id} ────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Update_ExistingQuery_ReturnsUpdatedName()
    {
        var productId = await _data.GetFirstProductIdAsync();
        if (string.IsNullOrEmpty(productId)) return;

        var created = await _client.PostRawAsync("/explorer", new
        {
            name         = "Update Test",
            input        = "SELECT 4",
            sourceFrom   = "product",
            sourceEntity = productId
        });
        created.AssertSuccess();
        var id = ExtractId(JsonNode.Parse(created.RawBody));
        if (string.IsNullOrEmpty(id)) return;

        try
        {
            var updateRes = await _client.PutAsync<JsonNode>($"/explorer/{id}", new
            {
                name  = "Updated Explorer Query",
                input = "SELECT 5 AS updated",
                note  = "Updated by test"
            });

            updateRes.AssertSuccess();

            var name = updateRes.Data?["name"]?.GetValue<string>()
                    ?? updateRes.Data?["data"]?["name"]?.GetValue<string>();
            name.Should().Be("Updated Explorer Query");
        }
        finally
        {
            await TryDeleteAsync(id);
        }
    }

    // ── DELETE /explorer/{id} ─────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Delete_ExistingQuery_RemovesIt()
    {
        var productId = await _data.GetFirstProductIdAsync();
        if (string.IsNullOrEmpty(productId)) return;

        var created = await _client.PostRawAsync("/explorer", new
        {
            name         = "Delete Test",
            input        = "SELECT 6",
            sourceFrom   = "product",
            sourceEntity = productId
        });
        created.AssertSuccess();
        var id = ExtractId(JsonNode.Parse(created.RawBody));
        if (string.IsNullOrEmpty(id)) return;

        var delRes = await _client.DeleteAsync($"/explorer/{id}");
        ((int)delRes.StatusCode).Should().BeLessThan(300);

        var getRes = await _client.GetRawAsync($"/explorer/{id}");
        getRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static string? ExtractId(JsonNode? body)
    {
        if (body == null) return null;
        try { return body["id"]?.GetValue<long>().ToString(); } catch { }
        try { return body["data"]?["id"]?.GetValue<long>().ToString(); } catch { }
        return body["id"]?.ToString() ?? body["data"]?["id"]?.ToString();
    }

    private async Task TryDeleteAsync(string? id)
    {
        if (string.IsNullOrEmpty(id)) return;
        try { await _client.DeleteAsync($"/explorer/{id}"); }
        catch { /* best effort */ }
    }
}
