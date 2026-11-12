using System.Net;
using System.Text.Json.Nodes;
using ValuePulse.Backend.IntegrationTests.Infrastructure;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

[Collection("Integration")]
public class RepositoryControllerTests : IClassFixture<TestWebFactory>
{
    private readonly ApiTestClient _client;
    private readonly SnapshotManager _snapshots;
    private readonly TestDataHelper _data;

    public RepositoryControllerTests(TestWebFactory factory)
    {
        _client   = new ApiTestClient(factory.CreateApiClient());
        _snapshots = new SnapshotManager();
        _data     = new TestDataHelper(_client);
    }

    // ── GET /repository (real product) ───────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetRepositoryList_RealProduct_ReturnsItemsWithPlatform()
    {
        var productId = await _data.GetFirstProductIdAsync();
        if (string.IsNullOrEmpty(productId)) return; // no products – skip

        var res = await _client.GetRawAsync(
            $"/repository?from=product&entity={productId}");

        res.AssertSuccess();

        var body = JsonNode.Parse(res.RawBody);
        body.Should().NotBeNull();

        // Repository endpoint returns a bare array
        var items = body!.AsArray();
        if (items.Count > 0)
        {
            var first = items[0]!;
            TestDataHelper.AssertRepositoryShape(first);
        }

        await _snapshots.ApproveRawAsync("repository/list_real_product", res.RawBody);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetRepositoryList_MissingQueryParams_ReturnsBadRequest()
    {
        var res = await _client.GetRawAsync("/repository");
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ── GET /repository/{id} ─────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetRepositoryDetails_RealId_ReturnsFullShape()
    {
        var productId = await _data.GetFirstProductIdAsync();
        if (string.IsNullOrEmpty(productId)) return;

        var repoId = await _data.GetFirstRepositoryIdAsync(productId);
        if (string.IsNullOrEmpty(repoId)) return;

        var res = await _client.GetRawAsync($"/repository/{repoId}");
        res.AssertSuccess();

        var body = JsonNode.Parse(res.RawBody);
        body.Should().NotBeNull();

        // Assert RepositoryBase shape
        body!["id"].Should().NotBeNull("repository detail must have id");
        body["name"].Should().NotBeNull("repository detail must have name");
        body["type"].Should().NotBeNull("repository detail must have type");

        // Definitions can be present (list of column defs)
        // Platform should be present if RepositoryService hydrates it
        var platform = body["platform"];
        if (platform != null)
        {
            platform["key"]?.GetValue<string>().Should().NotBeNullOrEmpty();
        }

        await _snapshots.ApproveRawAsync("repository/detail_shape", res.RawBody);
    }

    // ── GET /repository/{id}/quality ─────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetQualityProfiles_RealId_ReturnsAcceptableStatus()
    {
        var productId = await _data.GetFirstProductIdAsync();
        if (string.IsNullOrEmpty(productId)) return;

        var repoId = await _data.GetFirstRepositoryIdAsync(productId);
        if (string.IsNullOrEmpty(repoId)) return;

        var res = await _client.GetRawAsync($"/repository/{repoId}/quality");

        res.StatusCode.Should().BeOneOf(
            HttpStatusCode.OK,
            HttpStatusCode.NotFound,
            HttpStatusCode.NoContent);

        if (res.IsSuccess)
            await _snapshots.ApproveRawAsync("repository/quality_profile", res.RawBody);
    }
}
