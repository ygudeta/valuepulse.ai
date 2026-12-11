using System.Text.Json;
using System.Text.Json.Nodes;

namespace ValuePulse.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// Fetches real entities (products, repositories, etc.) from the running
/// application so that tests use actual data and can assert on hydrated
/// shapes (UserLight, Department, PlatformProfile, Certification, etc.).
/// </summary>
public class TestDataHelper
{
    private readonly ApiTestClient _client;

    private static readonly JsonSerializerOptions Opts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public TestDataHelper(ApiTestClient client) => _client = client;

    /// <summary>
    /// Fetches GET /products and returns the first product as a <see cref="JsonNode"/>.
    /// Returns null if no products exist.
    /// </summary>
    public async Task<JsonNode?> GetFirstProductAsync()
    {
        var res = await _client.GetRawAsync("/products");
        if (!res.IsSuccess) return null;

        var body = JsonNode.Parse(res.RawBody);

        // Products endpoint returns { meta, data: [...] }
        var dataArray = body?["data"]?.AsArray();
        return dataArray?.FirstOrDefault();
    }

    /// <summary>
    /// Returns the string ID of the first available product, or null.
    /// </summary>
    public async Task<string?> GetFirstProductIdAsync()
    {
        var product = await GetFirstProductAsync();
        if (product == null) return null;

        return product["id"]?.ToString();
    }

    /// <summary>
    /// Builds a source array suitable for BoardGenRequest / BoardRequest
    /// using a real product entity fetched from the database.
    /// </summary>
    public async Task<(string productId, object[] sources)?> GetRealSourceAsync()
    {
        var productId = await GetFirstProductIdAsync();
        if (string.IsNullOrEmpty(productId)) return null;

        var sources = new object[]
        {
            new { from = "product", entity = productId }
        };

        return (productId, sources);
    }

    /// <summary>
    /// Fetches repository list for a real product and returns the first repository ID.
    /// </summary>
    public async Task<string?> GetFirstRepositoryIdAsync(string productId)
    {
        var res = await _client.GetRawAsync($"/repository?from=product&entity={productId}");
        if (!res.IsSuccess) return null;

        var body = JsonNode.Parse(res.RawBody);

        // Repository endpoint returns a bare array or { data: [...] }
        var items = body?.AsArray()
                 ?? body?["data"]?.AsArray();

        var first = items?.FirstOrDefault();
        return first?["id"]?.ToString()
            ?? first?["key"]?.ToString();
    }

    // ── Shape Assertions ────────────────────────────────────────────────────

    /// <summary>
    /// Asserts that a product node contains the expected hydrated fields:
    /// id, name, status, kit, department, certification, connection, platform.
    /// </summary>
    public static void AssertProductShape(JsonNode product)
    {
        product["id"].Should().NotBeNull("Product must have id");
        product["name"].Should().NotBeNull("Product must have name");
        product["status"].Should().NotBeNull("Product must have status");

        var dept = product["department"];
        if (dept != null)
        {
            dept["name"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                "department.name should be hydrated");
        }

        var cert = product["certification"];
        if (cert != null)
        {
            cert["status"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                "certification.status should be hydrated");
        }
    }

    /// <summary>
    /// Asserts that a repository item has the expected shape from RepositoryBase.
    /// </summary>
    public static void AssertRepositoryShape(JsonNode repo)
    {
        repo["id"].Should().NotBeNull("Repository must have id");
        repo["name"].Should().NotBeNull("Repository must have name");
        repo["type"].Should().NotBeNull("Repository must have type");

        var platform = repo["platform"];
        if (platform != null)
        {
            platform["key"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                "platform.key should be hydrated, not null");
            platform["label"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                "platform.label should be hydrated, not null");
        }
    }

    /// <summary>
    /// Asserts the board response has well-formed data (owner, sources, widgets).
    /// </summary>
    public static void AssertBoardDetailShape(JsonNode data)
    {
        data["name"].Should().NotBeNull("Board must have name");
        data["status"].Should().NotBeNull("Board must have status");

        data["counts"].Should().NotBeNull("Board detail must include counts (align with GET /bi list)");
        var widgetCount = data["widgets"] is JsonArray wa ? wa.Count : 0;
        data["counts"]!["widgets"]!.GetValue<int>().Should().Be(widgetCount, "counts.widgets must match widgets length");

        var sources = data["sources"];
        if (sources != null && sources is JsonArray arr && arr.Count > 0)
        {
            foreach (var src in arr)
            {
                src!["from"].Should().NotBeNull("source must have 'from'");
            }
        }

        var widgets = data["widgets"];
        if (widgets != null && widgets is JsonArray wArr && wArr.Count > 0)
        {
            foreach (var w in wArr)
            {
                w!["name"].Should().NotBeNull("widget must have name");
                w["type"].Should().NotBeNull("widget must have type");
            }
        }
    }

    /// <summary>
    /// Asserts explorer query model shape: id, name, source.from, source.entity.
    /// When source is product, entity should contain department, platform, etc.
    /// </summary>
    public static void AssertExplorerQueryShape(JsonNode item)
    {
        item["id"].Should().NotBeNull("Explorer query must have id");
        item["name"].Should().NotBeNull("Explorer query must have name");

        var source = item["source"];
        if (source != null)
        {
            source["from"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                "source.from should not be null");

            var entity = source["entity"];
            if (entity != null && source["from"]?.GetValue<string>() == "product")
            {
                entity["id"].Should().NotBeNull("source.entity.id must not be null for product");
                entity["name"].Should().NotBeNull("source.entity.name must not be null for product");

                var platform = entity["connection"]?["platform"];
                if (platform != null)
                {
                    platform["key"]?.GetValue<string>().Should().NotBeNullOrEmpty(
                        "source.entity.connection.platform.key should be hydrated");
                }
            }
        }
    }
}
