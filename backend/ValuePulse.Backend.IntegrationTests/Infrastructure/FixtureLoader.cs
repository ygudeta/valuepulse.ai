using System.Text.Json;
using System.Text.Json.Nodes;

namespace ValuePulse.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// Loads test fixture JSON files from the <c>Fixtures/</c> folder.
/// Each fixture follows the schema: { "input": {...}, "invariants": {...} }
/// </summary>
public static class FixtureLoader
{
    private static readonly string FixturesRoot =
        Path.Combine(AppContext.BaseDirectory, "Fixtures");

    private static readonly JsonSerializerOptions Opts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Loads a fixture file and deserializes the <c>input</c> section as <typeparamref name="T"/>.
    /// </summary>
    public static T LoadInput<T>(string relativePath)
    {
        var node = LoadNode(relativePath);
        var inputNode = node["input"]
            ?? throw new InvalidOperationException($"Fixture '{relativePath}' missing 'input' key.");
        return inputNode.Deserialize<T>(Opts)
               ?? throw new InvalidOperationException($"Failed to deserialize 'input' in '{relativePath}'.");
    }

    /// <summary>
    /// Loads the <c>invariants</c> section of a fixture as a raw <see cref="JsonNode"/>.
    /// </summary>
    public static JsonNode? LoadInvariants(string relativePath)
    {
        var node = LoadNode(relativePath);
        return node["invariants"];
    }

    /// <summary>Loads the whole fixture JSON as a <see cref="JsonNode"/>.</summary>
    public static JsonNode LoadNode(string relativePath)
    {
        var fullPath = Path.Combine(FixturesRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Fixture not found: {fullPath}");

        var json = File.ReadAllText(fullPath);
        return JsonNode.Parse(json)
               ?? throw new InvalidOperationException($"Empty or invalid JSON in fixture '{relativePath}'.");
    }

    /// <summary>Reads the raw JSON string of a fixture file.</summary>
    public static string LoadRaw(string relativePath)
    {
        var fullPath = Path.Combine(FixturesRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        return File.ReadAllText(fullPath);
    }

    /// <summary>
    /// Saves test output alongside the fixture for later snapshot comparison.
    /// File written to <c>Snapshots/{relativePath}</c>.
    /// </summary>
    public static void SaveOutput(string relativePath, object data)
    {
        var snapshotRoot = Path.Combine(AppContext.BaseDirectory, "Snapshots");
        var fullPath = Path.Combine(snapshotRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(fullPath, json);
    }
}
