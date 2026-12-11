using System.Text.Json;
using System.Text.Json.Nodes;

namespace ValuePulse.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// Validates API response JSON against structural invariants defined
/// in fixture files or inline rules.
/// </summary>
public static class ContractValidator
{
    private static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Asserts the standard ValuePulse envelope shape:
    /// <code>{ "meta": { "type": "..." }, "data": ... }</code>
    /// </summary>
    public static JsonNode AssertEnvelope(string rawJson, string? expectedMetaType = null)
    {
        var node = JsonNode.Parse(rawJson)
                   ?? throw new AssertionException("Response body is null or empty JSON.");

        node["meta"].ShouldNotBeNull("Envelope missing 'meta' object.");
        var data = node["data"];
        data.ShouldNotBeNull("Envelope missing 'data' object.");

        if (expectedMetaType != null)
        {
            var type = node["meta"]!["type"]?.GetValue<string>();
            type.Should().Be(expectedMetaType, "meta.type mismatch");
        }

        return data!;
    }

    /// <summary>
    /// Asserts that <paramref name="data"/> can be deserialized to <typeparamref name="T"/>
    /// and that the resulting object is not null.
    /// </summary>
    public static T AssertShape<T>(JsonNode data)
    {
        var result = data.Deserialize<T>(Opts);
        result.Should().NotBeNull($"Could not deserialize data as {typeof(T).Name}");
        return result!;
    }

    /// <summary>
    /// Validates a response against invariants from a fixture file.
    /// The invariants section supports dot-path assertions like:
    /// <code>{ "data.name": "My Board", "meta.type": "document" }</code>
    /// </summary>
    public static void AssertInvariants(string rawJson, JsonNode? invariants)
    {
        if (invariants == null) return;

        var root = JsonNode.Parse(rawJson)!;

        foreach (var kv in invariants.AsObject())
        {
            var path = kv.Key;
            var expected = kv.Value?.ToString();
            var actual = GetNodeByPath(root, path)?.ToString();

            actual.Should().Be(expected,
                $"Invariant check failed for path '{path}'");
        }
    }

    /// <summary>
    /// Asserts that a board payload contains required top-level fields.
    /// </summary>
    public static void AssertBoardShape(JsonNode data)
    {
        data["name"].ShouldNotBeNull("Board missing 'name'");
        data["status"].ShouldNotBeNull("Board missing 'status'");
    }

    /// <summary>
    /// Navigates a dot-separated path through a <see cref="JsonNode"/> tree.
    /// </summary>
    private static JsonNode? GetNodeByPath(JsonNode root, string dotPath)
    {
        JsonNode? current = root;
        foreach (var segment in dotPath.Split('.'))
        {
            if (current == null) return null;
            current = current[segment];
        }
        return current;
    }
}

/// <summary>Simple fluent assertion shim to avoid a FluentAssertions transitive issue.</summary>
file static class FluentShims
{
    internal static void ShouldNotBeNull(this JsonNode? node, string because = "")
    {
        if (node == null) throw new AssertionException($"Expected non-null JsonNode. {because}");
    }
}

/// <summary>Assertion failure.</summary>
public sealed class AssertionException : Exception
{
    public AssertionException(string message) : base(message) { }
}
