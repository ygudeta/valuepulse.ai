using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.API.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// The ontology as an MCP server (Streamable HTTP, JSON responses): outside agents list products, read an ontology,
/// read rows, ask questions, run DecisionIQ scenarios and request actions — as the signed-in user, through the same
/// permission checks, masking and approvals as the app. Nothing here bypasses governance: an action request still waits
/// for an owner's approval.
/// </summary>
[ApiController]
[Authorize]
public sealed partial class OntologyMcpController : ControllerBase
{
    private const string Protocol = "2025-06-18";
    private readonly IResourceAccessEvaluator _access;
    private readonly IOntologyGraphExplorerService _data;
    private readonly OntologyActionService _actions;
    private readonly DecisionIqService _diq;
    private readonly ArangoGraphService _arango;
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;

    public OntologyMcpController(IResourceAccessEvaluator access, IOntologyGraphExplorerService data, OntologyActionService actions,
        DecisionIqService diq, ArangoGraphService arango, AppDbContext db, ICurrentUserContext user)
    {
        _access = access; _data = data; _actions = actions; _diq = diq; _arango = arango; _db = db; _user = user;
    }

    private static JsonObject Schema(params (string Name, string Type, string Description, bool Required)[] props) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject(props.Select(p => new KeyValuePair<string, JsonNode?>(p.Name, new JsonObject
        {
            ["type"] = p.Type.Contains('|') ? new JsonArray(p.Type.Split('|').Select(t => (JsonNode)JsonValue.Create(t)!).ToArray()) : JsonValue.Create(p.Type),
            ["description"] = p.Description,
        }))),
        ["required"] = new JsonArray(props.Where(p => p.Required).Select(p => (JsonNode)JsonValue.Create(p.Name)!).ToArray()),
    };

    // declared before Tools: static fields initialise in order
    private static readonly (string, string, string, bool) WorkItemProp = ("work_item", "integer", "CollabIQ message id of the work item to link it to", false);

    private static readonly (string Name, string Description, JsonObject Schema)[] Tools = OntologyTools()
        .Concat(WorkMcpTools.Definitions.Concat(WorkMcpTools.ReportDefinitions).Select(d => (d.Name, d.Description, Schema(d.Props))))
        .Concat(VaultTools())
        .Concat(AgentToolCatalogue.New).ToArray();

    /// <summary>Every tool of the endpoint (the one catalogue behind /mcp and /api/agent-tools).</summary>
    public static IEnumerable<(string Name, string Description, JsonObject Schema)> AllTools => Tools.Concat(DrawingTools).Concat(WikiOrganiseTools);

    // no tool returns a value, so a value never enters a model conversation through ValuePulse
    private static (string Name, string Description, JsonObject Schema)[] VaultTools() => new (string, string, JsonObject)[]
    {
        ("list_secrets", "Vault secrets you have been granted: name, description, what for and until when. Values are never returned here; your code fetches them at run time with POST /vault/fetch and its API token.", Schema()),
        ("request_secret_access", "Ask a vault secret's owner for access. It waits for their approval; a waiting request cannot be changed.",
            Schema(("name", "string", "The secret's name", true), ("purpose", "string", "What it is for", true), ("hours", "integer", "For how many hours", true))),
    };

    private static (string Name, string Description, JsonObject Schema)[] OntologyTools() => new (string, string, JsonObject)[]
    {
        ("list_products", "Data products (360) you can read, with whether their ontology is certified.", Schema()),
        ("describe_ontology", "A product's ontology: entities with their attributes (owners-only ones marked), relationships with their join columns, and the actions you can request.",
            Schema(("product_id", "integer", "Product id from list_products", true))),
        ("get_rows", "Rows of one entity as the source has them (values you may not see are masked).",
            Schema(("product_id", "integer", "Product id", true), ("entity", "string", "Entity key or name from describe_ontology", true), ("limit", "integer", "Rows to return (1-200, default 20)", false))),
        ("ask", "Answer a business question over the ontology: the path traced, real counts from the source, a ranking for 'which X have the most Y', the bottom line and the SQL that ran.",
            Schema(("product_id", "integer", "Product id", true), ("question", "string", "The question in plain words", true), ("entity", "string", "Optional entity to start from", false))),
        ("list_scenarios", "DecisionIQ optimisation scenarios on a product, with their last result.",
            Schema(("product_id", "integer", "Product id", true))),
        ("run_scenario", "Run a DecisionIQ scenario (LP/MIP) and return its plan's KPIs against doing nothing.",
            Schema(("product_id", "integer", "Product id", true), ("scenario", "string", "Scenario key from list_scenarios", true))),
        ("request_action", "Request a governed change to one row (e.g. ground an aircraft). It waits for the product owner's approval unless the action needs none.",
            Schema(("product_id", "integer", "Product id", true), ("action", "string", "Action id from describe_ontology", true), ("key", "string", "Value of the row's key column", true),
                ("values", "object", "New values by column name", true), ("reason", "string", "Why (shown to the approver)", false))),
        ("create_dashboard", "Create a PulseBI dashboard owned by you, private to you, from a question (answered like 'ask'; its result becomes widgets) or from a widgets list. Give either question or widgets. Returns its id and a link. Sharing it with the company (share) never happens here: the dashboard stays private and a pending item is returned for the owner to approve in the app.",
            With(Schema(("product_id", "integer", "Product id from list_products (you need permission to query it)", true), ("name", "string", "Dashboard name (at most 120 characters)", true),
                ("question", "string", "A business question to answer and turn into widgets", false),
                ("widgets", "array", "Widgets (1-20), each {title, sql, chart_type: table|bar|line|pie|area|scatter|kpi|map, x, y: [columns], series}. sql is one read-only SELECT on the product's data.", false),
                ("share", "string", "'view' or 'ai' to ask for company-wide access. Needs the owner's approval in the app; the dashboard is created private meanwhile.", false)),
                ("widgets", "items", WidgetItem()), ("share", "enum", Enum("view", "ai")))),
        ("create_document", "Create a WorkIQ document. From an answer: a file (docx, xlsx or pptx) in your own drive (PulseIQ / Documents, Spreadsheets or Presentations); sharing it (share_with) never happens here, the file stays private and a pending item is returned for you to approve in the app. AI agents can instead send markdown: the document is written in your team's folder. Give answer or markdown. Returns its id and a link.",
            With(Schema(("title", "string", "Document title (at most 150 characters)", true), ("answer", "string|object", "The answer: text, or the result of 'ask' (answer, highlights, ranking) or {columns, rows}", false),
                ("markdown", "string", "AI agents only: content in markdown (instead of answer)", false),
                ("format", "string", "docx (default), xlsx or pptx (with answer)", false), ("product_id", "integer", "The product the answer came from (checked against your permissions and recorded as the file's source)", false),
                ("share_with", "object", "Ask to share: {person_id: 12, role} or {team: '<team key>', role}; role is viewer, commenter or editor. Needs approval in the app.", false), WorkItemProp),
                ("format", "enum", Enum("docx", "xlsx", "pptx")))),
        ("create_deck", "AI agents only: write a slide deck from markdown, in your team's folder. A line containing only --- starts a new slide; the first heading of a part is its title.",
            Schema(("title", "string", "Deck title", true), ("markdown", "string", "Slides in markdown", true), WorkItemProp)),
        ("create_wiki_page", "AI agents only: write a wiki page from markdown, in your team's wiki space.",
            Schema(("title", "string", "Page title", true), ("markdown", "string", "Content in markdown", true), ("parent_id", "integer", "Parent page in the team space", false), WorkItemProp)),
        ("update_document", "AI agents only: replace the content of a document, deck or wiki page you can edit. Send the version you changed; an older one is refused.",
            Schema(("kind", "string", "document, deck or wiki_page", true), ("id", "string", "Id from the create tool", true), ("version", "integer", "Current version", true),
                ("markdown", "string", "The new content in markdown", true), ("title", "string", "New title", false), WorkItemProp)),
        ("create_scenario", "Save a DecisionIQ scenario (a draft only you see) on a product, like the app's Save. Returns its key; run it with run_scenario. Sharing or publishing a run is not possible through MCP.",
            Schema(("product_id", "integer", "Product id (you need permission to query it)", true), ("template", "string", "Template id from the product's DecisionIQ workspace", true),
                ("name", "string", "Scenario name (at most 120 characters)", true), ("description", "string", "What it decides", false),
                ("parameters", "object", "Template parameters by name", false))),
    };

    private static readonly HashSet<string> ContentTools = new() { "create_document", "create_deck", "create_wiki_page", "update_document" };

    /// <summary>create_document serves two callers: an answer becomes a file in your drive; markdown (AI agents) goes to the team folder.</summary>
    public static bool IsAgentDocument(JsonElement args) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty("markdown", out _) && !args.TryGetProperty("answer", out _);

    private static JsonArray Enum(params string[] values) => new(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());

    private static JsonObject WidgetItem() => new()
    {
        ["type"] = "object",
        ["required"] = new JsonArray("sql"),
        ["properties"] = new JsonObject
        {
            ["title"] = new JsonObject { ["type"] = "string" },
            ["sql"] = new JsonObject { ["type"] = "string", ["description"] = "One read-only SELECT" },
            ["chart_type"] = new JsonObject { ["type"] = "string", ["enum"] = Enum("table", "bar", "line", "pie", "area", "scatter", "kpi", "map") },
            ["x"] = new JsonObject { ["type"] = "string" },
            ["y"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
            ["series"] = new JsonObject { ["type"] = "string" },
        },
    };

    /// <summary>Adds a key (enum, items ...) to one property of a schema.</summary>
    private static JsonObject With(JsonObject schema, params (string Prop, string Key, JsonNode Value)[] extras)
    {
        foreach (var (prop, key, value) in extras)
            if (schema["properties"]?[prop] is JsonObject o) o[key] = value;
        return schema;
    }

    /// <summary>The app page where the owner approves or rejects sharing an MCP client asked for.</summary>
    public const string ApprovalPath = "/approvals/sharing";

    /// <summary>The app's path to an item (the web app adds its own address).</summary>
    public static string UrlFor(string kind, string id, string? extra = null) => kind switch
    {
        "dashboard" => $"/bi/{id}",
        "document" => $"/workiq/file/{id}",
        "scenario" => $"/decisioniq/{extra}/{id}",
        _ => "/",
    };

    private string AppUrl(string path) => (HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Mcp:AppBaseUrl"]?.TrimEnd('/') ?? "") + path;

    [HttpPost("/mcp")]
    public async Task<IActionResult> Post([FromBody] JsonElement body, CancellationToken ct)
    {
        if (body.ValueKind == JsonValueKind.Array)
        {
            var results = new JsonArray();
            foreach (var m in body.EnumerateArray())
                if (await HandleAsync(m, ct) is { } r) results.Add(r);
            return results.Count == 0 ? Accepted() : Content(results.ToJsonString(), "application/json");
        }
        var single = await HandleAsync(body, ct);
        return single == null ? Accepted() : Content(single.ToJsonString(), "application/json");
    }

    /// <summary>Plain GET: a description, so a person who opens the URL sees what it is.</summary>
    [HttpGet("/mcp")]
    public IActionResult Get() => Ok(new { name = "ValuePulse ontology", protocol = Protocol, transport = "streamable-http (POST JSON-RPC)",
        tools = Tools.Concat(DrawingTools).Concat(WikiOrganiseTools).Select(t => t.Name).Where(n => !AgentToolCatalogue.IsNew(n)),
        // the cross-module tools (catalogue, queries, dashboards, documents, channels); tools/list returns all of them
        crossModuleTools = AgentToolCatalogue.New.Select(t => t.Name), reference = "/developers/agent-tools" });

    private async Task<JsonNode?> HandleAsync(JsonElement msg, CancellationToken ct)
    {
        var id = msg.TryGetProperty("id", out var idEl) ? JsonNode.Parse(idEl.GetRawText()) : null;
        var method = msg.TryGetProperty("method", out var m) ? m.GetString() : null;
        // only a tool call is something an agent did; the rest of the protocol leaves no row of its own
        if (ValuePulse.Backend.API.Services.ResourceGrants.AgentActionScope.Current is { } audit) audit.Skip = !IsAction(method);
        if (id == null) return null; // notification (notifications/initialized ...)
        try
        {
            JsonNode result = method switch
            {
                "initialize" => new JsonObject
                {
                    ["protocolVersion"] = Protocol,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = "valuepulse-ontology", ["version"] = "1.0" },
                    ["instructions"] = "Start with list_products, then describe_ontology. Use ask for questions (it returns real counts and the SQL), get_rows for rows, run_scenario for optimisation, request_action for changes (they need approval). To build: create_dashboard, create_document, create_scenario act as you and create private items; asking to share returns a pending item you approve in the app.",
                },
                "ping" => new JsonObject(),
                "tools/list" => new JsonObject
                {
                    ["tools"] = new JsonArray(Tools.Concat(DrawingTools).Concat(WikiOrganiseTools).Select(t => (JsonNode)new JsonObject
                    {
                        ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema.DeepClone(),
                    }).ToArray()),
                },
                "tools/call" => await CallAsync(msg.GetProperty("params"), ct),
                _ => throw new McpError(-32601, $"Method not found: {method}"),
            };
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
        }
        catch (McpError e)
        {
            if (IsAction(method)) ValuePulse.Backend.API.Services.ResourceGrants.AgentActionScope.Current?.MarkLast("failed");
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = e.Code, ["message"] = e.Message } };
        }
    }

    public static bool IsAction(string? method) => method == "tools/call";

    private sealed class McpError(int code, string message) : Exception(message) { public int Code { get; } = code; }

    /// <summary>A tool result: the JSON as text (and structured), or an error the agent can read.</summary>
    private static JsonObject Result(object value, bool isError = false)
    {
        var json = JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = json }),
            ["isError"] = isError,
        };
    }

    // ---- build tools (create_dashboard, create_document) ----

    private bool IsManager => JwtScopeClaims.HasScope(User, "roles", "rolePermissionUpdate");

    private Task AuditAsync(string kind, string resourceId, string action, string detail, CancellationToken ct) =>
        HttpContext.RequestServices.GetRequiredService<AccessEventLog>()
            .WriteAsync(_user.CompanyId, kind, resourceId, _user.UserId, action, true, "mcp", detail: detail, collapse: false, ct: ct);

    private void RequireScope(string module, string permission, string what)
    {
        if (!JwtScopeClaims.HasScope(User, module, permission))
            throw new UnauthorizedAccessException($"Your role doesn't allow {what}. Ask an admin to update your role.");
    }

    private static long ProductIdOf(JsonElement args, bool required)
    {
        if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("product_id", out var v)
            && (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) || v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out n))) return n;
        return required ? throw new McpError(-32602, "product_id is required.") : 0;
    }

    /// <summary>Entity and column names the caller may not see (owners-only), so nothing built on them can carry their values.</summary>
    private async Task<List<string>> OwnersOnlyNamesAsync(long productId)
    {
        if (IsManager) return new();
        var o = await _arango.GetOntologyByProductIdAsync(productId.ToString());
        var names = new List<string>();
        foreach (var e in o?.Content?.Entities ?? new())
        {
            if (e.Access == "owners") names.Add(e.Name);
            foreach (var a in e.KeyAttributes ?? new()) if (a.Access == "owners") { names.Add(a.Name); names.Add(a.Column); }
        }
        return names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
    }

    private static string? ErrorText(IActionResult r) => r switch
    {
        ObjectResult { Value: string s } => s,
        ObjectResult { Value: { } v } => JsonSerializer.SerializeToNode(v, new JsonSerializerOptions(JsonSerializerDefaults.Web))?["message"]?.GetValue<string>(),
        _ => null,
    };

    /// <summary>The tables a widget may read: those the product's ontology maps, without owners-only entities' tables for others.</summary>
    private async Task<McpWidgetSql.Scope> WidgetScopeAsync(long productId)
    {
        var entities = (await _arango.GetOntologyByProductIdAsync(productId.ToString()))?.Content?.Entities ?? new();
        static IEnumerable<string> Keys(IEnumerable<ValuePulse.Backend.Models.Graph.Semantic.BusinessEntity> of) =>
            of.SelectMany(e => e.MappedTableIds ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Split('/').Last());
        var keys = Keys(entities).Except(IsManager ? Enumerable.Empty<string>() : Keys(entities.Where(e => e.Access == "owners")));
        var tables = new List<string>();
        var columns = new List<string>();
        foreach (var key in keys.Distinct())
        {
            var t = await _arango.GetVertexByKeyAsync<ValuePulse.Backend.Models.Graph.TableVertex>("Table", key);
            if ((t?.FullName ?? t?.Name) is not { Length: > 0 } name) continue;
            tables.Add(name);
            // the real columns: "table.name" must be one of them for a caller who may not see everything. A table
            // whose columns can't be read adds none, which refuses table.name on it (fail closed)
            if (!IsManager)
                try { columns.AddRange((await _arango.GetColumnsForTable($"Table/{key}")).Select(c => c.Name).Where(c => !string.IsNullOrEmpty(c))); }
                catch (Exception) { /* none known: refused */ }
        }
        return new McpWidgetSql.Scope(tables, IsManager, columns);
    }

    private async Task<JsonObject> CreateDashboardAsync(JsonElement args, CancellationToken ct)
    {
        var pid = ProductIdOf(args, true);
        if (!await _access.HasProductPermissionAsync(pid, "productQuery", User, ct)) throw new UnauthorizedAccessException("You don't have permission to do this on that product.");
        RequireScope("bi", "biBoardCreate", "creating dashboards");
        var name = McpBuildInputs.Required(args, "name", 120);
        var share = McpBuildInputs.ShareLevel(args);
        var hasWidgets = args.TryGetProperty("widgets", out var w) && w.ValueKind != JsonValueKind.Null;
        var question = args.TryGetProperty("question", out var q) && q.ValueKind == JsonValueKind.String ? q.GetString()?.Trim() : null;
        if (hasWidgets == !string.IsNullOrEmpty(question)) throw new McpInputException("Give either a question or a widgets list (not both, not neither).");

        List<ValuePulse.Backend.API.Hubs.Mapper.AnswerWidgetDto> widgets;
        if (hasWidgets) widgets = McpBuildInputs.Widgets(args, await OwnersOnlyNamesAsync(pid), await WidgetScopeAsync(pid));
        else
        {
            // the same engine as 'ask': its queries already follow the product's masking
            var r = await _data.InvestigateAsync(pid.ToString(), new InvestigationRequest { Question = question!, Entity = "" }, ct);
            widgets = new();
            if (!string.IsNullOrWhiteSpace(r.Ranking?.Sql))
            {
                // the ranking query returns the ranked rows' columns plus rank_value: find the column that labels a row
                var first = r.Ranking.Rows.FirstOrDefault();
                var nameCol = first?.Fields?.Where(kv => kv.Value is string s && s.Length > 1 && (first.Name ?? "").Contains(s, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(kv => ((string)kv.Value).Length).Select(kv => kv.Key).FirstOrDefault();
                widgets = McpBuildInputs.RankingWidgets(r.Ranking.Sql, nameCol, r.Ranking.Label ?? r.Headline ?? "Ranking");
            }
            else
                foreach (var s in r.Steps.Where(s => !string.IsNullOrWhiteSpace(s.Sql)).Take(3))
                    widgets.Add(new() { Title = s.EntityName ?? "Result", Sql = s.Sql, ChartType = "table" });
            if (widgets.Count == 0) throw new McpInputException(r.Error ?? "The question could not be turned into a query on this product. Try a more specific question or pass widgets.");
        }

        var bi = ActivatorUtilities.CreateInstance<BiController>(HttpContext.RequestServices);
        bi.ControllerContext = ControllerContext;
        var res = await bi.AddFromAnswer(new BiController.FromAnswerInput { ProductId = pid, Name = name, Widgets = widgets });
        if (res is not OkObjectResult { Value: { } created }) throw new McpInputException(ErrorText(res) ?? "The dashboard could not be created.");
        var data = JsonSerializer.SerializeToNode(created, new JsonSerializerOptions(JsonSerializerDefaults.Web))?["data"];
        var id = data?["id"]?.GetValue<string>() ?? throw new McpInputException("The dashboard could not be created.");
        // private to the caller: a dashboard nobody restricted is open to every role with dashboard access, so it gets
        // a grant naming only its owner. If that fails the dashboard is removed: nothing half-private is left behind.
        await RestrictToOwnerAsync(id, ct);
        await AuditAsync("bi_board", id, "mcp.create_dashboard.created", McpBuildInputs.AuditDetail(pid.ToString(), name, $"id={id}; widgets={widgets.Count}"), ct);
        var url = AppUrl(UrlFor("dashboard", id));
        var ignored = McpBuildInputs.Ignored("create_dashboard", args);
        return await CreatedOrPendingAsync("dashboard_share", id, name, pid, share == null ? null : new() { ["level"] = share },
            new() { ["id"] = id, ["name"] = name, ["url"] = url, ["widgets"] = WidgetSummary(widgets) },
            $"The dashboard was created and is private to you. Sharing it with the company ({share}) waits for your approval in the app (Approvals).", ignored, ct);
    }

    /// <summary>The widgets as created: title, chart and axes (the SQL stays in the app).</summary>
    public static List<Dictionary<string, object?>> WidgetSummary(IEnumerable<ValuePulse.Backend.API.Hubs.Mapper.AnswerWidgetDto> widgets) =>
        widgets.Select(w => new Dictionary<string, object?> { ["title"] = w.Title, ["chart_type"] = w.ChartType, ["x"] = w.X, ["y"] = w.Y, ["series"] = w.Series }).ToList();

    /// <summary>The grant that keeps an MCP-made dashboard private: its owner only (the owner keeps every right anyway).</summary>
    public static ValuePulse.Backend.Models.API.Governance.ResourceGrantWritePayload OwnerOnlyGrant(long userId) => new()
    {
        Name = "Private (made through MCP)",
        Note = "Keeps the dashboard private to its owner until sharing is approved in the app.",
        Permissions = new() { "biBoardDetailsRead" },
        Principals = new() { new() { From = "user", Entity = userId.ToString() } },
    };

    private async Task RestrictToOwnerAsync(string boardId, CancellationToken ct)
    {
        try
        {
            var grants = HttpContext.RequestServices.GetService<IResourceGrantService>()
                         ?? throw new InvalidOperationException("Dashboard access can't be set here.");
            await grants.CreateAsync(ResourceGrantKinds.BiBoard, boardId, OwnerOnlyGrant(_user.UserId), User, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            try { await HttpContext.RequestServices.GetRequiredService<ArangoGraphService>().DeleteBoardAsync(boardId); } catch { /* reported below */ }
            throw new McpInputException("The dashboard could not be made private to you, so it was not kept. Nothing was shared.");
        }
    }

    /// <summary>
    /// Where a build tool ends. With no share asked for the item is simply created; with one, only a pending record is
    /// stored (the item stays private) and the result points to the approval. Nothing here applies a share.
    /// </summary>
    private async Task<JsonObject> CreatedOrPendingAsync(string kind, string id, string name, long pid, Dictionary<string, string>? change,
        Dictionary<string, object?> fields, string message, IReadOnlyCollection<string> ignored, CancellationToken ct)
    {
        if (ignored.Count > 0) fields["ignoredArguments"] = ignored;
        if (change == null) { fields["status"] = "created"; return Result(fields); }
        var approvals = HttpContext.RequestServices.GetRequiredService<McpApprovalService>();
        var pending = await approvals.CreateAsync(kind, id, name, pid > 0 ? pid.ToString() : null, change, ct);
        // url: where the owner approves it (the contract's pending shape); the new item's own link stays as itemUrl
        if (fields.TryGetValue("url", out var itemUrl)) fields["itemUrl"] = itemUrl;
        fields["status"] = "pending"; fields["approvalId"] = pending.Key; fields["url"] = AppUrl(ApprovalPath);
        fields["approvalUrl"] = AppUrl("/approvals");
        fields["expiresAt"] = pending.ExpiresAt; fields["message"] = message;
        return Result(fields);
    }

    private async Task<JsonObject> CreateDocumentAsync(JsonElement args, CancellationToken ct)
    {
        var title = McpBuildInputs.Required(args, "title", 150);
        var format = McpBuildInputs.Format(args);
        var answer = McpBuildInputs.Answer(args);
        var shareWith = McpBuildInputs.ShareWith(args);
        var pid = ProductIdOf(args, false);
        RequireScope("workiq", "workiqFileCreate", "creating WorkIQ files");
        if (shareWith != null) RequireScope("workiq", "workiqFileShare", "sharing files with people");
        var doc = McpBuildInputs.Document(title, format, answer);
        if (pid > 0)
        {
            if (!await _access.HasProductPermissionAsync(pid, "productQuery", User, ct)) throw new UnauthorizedAccessException("You don't have permission to do this on that product.");
            var hit = McpBuildInputs.FirstBlocked(McpBuildInputs.AllText(answer), await OwnersOnlyNamesAsync(pid));
            if (hit != null) throw new McpInputException($"The answer mentions '{hit}', which only the product's owners may see. Nothing was created.");
            doc.Lineage.Add(new WorkLineage { Kind = "product", Id = pid.ToString() });
        }
        var work = ActivatorUtilities.CreateInstance<WorkController>(HttpContext.RequestServices);
        work.ControllerContext = ControllerContext;
        var res = await work.Save(new WorkController.FileInput { Doc = doc, Format = format }, ct);
        if (res is not OkObjectResult { Value: WorkIqFileDto file }) throw new McpInputException(ErrorText(res) ?? "The document could not be created.");
        var id = file.Id.ToString();
        await AuditAsync("workiq_file", id, "mcp.create_document.created", McpBuildInputs.AuditDetail(pid > 0 ? pid.ToString() : null, file.Name, $"id={id}; format={format}"), ct);
        var url = AppUrl(UrlFor("document", id));
        var ignored = McpBuildInputs.Ignored("create_document", args);
        return await CreatedOrPendingAsync("document_share", id, file.Name, pid, shareWith, new() { ["id"] = id, ["name"] = file.Name, ["url"] = url },
            "The file was created in your own drive and is private. Sharing it waits for your approval in the app (Approvals).", ignored, ct);
    }

    private async Task<JsonObject> CreateScenarioAsync(JsonElement args, CancellationToken ct)
    {
        // the app's checks: its workspace needs productOntologyRead, saving needs productQuery
        var pid = ProductIdOf(args, true);
        foreach (var perm in new[] { "productOntologyRead", "productQuery" })
            if (!await _access.HasProductPermissionAsync(pid, perm, User, ct))
                throw new UnauthorizedAccessException("You don't have permission to do this on that product.");
        var (template, sname, description, parameters) = McpBuildInputs.Scenario(args);
        // the app's Save sends the bindings suggested from the ontology; without them a scenario can't run
        var workspace = await _diq.GetWorkspaceAsync(pid, ct, IsManager);
        var saved = await _diq.SaveScenarioAsync(pid, null, new ScenarioSaveRequest { Name = sname, Template = template, Description = description, Params = parameters, Bindings = McpBuildInputs.SuggestedBindings(workspace, template), PrivateDraft = true }, ct);
        // DecisionIQ's own check on the saved scenario (the caller must be able to run it, as its owner);
        // when it fails the scenario is removed again and nothing is left behind
        try { await _diq.RequireAsync(pid, saved.Key, ScenarioAccess.Run, IsManager, ct); }
        catch (DecisionIqException) { await _diq.DeleteScenarioAsync(pid, saved.Key, ct); throw; }
        await AuditAsync("decisioniq_scenario", saved.Key, "mcp.create_scenario.created", McpBuildInputs.AuditDetail(pid.ToString(), sname, $"id={saved.Key}"), ct);
        return Result(new
        {
            key = saved.Key, name = sname, template, status = "created", url = AppUrl(UrlFor("scenario", saved.Key, pid.ToString())),
            ignoredArguments = McpBuildInputs.Ignored("create_scenario", args) is { Count: > 0 } ig ? ig : null,
        });
    }

    /// <summary>Set when a tool answers with a refusal ("denied") or a failure, so the run timeline can tell them apart.</summary>
    private string? _refusal;

    /// <summary>
    /// Every tool call, for the agent run timeline: target, outcome, duration and a row count, written here by the server.
    /// Never the arguments, the result or an error's text.
    /// </summary>
    private async Task<JsonObject> CallAsync(JsonElement p, CancellationToken ct)
    {
        var recorder = HttpContext.RequestServices.GetService<ValuePulse.Backend.API.Services.Agents.AgentRunRecorder>();
        if (recorder == null) return await CallCoreAsync(p, ct);
        _refusal = null;
        var tool = p.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        var args = p.TryGetProperty("arguments", out var a) ? a : default;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var startedAt = DateTime.UtcNow;
        string outcome = "ok", code = null;
        JsonObject? result = null;
        try
        {
            result = await CallCoreAsync(p, ct);
            if (result["isError"]?.GetValue<bool>() == true)
                (outcome, code) = _refusal == "denied" ? ("refused", "not_allowed") : ("failed", "failed");
            return result;
        }
        catch (McpError) { (outcome, code) = ("failed", "invalid_input"); throw; }
        catch (Exception) { (outcome, code) = ("failed", "failed"); throw; }
        finally
        {
            var (kind, id, rows) = ValuePulse.Backend.API.Services.Agents.AgentToolMeta.Of(tool, args, result);
            await recorder.RecordAsync(_user.CompanyId, _user.UserId, new ValuePulse.Backend.API.Services.Agents.AgentStep("call", outcome, Tool: tool ?? "unknown",
                TargetKind: kind, TargetId: id, ErrorCode: code, DurationMs: (int)clock.ElapsedMilliseconds, Rows: rows, UsageFrom: startedAt));
        }
    }

    private async Task<JsonObject> CallCoreAsync(JsonElement p, CancellationToken ct)
    {
        var name = p.GetProperty("name").GetString();
        var args = p.TryGetProperty("arguments", out var a) ? a : default;
        // every tool call is in the audit log, with its arguments in short (the reads it causes are recorded as well);
        // the tools that write content keep ids and names only: what agents write is never copied into the audit log
        var agentContent = name != null && ContentTools.Contains(name) && args.ValueKind == JsonValueKind.Object
                           && (name != "create_document" || IsAgentDocument(args));
        var argsText = WorkMcpTools.Names.Contains(name) || WorkMcpTools.ReleaseNames.Contains(name) ? WorkMcpTools.AuditArguments(args)
            : DrawingTools.Any(t => t.Name == name) ? DrawingAuditArguments(args)
            : agentContent ? JsonSerializer.Serialize(args.EnumerateObject().Where(x => x.Name is "kind" or "id" or "title" or "version" or "parent_id" or "work_item")
                .ToDictionary(x => x.Name, x => x.Value))
            : McpBuildInputs.Known.ContainsKey(name ?? "") ? McpBuildInputs.AuditArguments(args)
            : args.ValueKind == JsonValueKind.Object ? args.GetRawText() : "";
        if (!AgentToolCatalogue.IsNew(name)) // the cross-module tools write their own row, once the outcome is known
        await HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog>()
            .WriteAsync(_user.CompanyId, "Mcp", name ?? "?", _user.UserId, $"mcp.{name}", true, "mcp",
                detail: argsText.Length > 400 ? argsText[..400] + "…" : argsText, collapse: false, ct: ct);
        string S(string k) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(k, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;
        long Pid() => long.TryParse(S("product_id"), out var x) ? x : throw new McpError(-32602, "product_id is required.");
        async Task Need(long pid, string perm)
        {
            if (!await _access.HasProductPermissionAsync(pid, perm, User, ct))
                throw new UnauthorizedAccessException("You don't have permission to do this on that product.");
        }
        if (DrawingTools.Any(t => t.Name == name)) return await CallDrawingAsync(name!, args, ct);
        if (IsWikiOrganiseTool(name))
        {
            // a call missing its ids is malformed whoever sends it; then WikiIQ access; then WikiService checks edit rights on both spaces
            WikiOrganiseIds(args);
            if (!JwtScopeClaims.HasScope(User, "workiq", "workiqAccess")) return Refused("Your role doesn't allow this in WorkIQ.", "denied");
            return await CallWikiOrganiseAsync(name!, args, ct);
        }
        if (AgentToolCatalogue.IsNew(name)) return await CallAgentToolAsync(name!, args, ct);
        try
        {
            switch (name)
            {
                case "list_products":
                {
                    var products = await _db.Products.AsNoTracking().Where(x => x.CompanyId == _user.CompanyId && x.Kit == "360" && x.Status != "deleted")
                        .Select(x => new { x.Id, x.Name }).ToListAsync(ct);
                    var list = new List<object>();
                    using var quiet = ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog.Quiet(); // listing isn't reading each product
                    foreach (var x in products)
                        if (await _access.HasProductPermissionAsync(x.Id, "productOntologyRead", User, ct))
                        {
                            var o = await _arango.GetOntologyByProductIdAsync(x.Id.ToString());
                            list.Add(new { id = x.Id, name = x.Name, certified = o?.Certification?.Status == "certified", entities = o?.Content?.Entities?.Count ?? 0 });
                        }
                    return Result(list);
                }
                case "describe_ontology":
                {
                    var pid = Pid(); await Need(pid, "productOntologyRead");
                    var o = await _arango.GetOntologyByProductIdAsync(pid.ToString()) ?? throw new McpError(-32602, "That product has no ontology.");
                    var c = o.Content;
                    string Ent(string id) => c.Entities.FirstOrDefault(e => e.Id == id)?.Name ?? id;
                    return Result(new
                    {
                        certified = o.Certification?.Status == "certified", version = o.Version,
                        entities = c.Entities.Select(e => new
                        {
                            key = e.Id, e.Name, e.Description, ownersOnly = e.Access == "owners",
                            attributes = e.KeyAttributes.Select(x => new { x.Name, x.Column, x.DataType, ownersOnly = x.Access == "owners" }),
                        }),
                        relationships = (c.Relationships ?? new()).Select(r => new
                        {
                            from = Ent(r.SourceEntityId), verb = r.RelationshipVerb, to = Ent(r.TargetEntityId),
                            joinedOn = r.JoinColumns?.Select(j => $"{j.SourceColumn} = {j.TargetColumn}"),
                        }),
                        actions = (c.Actions ?? new()).Where(x => x.Enabled).Select(x => new
                        {
                            x.Id, x.Name, x.Description, entity = Ent(x.EntityId), x.RequiresApproval,
                            fields = x.Fields.Select(f => new { f.Column, f.Label, f.Allowed, f.Required }),
                        }),
                    });
                }
                case "get_rows":
                {
                    var pid = Pid(); await Need(pid, "productQuery");
                    var o = await _arango.GetOntologyByProductIdAsync(pid.ToString());
                    var want = S("entity") ?? throw new McpError(-32602, "entity is required.");
                    var e = o?.Content?.Entities?.FirstOrDefault(x => x.Id == want || string.Equals(x.Name, want, StringComparison.OrdinalIgnoreCase) || x.ShortId == want)
                            ?? throw new McpError(-32602, $"No entity {want}.");
                    var limit = Math.Clamp(int.TryParse(S("limit"), out var l) ? l : 20, 1, 200);
                    var (rows, total, notice) = await _data.GetConceptDataAsync(pid.ToString(), e.Id, null, null, 0, limit);
                    return Result(new { entity = e.Name, total, notice = notice?.Message, rows = rows?.Select(r => r.Fields) });
                }
                case "ask":
                {
                    var pid = Pid(); await Need(pid, "productQuery");
                    var q = S("question") ?? throw new McpError(-32602, "question is required.");
                    var r = await _data.InvestigateAsync(pid.ToString(), new InvestigationRequest { Question = q, Entity = S("entity") ?? "" }, ct);
                    return Result(new
                    {
                        answer = r.Headline, r.Highlights, r.Reading, notInData = r.NotInData, warnings = r.Warnings, error = r.Error,
                        ranking = r.Ranking == null ? null : new { r.Ranking.EntityName, r.Ranking.Label, top = r.Ranking.Rows.Select(x => new { x.Name, x.Value }) },
                        path = r.Steps.Select(s => new { s.EntityName, s.Via, s.MatchedOn, s.Filters, s.Count, s.Sql }),
                        source = r.Source,
                    });
                }
                case "list_scenarios":
                {
                    var pid = Pid(); await Need(pid, "productOntologyRead");
                    var w = await _diq.GetWorkspaceAsync(pid, ct, JwtScopeClaims.HasScope(User, "roles", "rolePermissionUpdate"));
                    return Result(w.Scenarios.Select(s => new { key = s.Key, s.Name, s.Template, s.Description, lastRun = s.LastRun }));
                }
                case "run_scenario":
                {
                    var pid = Pid(); await Need(pid, "productQuery");
                    var key = S("scenario") ?? throw new McpError(-32602, "scenario is required.");
                    await _diq.RequireAsync(pid, key, ScenarioAccess.Run, JwtScopeClaims.HasScope(User, "roles", "rolePermissionUpdate"), ct);
                    var run = await _diq.RunAsync(pid, key, ct);
                    return Result(new { run.Status, run.Engine, run.Solver, error = run.Error, result = run.Result });
                }
                case "request_action":
                {
                    var pid = Pid(); await Need(pid, "productQuery");
                    var values = new Dictionary<string, string?>();
                    if (args.TryGetProperty("values", out var vals) && vals.ValueKind == JsonValueKind.Object)
                        foreach (var kv in vals.EnumerateObject())
                            values[kv.Name] = kv.Value.ValueKind == JsonValueKind.String ? kv.Value.GetString() : kv.Value.GetRawText();
                    var run = await _actions.RequestAsync(pid, S("action") ?? "", new ActionRunRequest { Key = S("key") ?? "", Values = values, Reason = S("reason") }, ct);
                    return Result(new { request = run.Key, run.Status, run.ActionName, run.KeyValue, run.Changes, run.Previous });
                }
                case "create_dashboard": return await CreateDashboardAsync(args, ct);
                case "create_document" when !IsAgentDocument(args): return await CreateDocumentAsync(args, ct);
                case "list_secrets" or "request_secret_access":
                {
                    var vault = HttpContext.RequestServices.GetService<ValuePulse.Backend.API.Services.Vault.VaultService>()
                                ?? throw new McpError(-32603, "The vault is not available.");
                    var support = ValuePulse.Backend.API.Services.Vault.VaultService.IsSupport(User);
                    if (name == "list_secrets") return Result(await vault.MineAsync(_user.CompanyId, _user.UserId, support, ct));
                    var problem = await vault.RequestAsync(_user.CompanyId, _user.UserId, support, S("name"), S("purpose"),
                        int.TryParse(S("hours"), out var hours) ? hours : 0, ct);
                    if (problem != null) _refusal = problem.Status == 403 ? "denied" : "failed";
                    return problem != null
                        ? Result(new { reason = problem.Reason, message = problem.Message }, isError: true)
                        : Result(new { message = ValuePulse.Backend.API.Services.Vault.VaultService.RequestSent });
                }
                case "create_document" or "create_deck" or "create_wiki_page" or "update_document":
                {
                    long? Num(string k) => S(k) is not { Length: > 0 } v ? null : long.TryParse(v, out var n) ? n : throw new McpError(-32602, $"{k} must be a number.");
                    // a host without WorkIQ content answers with a tool error (audited as failed), not an unhandled exception
                    var content = HttpContext.RequestServices.GetService<AgentContentService>()
                                  ?? throw new McpError(-32603, "Document writing is not available.");
                    var input = new AgentContentInput
                    {
                        Title = S("title"), Markdown = S("markdown"), WorkItem = Num("work_item"), ParentId = Num("parent_id"), Version = (int?)Num("version"),
                    };
                    return Result(name switch
                    {
                        "create_document" => await content.CreateAsync(AgentContentService.Document, input, User, ct),
                        "create_deck" => await content.CreateAsync(AgentContentService.Deck, input, User, ct),
                        "create_wiki_page" => await content.CreateAsync(AgentContentService.WikiPage, input, User, ct),
                        _ => await content.UpdateAsync(S("kind") ?? "", S("id") ?? "", input, User, ct),
                    });
                }
                case "create_scenario": return await CreateScenarioAsync(args, ct);
                case "create_work_item" or "update_work_item" or "comment_work_item" or "list_work_items"
                    or "work_sprint_report" or "work_velocity_report" or "work_releases" or "work_release_change":
                {
                    // a host without the tracker answers with a tool error (audited as failed), not an unhandled exception
                    var work = HttpContext.RequestServices.GetService<WorkTrackerService>()
                               ?? throw new McpError(-32603, "The work tracker is not available.");
                    var actor = await work.ActorAsync(User, _user.CompanyId, _user.UserId,
                        Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase), ct);
                    return Result(await WorkMcpTools.CallAsync(work, actor, name!, args, ct, HttpContext.RequestServices.GetService<ValuePulse.Backend.API.Services.Wiki.WikiService>()));
                }
                default:
                    throw new McpError(-32602, $"Unknown tool: {name}");
            }
        }
        catch (McpError) { throw; }
        catch (McpInputException e) { return Refused(e.Message, "failed"); }
        catch (UnauthorizedAccessException e) { return Refused(e.Message, "denied"); }
        catch (ActionException e) { return Refused(e.Message, "failed"); }
        catch (DecisionIqException e) { return Refused(e.Message, e.Status == 403 ? "denied" : "failed"); }
        catch (WorkTrackerException e)
        {
            _refusal = e.Status == 403 ? "denied" : "failed";
            ValuePulse.Backend.API.Services.ResourceGrants.AgentActionScope.Current?.MarkLast(e.Status == 403 ? "denied" : "failed");
            return Result(new { error = e.Message, status = e.Status }, true);
        }
        catch (AgentContentException e)
        {
            _refusal = e.Status == 403 ? "denied" : "failed";
            ValuePulse.Backend.API.Services.ResourceGrants.AgentActionScope.Current?.MarkLast(e.Status == 403 ? "denied" : "failed");
            return Result(new { error = e.Message, status = e.Status, version = e.Version }, true);
        }
    }

    /// <summary>
    /// The cross-module tools: one audit row per call, allowed or refused, with the reason code and ids (never values),
    /// written once the outcome is known. A refusal is a tool error the agent can read: a code and one plain sentence.
    /// </summary>
    private async Task<JsonObject> CallAgentToolAsync(string name, JsonElement args, CancellationToken ct)
    {
        var audit = HttpContext.RequestServices.GetRequiredService<AccessEventLog>();
        AgentToolOutcome outcome;
        try
        {
            outcome = await HttpContext.RequestServices.GetRequiredService<AgentToolService>().CallAsync(name, args, User, ct);
        }
        catch (OperationCanceledException)
        {
            // a client disconnect still leaves its audit row (written without the cancelled token), then the cancellation goes on
            await audit.WriteAsync(_user.CompanyId, "mcp", name, _user.UserId, $"mcp.{name}", false, "failed",
                detail: "cancelled", collapse: false, ct: CancellationToken.None);
            throw;
        }
        catch (Exception)
        {
            await audit.WriteAsync(_user.CompanyId, "mcp", name, _user.UserId, $"mcp.{name}", false, "failed",
                detail: "unexpected_error", collapse: false, ct: CancellationToken.None);
            return Result(new { error = "The tool failed unexpectedly. Nothing was changed by this call that you can rely on; try again.", code = "internal_error" }, isError: true);
        }
        await audit
            .WriteAsync(_user.CompanyId, "mcp", name, _user.UserId, $"mcp.{name}", outcome.Ok,
                // the log shows a refusal's reason code next to "Denied" (a failure is recognised by "failed"; its code is in the detail)
                outcome.Ok ? "mcp" : outcome.Result == "denied" ? outcome.Code : "failed",
                detail: outcome.Detail, collapse: false, ct: CancellationToken.None);
        return outcome.Ok ? Result(outcome.Value!) : Result(new { error = outcome.Message, code = outcome.Code }, isError: true);
    }

    /// <summary>
    /// The REST door (/api/agent-tools/{name}): the same call as tools/call, run by the same code. Every call leaves an
    /// audit row with its outcome, as on the MCP door: a call the tool path never reaches (an unknown tool, arguments
    /// that are not an object) is recorded here, and a malformed call that the tool path turns down (McpError) or that
    /// fails unexpectedly is marked failed on the row the tool path wrote.
    /// </summary>
    [NonAction]
    public async Task<JsonObject> InvokeToolAsync(string name, JsonElement args, CancellationToken ct)
    {
        var known = AllTools.Any(t => t.Name == name);
        if (!known)
            return await RefusedUnrunAsync(name, "not_found", $"Unknown tool: {(name.Length > 60 ? name[..60] : name)}. GET /api/agent-tools lists the tools.");
        if (args.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null))
            return await RefusedUnrunAsync(name, "invalid_input", "The request body must be a JSON object of the tool's arguments.");
        var call = new JsonObject { ["name"] = name, ["arguments"] = args.ValueKind == JsonValueKind.Object ? JsonNode.Parse(args.GetRawText()) : new JsonObject() };
        using var doc = JsonDocument.Parse(call.ToJsonString());
        try { return await CallAsync(doc.RootElement.Clone(), ct); }
        catch (McpError e)
        {
            // the row written when the call started says "allowed": the call was malformed, so it failed
            await MarkFailedAsync(name, "invalid_input");
            return Result(new { error = e.Message, code = "invalid_input" }, isError: true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) when (!AgentToolCatalogue.IsNew(name))
        {
            // the cross-module tools audit their own failures; an existing tool's unexpected failure is marked here
            await MarkFailedAsync(name, "internal_error");
            return Result(new { error = "The tool failed unexpectedly. Nothing was changed by this call that you can rely on; try again.", code = "internal_error" }, isError: true);
        }
    }

    /// <summary>A REST call refused before any tool ran: one audit row with the reason code, and the coded answer.</summary>
    private async Task<JsonObject> RefusedUnrunAsync(string name, string code, string message)
    {
        // the name is the caller's text: only its safe characters are kept in the log
        var safe = System.Text.RegularExpressions.Regex.Replace(name ?? "", @"[^A-Za-z0-9_]", "");
        safe = safe.Length == 0 ? "unknown" : safe.Length > 60 ? safe[..60] : safe;
        await HttpContext.RequestServices.GetRequiredService<AccessEventLog>()
            .WriteAsync(_user.CompanyId, "mcp", safe, _user.UserId, $"mcp.{safe}", false, AgentToolCatalogue.ResultOf(code) == "denied" ? code : "failed",
                detail: $"code={code}", collapse: false, ct: CancellationToken.None);
        return Result(new { error = message, code }, isError: true);
    }

    /// <summary>
    /// Marks a call that already has its row (written when it started) as failed: inside an agent's action the row is
    /// held and is marked; otherwise (the row is already stored) a second row records the failure with its code.
    /// </summary>
    private async Task MarkFailedAsync(string name, string code)
    {
        if (ValuePulse.Backend.API.Services.ResourceGrants.AgentActionScope.Current is { } scope) { scope.MarkLast("failed"); return; }
        await HttpContext.RequestServices.GetRequiredService<AccessEventLog>()
            .WriteAsync(_user.CompanyId, "mcp", name, _user.UserId, $"mcp.{name}", false, "failed",
                detail: $"code={code}", collapse: false, ct: CancellationToken.None);
    }

    /// <summary>A tool error answers 200, so the audit row is told the outcome here.</summary>
    private JsonObject Refused(string message, string result)
    {
        _refusal = result;
        ValuePulse.Backend.API.Services.ResourceGrants.AgentActionScope.Current?.MarkLast(result);
        return Result(new { error = message }, true);
    }
}
