using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.DecisionIq;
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
            ["type"] = p.Type, ["description"] = p.Description,
        }))),
        ["required"] = new JsonArray(props.Where(p => p.Required).Select(p => (JsonNode)JsonValue.Create(p.Name)!).ToArray()),
    };

    // declared before Tools: static fields initialise in order
    private static readonly (string, string, string, bool) WorkItemProp = ("work_item", "integer", "CollabIQ message id of the work item to link it to", false);

    private static readonly (string Name, string Description, JsonObject Schema)[] Tools = OntologyTools()
        .Concat(WorkMcpTools.Definitions.Select(d => (d.Name, d.Description, Schema(d.Props))))
        .Concat(VaultTools()).ToArray();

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
        ("create_document", "AI agents only: write a WorkIQ document from markdown, in your team's folder.",
            Schema(("title", "string", "Document title", true), ("markdown", "string", "Content in markdown", true), WorkItemProp)),
        ("create_deck", "AI agents only: write a slide deck from markdown, in your team's folder. A line containing only --- starts a new slide; the first heading of a part is its title.",
            Schema(("title", "string", "Deck title", true), ("markdown", "string", "Slides in markdown", true), WorkItemProp)),
        ("create_wiki_page", "AI agents only: write a wiki page from markdown, in your team's wiki space.",
            Schema(("title", "string", "Page title", true), ("markdown", "string", "Content in markdown", true), ("parent_id", "integer", "Parent page in the team space", false), WorkItemProp)),
        ("update_document", "AI agents only: replace the content of a document, deck or wiki page you can edit. Send the version you changed; an older one is refused.",
            Schema(("kind", "string", "document, deck or wiki_page", true), ("id", "string", "Id from the create tool", true), ("version", "integer", "Current version", true),
                ("markdown", "string", "The new content in markdown", true), ("title", "string", "New title", false), WorkItemProp)),
    };

    private static readonly HashSet<string> ContentTools = new() { "create_document", "create_deck", "create_wiki_page", "update_document" };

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
    public IActionResult Get() => Ok(new { name = "ValuePulse ontology", protocol = Protocol, transport = "streamable-http (POST JSON-RPC)", tools = Tools.Concat(DrawingTools).Select(t => t.Name) });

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
                    ["instructions"] = "Start with list_products, then describe_ontology. Use ask for questions (it returns real counts and the SQL), get_rows for rows, run_scenario for optimisation, request_action for changes (they need approval).",
                },
                "ping" => new JsonObject(),
                "tools/list" => new JsonObject
                {
                    ["tools"] = new JsonArray(Tools.Concat(DrawingTools).Select(t => (JsonNode)new JsonObject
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

    private async Task<JsonObject> CallAsync(JsonElement p, CancellationToken ct)
    {
        var name = p.GetProperty("name").GetString();
        var args = p.TryGetProperty("arguments", out var a) ? a : default;
        // every tool call is in the audit log, with its arguments in short (the reads it causes are recorded as well)
        var argsText = WorkMcpTools.Names.Contains(name) ? WorkMcpTools.AuditArguments(args)
            : DrawingTools.Any(t => t.Name == name) ? DrawingAuditArguments(args)
            : args.ValueKind == JsonValueKind.Object ? args.GetRawText() : "";
        // what agents write is never copied into the audit log
        if (name != null && ContentTools.Contains(name) && args.ValueKind == JsonValueKind.Object)
            argsText = JsonSerializer.Serialize(args.EnumerateObject().Where(x => x.Name is "kind" or "id" or "title" or "version" or "parent_id" or "work_item")
                .ToDictionary(x => x.Name, x => x.Value));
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
                    return Result(new { run.Status, run.Engine, run.Solver, result = run.Result });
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
                case "list_secrets" or "request_secret_access":
                {
                    var vault = HttpContext.RequestServices.GetService<ValuePulse.Backend.API.Services.Vault.VaultService>()
                                ?? throw new McpError(-32603, "The vault is not available.");
                    var support = ValuePulse.Backend.API.Services.Vault.VaultService.IsSupport(User);
                    if (name == "list_secrets") return Result(await vault.MineAsync(_user.CompanyId, _user.UserId, support, ct));
                    var problem = await vault.RequestAsync(_user.CompanyId, _user.UserId, support, S("name"), S("purpose"),
                        int.TryParse(S("hours"), out var hours) ? hours : 0, ct);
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
                case "create_work_item" or "update_work_item" or "comment_work_item" or "list_work_items":
                {
                    // a host without the tracker answers with a tool error (audited as failed), not an unhandled exception
                    var work = HttpContext.RequestServices.GetService<WorkTrackerService>()
                               ?? throw new McpError(-32603, "The work tracker is not available.");
                    var actor = await work.ActorAsync(User, _user.CompanyId, _user.UserId,
                        Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase), ct);
                    return Result(await WorkMcpTools.CallAsync(work, actor, name!, args, ct));
                }
                default:
                    throw new McpError(-32602, $"Unknown tool: {name}");
            }
        }
        catch (McpError) { throw; }
        catch (UnauthorizedAccessException e) { return Refused(e.Message, "denied"); }
        catch (ActionException e) { return Refused(e.Message, "failed"); }
        catch (DecisionIqException e) { return Refused(e.Message, "failed"); }
        catch (WorkTrackerException e)
        {
            ValuePulse.Backend.API.Services.ResourceGrants.AgentActionScope.Current?.MarkLast(e.Status == 403 ? "denied" : "failed");
            return Result(new { error = e.Message, status = e.Status }, true);
        }
        catch (AgentContentException e)
        {
            ValuePulse.Backend.API.Services.ResourceGrants.AgentActionScope.Current?.MarkLast(e.Status == 403 ? "denied" : "failed");
            return Result(new { error = e.Message, status = e.Status, version = e.Version }, true);
        }
    }

    /// <summary>A tool error answers 200, so the audit row is told the outcome here.</summary>
    private static JsonObject Refused(string message, string result)
    {
        ValuePulse.Backend.API.Services.ResourceGrants.AgentActionScope.Current?.MarkLast(result);
        return Result(new { error = message }, true);
    }
}
