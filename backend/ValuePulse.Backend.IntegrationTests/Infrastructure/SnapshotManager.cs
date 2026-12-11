using System.Text.Json;
using System.Text.Json.Nodes;

namespace ValuePulse.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// Manages snapshot files for "golden master" test comparisons.
///
/// Workflow:
/// 1. First run: <see cref="ApproveAsync"/> writes the snapshot file.
/// 2. Subsequent runs: <see cref="AssertMatchesAsync"/> compares against the saved snapshot.
/// 3. Update snapshots: delete the file or call <see cref="ApproveAsync"/> again.
/// </summary>
public class SnapshotManager
{
    private readonly string _snapshotRoot;

    private static readonly JsonSerializerOptions PrettyOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public SnapshotManager(string? snapshotRoot = null)
    {
        _snapshotRoot = snapshotRoot
            ?? Path.Combine(AppContext.BaseDirectory, "Snapshots");
        Directory.CreateDirectory(_snapshotRoot);
    }

    // ── Write ────────────────────────────────────────────────────────────────

    /// <summary>Saves <paramref name="data"/> as the approved snapshot.</summary>
    public async Task ApproveAsync(string name, object data)
    {
        var path = GetPath(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(data, PrettyOpts);
        await File.WriteAllTextAsync(path, json);
    }

    /// <summary>Saves raw JSON string as the approved snapshot.</summary>
    public async Task ApproveRawAsync(string name, string rawJson)
    {
        var path = GetPath(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Pretty-print before saving
        try
        {
            var node = JsonNode.Parse(rawJson);
            rawJson = node != null
                ? JsonSerializer.Serialize(node, PrettyOpts)
                : rawJson;
        }
        catch { /* leave raw */ }

        await File.WriteAllTextAsync(path, rawJson);
    }

    // ── Verify ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Asserts that <paramref name="data"/> matches the saved snapshot.
    /// If no snapshot exists the test is skipped (snapshot needs approval).
    /// </summary>
    public async Task AssertMatchesAsync(string name, object data)
    {
        var path = GetPath(name);
        if (!File.Exists(path))
        {
            // Auto-approve on first run so developer can review
            await ApproveAsync(name, data);
            return;
        }

        var expected = await File.ReadAllTextAsync(path);
        var actual   = JsonSerializer.Serialize(data, PrettyOpts);

        // Normalize before comparison
        expected = Normalize(expected);
        actual   = Normalize(actual);

        actual.Should().Be(expected, $"Snapshot '{name}' does not match. Delete the snapshot file to reset it.");
    }

    /// <summary>
    /// Returns the diff between the current data and the approved snapshot,
    /// or null if they match.
    /// </summary>
    public async Task<string?> GetDiffAsync(string name, object data)
    {
        var path = GetPath(name);
        if (!File.Exists(path)) return "(no snapshot on file)";

        var expected = Normalize(await File.ReadAllTextAsync(path));
        var actual   = Normalize(JsonSerializer.Serialize(data, PrettyOpts));

        if (expected == actual) return null;

        var expLines = expected.Split('\n');
        var actLines = actual.Split('\n');
        var diff = new System.Text.StringBuilder();

        int max = Math.Max(expLines.Length, actLines.Length);
        for (int i = 0; i < max; i++)
        {
            var e = i < expLines.Length ? expLines[i] : "(missing)";
            var a = i < actLines.Length ? actLines[i] : "(missing)";
            if (e != a) diff.AppendLine($"Line {i + 1}: expected [{e}] got [{a}]");
        }

        return diff.ToString();
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    public bool SnapshotExists(string name) => File.Exists(GetPath(name));

    private string GetPath(string name)
        => Path.Combine(_snapshotRoot, name.Replace('/', Path.DirectorySeparatorChar) + ".json");

    private static string Normalize(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            return node != null ? JsonSerializer.Serialize(node, PrettyOpts) : json;
        }
        catch { return json; }
    }
}
