using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using ValuePulse.Backend.IntegrationTests.Infrastructure;
using ValuePulse.Backend.Models.API.BI.Input;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

[Collection("Integration")]
public class BiControllerTests : IClassFixture<TestWebFactory>
{
    private readonly ApiTestClient _client;
    private readonly SnapshotManager _snapshots;
    private readonly TestDataHelper _data;

    public BiControllerTests(TestWebFactory factory)
    {
        _client   = new ApiTestClient(factory.CreateApiClient());
        _snapshots = new SnapshotManager();
        _data     = new TestDataHelper(_client);
    }

    // ── GET /bi ─────────────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetBoards_ReturnsEnvelopeWithCollection()
    {
        var res = await _client.GetRawAsync("/bi");
        res.AssertSuccess();

        var data = ContractValidator.AssertEnvelope(res.RawBody, "collection");
        data.Should().NotBeNull();

        await _snapshots.ApproveRawAsync("bi/get_boards", res.RawBody);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetBoards_WithWidgets_BoardsHaveStatusAndCounts()
    {
        var res = await _client.GetRawAsync("/bi?widgets=true");
        res.AssertSuccess();

        var data = ContractValidator.AssertEnvelope(res.RawBody, "collection");

        if (data is JsonArray arr && arr.Count > 0)
        {
            var first = arr[0]!;
            first["name"].Should().NotBeNull("board.name must not be null");
            first["status"].Should().NotBeNull("board.status must not be null");

            var widgets = first["widgets"];
            if (widgets != null && widgets is JsonArray wArr && wArr.Count > 0)
            {
                var w = wArr[0]!;
                w["name"].Should().NotBeNull("widget.name must not be null");
                w["type"].Should().NotBeNull("widget.type must not be null");
            }
        }
    }

    // ── POST /bi (with real product source) ──────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SaveBoard_WithRealProductSource_ReturnsCreatedWithSources()
    {
        var sourceData = await _data.GetRealSourceAsync();
        if (sourceData == null) return; // no products in DB – skip

        var (productId, sources) = sourceData.Value;

        var payload = new
        {
            name    = "IntTest Board – Real Source",
            status  = "Active",
            widgets = Array.Empty<object>(),
            sources
        };

        var res = await _client.PostRawAsync("/bi", payload);
        res.AssertSuccess();

        var data = ContractValidator.AssertEnvelope(res.RawBody, "document");
        var id   = GetCreatedId(res.RawBody);
        id.Should().NotBeNullOrEmpty();

        // Assert board shape
        TestDataHelper.AssertBoardDetailShape(data!);

        await _snapshots.ApproveRawAsync($"bi/board_create_real_source", res.RawBody);
        await TryDeleteBoardAsync(id!);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SaveBoard_WithGlobalFilterCandidates_PersistsFilters()
    {
        var input = FixtureLoader.LoadInput<BoardGenRequest>("bi/board_create_with_filters.json");

        var res = await _client.PostRawAsync("/bi", input);
        res.AssertSuccess();

        var data = ContractValidator.AssertEnvelope(res.RawBody, "document");

        var filtersNode = data!["globalFilterCandidates"];
        filtersNode.Should().NotBeNull("globalFilterCandidates should be persisted and returned");

        var filters = filtersNode!.AsArray();
        filters.Count.Should().BeGreaterThan(0);

        var firstFilter = filters[0]!;
        firstFilter["label"]?.GetValue<string>().Should().Be("Channel");
        firstFilter["semanticTarget"].Should().NotBeNull("semanticTarget must be present");
        firstFilter["semanticTarget"]!["columnName"]?.GetValue<string>().Should().Be("CHANNEL");
        firstFilter["semanticTarget"]!["dataType"]?.GetValue<string>().Should().Be("string");

        var id = GetCreatedId(res.RawBody);
        await TryDeleteBoardAsync(id!);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SaveBoard_NullPayload_ReturnsBadRequest()
    {
        var res = await _client.PostRawAsync("/bi", null!);
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ── GET /bi/{id} ─────────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetBoardDetails_ReturnsFullShapeWithSources()
    {
        var sourceData = await _data.GetRealSourceAsync();
        if (sourceData == null) return;

        var (productId, sources) = sourceData.Value;

        // 1. Create board with real source
        var createRes = await _client.PostRawAsync("/bi", new
        {
            name    = "Detail Shape Test",
            status  = "Active",
            widgets = Array.Empty<object>(),
            sources
        });
        createRes.AssertSuccess();
        var id = GetCreatedId(createRes.RawBody);
        id.Should().NotBeNull();

        try
        {
            // 2. Fetch
            var res = await _client.GetRawAsync($"/bi/{id}");
            res.AssertSuccess();

            var data = ContractValidator.AssertEnvelope(res.RawBody, "document");
            TestDataHelper.AssertBoardDetailShape(data!);

            // Sources should be hydrated with platform info
            var sourcesNode = data!["sources"];
            if (sourcesNode != null && sourcesNode is JsonArray srcArr && srcArr.Count > 0)
            {
                var src = srcArr[0]!;
                src["from"].Should().NotBeNull("source.from must not be null");
                src["entity"].Should().NotBeNull("source.entity must not be null");

                var platform = src["platform"];
                if (platform != null)
                {
                    platform["key"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                        "Hydrated source must have platform.key");
                    platform["label"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                        "Hydrated source must have platform.label");
                }
            }

            await _snapshots.ApproveRawAsync("bi/board_detail_shape", res.RawBody);
        }
        finally
        {
            await TryDeleteBoardAsync(id!);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetBoardDetails_NonExistentId_ReturnsNotFound()
    {
        var res = await _client.GetRawAsync("/bi/nonexistent-board-id-9999");
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SaveBoard_GetDetails_RichMetricsRoundTrip()
    {
        var createRes = await _client.PostRawAsync("/bi", new
        {
            name = "Metrics round-trip",
            status = "Active",
            widgets = new object[]
            {
                new
                {
                    name = "Chart A",
                    type = "bar",
                    metrics = new
                    {
                        x = new object[]
                        {
                            new { id = "dim_a", name = "dim_a", flag = "dimension", display = "Region" }
                        },
                        y = new object[]
                        {
                            new
                            {
                                id = "m1",
                                name = "m1",
                                flag = "measure",
                                display = "Revenue",
                                sqlAlias = "rev_alias"
                            }
                        }
                    }
                }
            },
            sources = Array.Empty<object>()
        });
        createRes.AssertSuccess();
        var id = GetCreatedId(createRes.RawBody);
        id.Should().NotBeNull();

        try
        {
            var getRes = await _client.GetRawAsync($"/bi/{id}");
            getRes.AssertSuccess();
            var data = ContractValidator.AssertEnvelope(getRes.RawBody, "document");
            TestDataHelper.AssertBoardDetailShape(data!);

            var widgets = data!["widgets"] as JsonArray;
            widgets.Should().NotBeNull();
            widgets!.Count.Should().Be(1);
            var m = widgets[0]!["metrics"];
            m.Should().NotBeNull();
            m!["y"]![0]!["display"]?.GetValue<string>().Should().Be("Revenue");
            m["y"]![0]!["sqlAlias"]?.GetValue<string>().Should().Be("rev_alias");
            m["x"]![0]!["display"]?.GetValue<string>().Should().Be("Region");
        }
        finally
        {
            await TryDeleteBoardAsync(id!);
        }
    }

    // ── PUT /bi/{id} ──────────────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task UpdateBoard_ExistingBoard_ReturnsUpdated()
    {
        var createRes = await _client.PostRawAsync("/bi", new
        {
            name    = "Update Test Board",
            status  = "Active",
            widgets = Array.Empty<object>(),
            sources = Array.Empty<object>()
        });
        createRes.AssertSuccess();
        var id = GetCreatedId(createRes.RawBody);
        id.Should().NotBeNull();

        try
        {
            var updateInput = FixtureLoader.LoadInput<BoardGenRequest>("bi/board_update.json");
            var invariants  = FixtureLoader.LoadInvariants("bi/board_update.json");

            var res = await _client.PutAsync<JsonNode>($"/bi/{id}", updateInput);
            res.AssertSuccess();
            ContractValidator.AssertInvariants(res.RawBody, invariants);

            var name = res.Data?["data"]?["name"]?.GetValue<string>();
            name.Should().Be("Test Board – Updated Name");
        }
        finally
        {
            await TryDeleteBoardAsync(id!);
        }
    }

    // ── POST /bi/{id}/filter ─────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FilterBoard_WithEmptyFilters_ReturnsDeltaEnvelope()
    {
        var sourceData = await _data.GetRealSourceAsync();
        if (sourceData == null) return;

        var createRes = await _client.PostRawAsync("/bi", new
        {
            name    = "Filter Test Board",
            status  = "Active",
            widgets = Array.Empty<object>(),
            sources = sourceData.Value.sources
        });
        createRes.AssertSuccess();
        var id = GetCreatedId(createRes.RawBody);
        id.Should().NotBeNull();

        try
        {
            var res = await _client.PostRawAsync($"/bi/{id}/filter",
                new Dictionary<string, List<string>>());

            res.IsSuccess.Should().BeTrue("applying empty filters should succeed");

            var data = ContractValidator.AssertEnvelope(res.RawBody, "delta");
            TestDataHelper.AssertBoardDetailShape(data!);
        }
        finally
        {
            await TryDeleteBoardAsync(id!);
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static string? GetCreatedId(string rawJson)
    {
        try
        {
            var node = JsonNode.Parse(rawJson);
            return node?["meta"]?["id"]?.GetValue<string>();
        }
        catch { return null; }
    }

    private async Task TryDeleteBoardAsync(string id)
    {
        try { await _client.DeleteAsync($"/bi/{id}"); }
        catch { /* best effort cleanup */ }
    }
}
