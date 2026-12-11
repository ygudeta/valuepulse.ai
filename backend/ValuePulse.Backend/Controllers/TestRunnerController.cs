using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Dev-only controller that exposes the integration test suite via HTTP.
/// Uses its own request URL as base address so it works on any port.
/// 
/// Routes:
///   GET  /system/tests          – list all scenarios
///   POST /system/tests/run      – run one or all scenarios
///   GET  /system/tests/snapshot/{name}  – read a saved snapshot
///   POST /system/tests/snapshot/{name}  – approve/save snapshot
///   GET  /system/tests/snapshots        – list all saved snapshots
/// </summary>
[ApiController]
[Route("system/tests")]
public class TestRunnerController : ControllerBase
{
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<TestRunnerController> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Dictionary<string, TestScenarioResult> _lastResults = new();

    private static readonly string SnapshotsRoot =
        Path.Combine(Directory.GetCurrentDirectory(), "TestSnapshots");

    public TestRunnerController(
        IWebHostEnvironment env,
        ILogger<TestRunnerController> logger)
    {
        _env    = env;
        _logger = logger;
    }

    // ── List Scenarios ───────────────────────────────────────────────────────

    [HttpGet]
    public IActionResult ListScenarios()
    {
        if (!IsDevOrTest()) return Forbid();

        var scenarios = GetAllScenarios();

        return Ok(new
        {
            meta = new { type = "collection", count = scenarios.Count },
            data = scenarios.Select(s => new
            {
                s.Id, s.Name, s.Category, s.Description,
                LastResult = _lastResults.GetValueOrDefault(s.Id)
            })
        });
    }

    // ── Run Tests ────────────────────────────────────────────────────────────

    [HttpPost("run")]
    public async Task<IActionResult> RunTests([FromBody] RunTestsRequest request)
    {
        if (!IsDevOrTest()) return Forbid();

        var scenarios = GetAllScenarios();

        if (!string.IsNullOrEmpty(request?.ScenarioId))
            scenarios = scenarios.Where(s => s.Id == request.ScenarioId).ToList();
        if (request?.Category != null)
            scenarios = scenarios.Where(s => s.Category == request.Category).ToList();

        // Derive base URL from the current request so it works on any port
        var baseUrl = $"{Request.Scheme}://{Request.Host}";

        // Fetch a real product ID before running scenarios
        string? realProductId = null;
        try { realProductId = await FetchFirstProductIdAsync(baseUrl); }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not fetch products for test seeding"); }

        var results = new List<TestScenarioResult>();

        foreach (var scenario in scenarios)
        {
            var result = await RunScenarioAsync(scenario, baseUrl, realProductId);
            _lastResults[scenario.Id] = result;
            results.Add(result);
        }

        return Ok(new
        {
            meta = new
            {
                type      = "test-run",
                total     = results.Count,
                passed    = results.Count(r => r.Status == "passed"),
                failed    = results.Count(r => r.Status == "failed"),
                skipped   = results.Count(r => r.Status == "skipped"),
                duration  = results.Sum(r => r.DurationMs),
                productId = realProductId ?? "(none found)"
            },
            data = results
        });
    }

    // ── Snapshot Management ─────────────────────────────────────────────────

    [HttpGet("snapshot/{*name}")]
    public async Task<IActionResult> GetSnapshot(string name)
    {
        if (!IsDevOrTest()) return Forbid();
        var path = GetSnapshotPath(name);
        if (path == null) return BadRequest(InvalidSnapshotName);
        if (!System.IO.File.Exists(path)) return NotFound($"Snapshot '{name}' not found.");
        var content = await System.IO.File.ReadAllTextAsync(path);
        return Content(content, "application/json");
    }

    [HttpGet("snapshots")]
    public IActionResult ListSnapshots()
    {
        if (!IsDevOrTest()) return Forbid();
        Directory.CreateDirectory(SnapshotsRoot);
        var files = Directory.GetFiles(SnapshotsRoot, "*.json", SearchOption.AllDirectories)
            .Select(f => new
            {
                Name         = Path.GetRelativePath(SnapshotsRoot, f).Replace('\\', '/'),
                SizeBytes    = new FileInfo(f).Length,
                LastModified = new FileInfo(f).LastWriteTimeUtc
            })
            .OrderByDescending(f => f.LastModified)
            .ToList();
        return Ok(new { meta = new { count = files.Count }, data = files });
    }

    [HttpPost("snapshot/{*name}")]
    public async Task<IActionResult> ApproveSnapshot(string name, [FromBody] JsonElement body)
    {
        if (!IsDevOrTest()) return Forbid();
        var path = GetSnapshotPath(name);
        if (path == null) return BadRequest(InvalidSnapshotName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(body, JsonOpts);
        await System.IO.File.WriteAllTextAsync(path, json);
        return Ok(new { message = $"Snapshot '{name}' saved.", path });
    }

    [HttpDelete("snapshot/{*name}")]
    public IActionResult DeleteSnapshot(string name)
    {
        if (!IsDevOrTest()) return Forbid();
        var path = GetSnapshotPath(name);
        if (path == null) return BadRequest(InvalidSnapshotName);
        if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        return Ok(new { message = $"Snapshot '{name}' deleted." });
    }

    // ── Scenario Catalogue ──────────────────────────────────────────────────

    private static List<TestScenario> GetAllScenarios() =>
    [
        // BiController
        new("bi.list",           "BiController", "GET /bi returns collection envelope",       "/bi",             "GET"),
        new("bi.list.full",      "BiController", "GET /bi?widgets=true with full shapes",     "/bi?widgets=true","GET"),
        new("bi.create",         "BiController", "POST /bi creates board with real source",   "/bi",             "POST", UsesProduct: true),
        new("bi.create.filters", "BiController", "POST /bi persists globalFilterCandidates",  "/bi",             "POST"),
        new("bi.detail",         "BiController", "POST + GET /bi/{id} returns full shape",    null,              null, IsMultiStep: true, UsesProduct: true),

        // RepositoryController
        new("repo.list",         "Repository",   "GET /repository with real product",         null,              "GET", UsesProduct: true),
        new("repo.detail",       "Repository",   "GET /repository/{id} full shape",           null,              null, IsMultiStep: true, UsesProduct: true),

        // ExplorerController
        new("explorer.list",     "Explorer",     "GET /explorer returns collection",          "/explorer",       "GET"),
        new("explorer.create",   "Explorer",     "POST /explorer with real product source",   "/explorer",       "POST", UsesProduct: true),

        // Token Replacement (Unit)
        new("token.active",      "UnitTests",    "TokenReplacementHelper: active filter",     null, null, UnitTestDelegate: RunTokenActiveTest),
        new("token.inactive",    "UnitTests",    "TokenReplacementHelper: inactive filter",   null, null, UnitTestDelegate: RunTokenInactiveTest),
        new("token.injection",   "UnitTests",    "TokenReplacementHelper: SQL injection",     null, null, UnitTestDelegate: RunTokenInjectionTest),
    ];

    // ── Scenario Runner ─────────────────────────────────────────────────────

    private async Task<TestScenarioResult> RunScenarioAsync(
        TestScenario scenario, string baseUrl, string? productId)
    {
        var start = DateTimeOffset.UtcNow;
        int Elapsed() => (int)(DateTimeOffset.UtcNow - start).TotalMilliseconds;

        try
        {
            // ── Unit test delegate ──
            if (scenario.UnitTestDelegate != null)
            {
                var u = scenario.UnitTestDelegate();
                return new(scenario.Id, scenario.Name, scenario.Category,
                    u.Passed ? "passed" : "failed", u.Message, null, Elapsed());
            }

            // ── Multi-step scenarios ──
            if (scenario.IsMultiStep)
                return await RunMultiStepAsync(scenario, baseUrl, productId, Elapsed);

            // ── Standard HTTP scenarios ──
            if (scenario.HttpMethod == null || scenario.Url == null)
                return Skip(scenario, "No HTTP endpoint or delegate configured.");

            var url     = ResolveUrl(scenario.Url, productId, scenario.UsesProduct);
            var payload = ResolvePayload(scenario, productId);

            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            HttpResponseMessage response;
            if (scenario.HttpMethod == "POST")
            {
                var content = new StringContent(
                    JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");
                response = await http.PostAsync(url, content);
            }
            else
            {
                response = await http.GetAsync(url);
            }

            var body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                return Fail(scenario, $"HTTP {(int)response.StatusCode}: {Truncate(body, 300)}", Elapsed());

            // Shape validation for known scenarios
            var shapeError = ValidateResponseShape(scenario.Id, body, productId);
            if (shapeError != null)
                return Fail(scenario, $"Shape validation: {shapeError}", Elapsed());

            await TrySaveSnapshotAsync(scenario.Id, body);

            return new(scenario.Id, scenario.Name, scenario.Category,
                "passed", $"HTTP {(int)response.StatusCode}", Truncate(body, 500), Elapsed());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Test scenario {Id} threw", scenario.Id);
            return Fail(scenario, ex.Message, Elapsed());
        }
    }

    // ── Multi-step Scenarios ────────────────────────────────────────────────

    private async Task<TestScenarioResult> RunMultiStepAsync(
        TestScenario scenario, string baseUrl, string? productId, Func<int> elapsed)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        switch (scenario.Id)
        {
            case "bi.detail":
            {
                if (string.IsNullOrEmpty(productId))
                    return Skip(scenario, "No product available");

                // Step 1: Create board
                var createPayload = JsonSerializer.Serialize(new
                {
                    name    = "Shape Test Board",
                    status  = "Active",
                    widgets = Array.Empty<object>(),
                    sources = new[] { new { from = "product", entity = productId } }
                });
                var createRes = await http.PostAsync("/bi",
                    new StringContent(createPayload, System.Text.Encoding.UTF8, "application/json"));
                var createBody = await createRes.Content.ReadAsStringAsync();
                if (!createRes.IsSuccessStatusCode)
                    return Fail(scenario, $"Create step: HTTP {(int)createRes.StatusCode}", elapsed());

                var createdId = JsonNode.Parse(createBody)?["meta"]?["id"]?.ToString();
                if (string.IsNullOrEmpty(createdId))
                    return Fail(scenario, "Create step returned no id", elapsed());

                // Step 2: Get detail
                var getRes  = await http.GetAsync($"/bi/{createdId}");
                var getBody = await getRes.Content.ReadAsStringAsync();

                // Cleanup
                try { await http.DeleteAsync($"/bi/{createdId}"); } catch { }

                if (!getRes.IsSuccessStatusCode)
                    return Fail(scenario, $"Detail step: HTTP {(int)getRes.StatusCode}", elapsed());

                // Validate shape
                var detail = JsonNode.Parse(getBody)?["data"];
                if (detail == null) return Fail(scenario, "Detail response missing 'data'", elapsed());

                var errors = new List<string>();
                if (detail["name"] == null) errors.Add("name is null");
                if (detail["status"] == null) errors.Add("status is null");

                // Sources hydration check
                var srcs = detail["sources"];
                if (srcs is JsonArray srcArr && srcArr.Count > 0)
                {
                    var s = srcArr[0]!;
                    if (s["from"] == null) errors.Add("source.from is null");
                    if (s["platform"]?["key"] == null) errors.Add("source.platform.key is null");
                    if (s["platform"]?["label"] == null) errors.Add("source.platform.label is null");
                }

                if (errors.Count > 0)
                    return Fail(scenario, $"Shape errors: {string.Join("; ", errors)}", elapsed());

                await TrySaveSnapshotAsync(scenario.Id, getBody);
                return new(scenario.Id, scenario.Name, scenario.Category,
                    "passed", "Board created + detail shape validated", Truncate(getBody, 500), elapsed());
            }

            case "repo.detail":
            {
                if (string.IsNullOrEmpty(productId))
                    return Skip(scenario, "No product available");

                // Step 1: Get list
                var listRes  = await http.GetAsync($"/repository?from=product&entity={productId}");
                var listBody = await listRes.Content.ReadAsStringAsync();
                if (!listRes.IsSuccessStatusCode)
                    return Fail(scenario, $"List step: HTTP {(int)listRes.StatusCode}", elapsed());

                var items = JsonNode.Parse(listBody)?.AsArray();
                if (items == null || items.Count == 0)
                    return Skip(scenario, "No repositories found for product");

                var repoId = items[0]!["id"]?.ToString();
                if (string.IsNullOrEmpty(repoId))
                    return Fail(scenario, "First repository has no id", elapsed());

                // Step 2: Get detail
                var detailRes  = await http.GetAsync($"/repository/{repoId}");
                var detailBody = await detailRes.Content.ReadAsStringAsync();
                if (!detailRes.IsSuccessStatusCode)
                    return Fail(scenario, $"Detail step: HTTP {(int)detailRes.StatusCode}", elapsed());

                var repo = JsonNode.Parse(detailBody);
                var errs = new List<string>();
                if (repo?["id"] == null) errs.Add("id is null");
                if (repo?["name"] == null) errs.Add("name is null");
                if (repo?["type"] == null) errs.Add("type is null");

                if (errs.Count > 0)
                    return Fail(scenario, $"Shape errors: {string.Join("; ", errs)}", elapsed());

                await TrySaveSnapshotAsync(scenario.Id, detailBody);
                return new(scenario.Id, scenario.Name, scenario.Category,
                    "passed", "Repository detail shape validated", Truncate(detailBody, 500), elapsed());
            }

            default:
                return Skip(scenario, $"Multi-step handler not found for {scenario.Id}");
        }
    }

    // ── URL & Payload Resolution ────────────────────────────────────────────

    private static string ResolveUrl(string url, string? productId, bool usesProduct)
    {
        if (!usesProduct || string.IsNullOrEmpty(productId)) return url;

        // Inject real product ID into known URL patterns
        if (url.Contains("entity=1")) return url.Replace("entity=1", $"entity={productId}");
        if (url == "/repository") return $"/repository?from=product&entity={productId}";

        return url;
    }

    private static object? ResolvePayload(TestScenario scenario, string? productId)
    {
        if (!scenario.UsesProduct || string.IsNullOrEmpty(productId))
        {
            // Default static payloads for non-product scenarios
            return scenario.Id switch
            {
                "bi.create.filters" => new
                {
                    name = "Filter Board", status = "Active",
                    widgets = Array.Empty<object>(), sources = Array.Empty<object>(),
                    globalFilterCandidates = new[]
                    {
                        new { id = "f1", label = "Channel",
                              semanticTarget = new { tableId = "t1", tableName = "campaign",
                                                     columnName = "CHANNEL", dataType = "string" } }
                    }
                },
                _ => null
            };
        }

        // Payloads that use real product data
        return scenario.Id switch
        {
            "bi.create" => new
            {
                name    = "IntTest Board – Real Product",
                status  = "Active",
                widgets = Array.Empty<object>(),
                sources = new[] { new { from = "product", entity = productId } }
            },
            "explorer.create" => new
            {
                name         = "IntTest Query – Real Product",
                input        = "SELECT 1 AS test",
                sourceFrom   = "product",
                sourceEntity = productId,
                pinned       = false
            },
            _ => null
        };
    }

    // ── Shape Validation ────────────────────────────────────────────────────

    private static string? ValidateResponseShape(string scenarioId, string body, string? productId)
    {
        try
        {
            var root = JsonNode.Parse(body);
            if (root == null) return "Empty or invalid JSON";

            return scenarioId switch
            {
                "bi.list" or "bi.list.full" => ValidateBiList(root),
                "bi.create" => ValidateBiCreate(root),
                "bi.create.filters" => ValidateBiFilters(root),
                "repo.list" => ValidateRepoList(root),
                "explorer.list" => ValidateExplorerList(root),
                "explorer.create" => ValidateExplorerCreate(root),
                _ => null
            };
        }
        catch (Exception ex) { return $"Validation exception: {ex.Message}"; }
    }

    private static string? ValidateBiList(JsonNode root)
    {
        if (root["meta"]?["type"]?.ToString() != "collection") return "meta.type != collection";
        if (root["data"] == null) return "data is null";
        return null;
    }

    private static string? ValidateBiCreate(JsonNode root)
    {
        if (root["meta"]?["type"]?.ToString() != "document") return "meta.type != document";
        if (root["meta"]?["operation"]?.ToString() != "created") return "meta.operation != created";
        if (root["meta"]?["id"] == null) return "meta.id is null";
        var data = root["data"];
        if (data?["name"] == null) return "data.name is null";
        if (data?["status"] == null) return "data.status is null";
        return null;
    }

    private static string? ValidateBiFilters(JsonNode root)
    {
        var baseErr = ValidateBiCreate(root);
        if (baseErr != null) return baseErr;
        var filters = root["data"]?["globalFilterCandidates"]?.AsArray();
        if (filters == null || filters.Count == 0) return "globalFilterCandidates missing or empty";
        var first = filters[0]!;
        if (first["label"] == null) return "filter.label is null";
        if (first["semanticTarget"]?["columnName"] == null) return "filter.semanticTarget.columnName is null";
        return null;
    }

    private static string? ValidateRepoList(JsonNode root)
    {
        if (root is not JsonArray arr) return "Expected array response";
        if (arr.Count == 0) return null; // empty is ok
        var first = arr[0]!;
        if (first["id"] == null) return "repo.id is null";
        if (first["name"] == null) return "repo.name is null";
        if (first["type"] == null) return "repo.type is null";
        if (first["platform"]?["key"] == null) return "repo.platform.key is null";
        if (first["platform"]?["label"] == null) return "repo.platform.label is null";
        return null;
    }

    private static string? ValidateExplorerList(JsonNode root)
    {
        if (root["meta"] == null) return "meta is null";
        if (root["data"] == null) return "data is null";
        return null;
    }

    private static string? ValidateExplorerCreate(JsonNode root)
    {
        var id = root["id"] ?? root["data"]?["id"];
        if (id == null) return "Created explorer query has no id";
        return null;
    }

    // ── Built-in Unit Tests ─────────────────────────────────────────────────

    private static UnitTestResult RunTokenActiveTest()
    {
        try
        {
            const string template = "WHERE ({{CHANNEL_ACTIVE}} = 0 OR channel IN ({{CHANNEL_VALUES}}))";
            var result = ValuePulse.Backend.Services.TokenReplacementHelper.HydrateTokens(
                template, new() { ["CHANNEL"] = ["Email"] });
            if (result.Contains("1") && result.Contains("'Email'"))
                return new(true, "Active filter token replaced correctly");
            return new(false, $"Unexpected output: {result}");
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    private static UnitTestResult RunTokenInactiveTest()
    {
        try
        {
            const string template = "WHERE ({{X_ACTIVE}} = 0 OR x IN ({{X_VALUES}}))";
            var result = ValuePulse.Backend.Services.TokenReplacementHelper.HydrateTokens(template, new());
            if (result.Contains("0") && !result.Contains("{{"))
                return new(true, "Inactive filter replaced correctly");
            return new(false, $"Unexpected output: {result}");
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    private static UnitTestResult RunTokenInjectionTest()
    {
        try
        {
            const string template = "WHERE ({{N_ACTIVE}} = 0 OR n IN ({{N_VALUES}}))";
            var result = ValuePulse.Backend.Services.TokenReplacementHelper.HydrateTokens(
                template, new() { ["N"] = ["O'Reilly"] });
            if (result.Contains("O''Reilly"))
                return new(true, "SQL injection character escaped");
            return new(false, $"Single quote not escaped in: {result}");
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static async Task<string?> FetchFirstProductIdAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var res  = await http.GetAsync("/products");
        if (!res.IsSuccessStatusCode) return null;
        var body = await res.Content.ReadAsStringAsync();
        var node = JsonNode.Parse(body);
        var data = node?["data"]?.AsArray();
        return data?.FirstOrDefault()?["id"]?.ToString();
    }

    private async Task TrySaveSnapshotAsync(string id, string body)
    {
        try
        {
            var path = GetSnapshotPath(id);
            if (path == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await System.IO.File.WriteAllTextAsync(path, body);
        }
        catch { /* non-fatal */ }
    }

    private const string InvalidSnapshotName = "Snapshot names use letters, digits, '.', '_', '-' and '/' only.";

    // the name comes from the URL: only plain '/'-separated segments (no '..'), and the resolved file must stay
    // inside TestSnapshots, so a request can't read, write or delete files elsewhere (path traversal)
    private static readonly Regex SnapshotName = new(@"^(?!.*\.\.)[A-Za-z0-9_.\-]+(/[A-Za-z0-9_.\-]+)*$", RegexOptions.Compiled);

    private static string? GetSnapshotPath(string? name)
    {
        if (name == null || name.Length > 200) return null;
        if (!SnapshotName.IsMatch(name)) return null;
        var root = Path.GetFullPath(SnapshotsRoot) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar) + ".json"));
        return full.StartsWith(root, StringComparison.Ordinal) ? full : null;
    }

    private bool IsDevOrTest()
        => _env.IsDevelopment() || _env.EnvironmentName == "Testing";

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "...";

    private static TestScenarioResult Skip(TestScenario s, string reason) =>
        new(s.Id, s.Name, s.Category, "skipped", reason, null, 0);

    private static TestScenarioResult Fail(TestScenario s, string reason, int ms) =>
        new(s.Id, s.Name, s.Category, "failed", reason, null, ms);
}

// ── Request / Response Models ────────────────────────────────────────────────

public record RunTestsRequest(string? ScenarioId = null, string? Category = null);

public record TestScenario(
    string Id,
    string Category,
    string Description,
    string? Url,
    string? HttpMethod,
    bool UsesProduct = false,
    bool IsMultiStep = false,
    Func<UnitTestResult>? UnitTestDelegate = null)
{
    public string Name => Id;
}

public record TestScenarioResult(
    string Id,
    string Name,
    string Category,
    string Status,
    string? Message,
    string? ResponsePreview,
    int DurationMs);

public record UnitTestResult(bool Passed, string Message);
