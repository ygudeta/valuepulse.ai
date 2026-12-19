using System.Text.Json.Nodes;

namespace ValuePulse.Backend.API.Services.Mcp;

/// <summary>
/// What the catalogue says about one tool besides its schema: where it lives, whether it writes, and every role permission
/// (module:permission) its handler checks. Empty: the tool needs no role permission. Null: unknown, so never shown usable.
/// </summary>
public sealed record AgentToolMeta(string Module, bool Write, IReadOnlyList<string>? Scopes);

/// <summary>
/// The one list of tools for both doors (POST /mcp and /api/agent-tools): the tools added with the cross-module tool set
/// (their schemas), plus module, read/write and the role permission each tool needs, for every tool. The API reference
/// page and the agent page's Tools panel are generated from it, so they cannot drift from what the endpoint does.
/// </summary>
public static class AgentToolCatalogue
{
    /// <summary>
    /// Caps. <see cref="MaxBytes"/> and <see cref="MaxDocumentBytes"/> bound the whole tool result (the JSON text an agent
    /// gets: column names, escaping and notes included), counted in UTF-8 bytes. They are applied while the data is read,
    /// so nothing much larger is ever held: a query stops fetching rows, a document stops reading its file.
    /// </summary>
    public const int MaxRows = 200, MaxBytes = 256 * 1024, MaxDocumentBytes = 100 * 1024, MaxMessageChars = 4000, CallsPerMinute = 60;

    /// <summary>A query that runs longer than this is cancelled at the source and answers <c>timeout</c>.</summary>
    public const int QueryTimeoutSeconds = 30;

    /// <summary>A Word file larger than this is not opened (its text would be cut long before anyway).</summary>
    public const long MaxDocxFileBytes = 25L * 1024 * 1024;

    /// <summary>At most this much of a Word file's word/document.xml is unpacked and parsed (a small archive can expand a lot).</summary>
    public const long MaxDocxXmlBytes = 10L * 1024 * 1024;

    /// <summary>
    /// Every code a call can answer, with the HTTP status the REST door answers it with. A tool, the REST door and the
    /// MCP door return no other code (a test checks the sources against this list).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> ErrorCodes = new Dictionary<string, int>
    {
        // refusals: the call was understood and not allowed (audited as denied)
        ["not_permitted"] = 403, ["not_a_member"] = 403, ["write_not_allowed"] = 403, ["not_found"] = 404,
        ["cap_exceeded"] = 413, ["rate_limited"] = 429,
        // failures: malformed input, or the call could not complete (audited as failed)
        ["invalid_input"] = 400, ["invalid_query"] = 400, ["unavailable"] = 503, ["timeout"] = 504,
        ["failed"] = 500, ["internal_error"] = 500,
    };

    /// <summary>The codes that are refusals (audit result "denied"); every other code but "ok" is "failed".</summary>
    public static readonly IReadOnlySet<string> DeniedCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "not_permitted", "not_a_member", "write_not_allowed", "not_found", "cap_exceeded", "rate_limited",
    };

    /// <summary>The audit result of a code: allowed, denied or failed.</summary>
    public static string ResultOf(string code) => code == "ok" ? "allowed" : DeniedCodes.Contains(code) ? "denied" : "failed";

    private static JsonObject Schema(params (string Name, string Type, string Description, bool Required)[] props) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject(props.Select(p => new KeyValuePair<string, JsonNode?>(p.Name, new JsonObject
        {
            ["type"] = p.Type, ["description"] = p.Description,
        }))),
        ["required"] = new JsonArray(props.Where(p => p.Required).Select(p => (JsonNode)JsonValue.Create(p.Name)!).ToArray()),
    };

    public static readonly (string Name, string Description, JsonObject Schema)[] New =
    {
        ("search_glossary", "Glossary terms matching a text in the data products whose glossary you may view: the matching lines of each product's glossary, whether the glossary is certified, and the product they belong to.",
            Schema(("query", "string", "Words to look for (at least 2 characters)", true), ("limit", "integer", "At most this many products (1-20, default 10)", false))),
        ("search_kpis", "KPI and metric definitions matching a text, with description, formula and whether the KPI's query was tested, for tables you may see.",
            Schema(("query", "string", "Words to look for (at least 2 characters)", true), ("limit", "integer", "At most this many KPIs (1-20, default 10)", false))),
        ("get_lineage", "What a data product is built from (upstream) and what was built on it (downstream: dashboards, files, wiki pages). Depth at most 3, at most 50 nodes. Items you may not read show only as 'restricted'.",
            Schema(("product_id", "integer", "Product id from list_products", true), ("depth", "integer", "How far upstream to follow (1-3, default 2)", false))),
        ("get_certification", "A data product's certification: state, who certified it and when, notes, and the state of its glossary and ontology.",
            Schema(("product_id", "integer", "Product id from list_products", true))),
        ("run_query", "Run one read-only SELECT on a product's data (the tables its ontology maps). At most 200 rows and 256 KB come back; the answer says when it was cut. A query running over 30 seconds is stopped (timeout). INSERT, UPDATE, DELETE, DDL and several statements are refused. Columns only the product's owners may see stay hidden.",
            Schema(("product_id", "integer", "Product id (you need permission to query it)", true), ("sql", "string", "One SELECT statement", true))),
        ("list_dashboard_tiles", "The tiles (widgets) of a dashboard you may view: id, title, chart type and insight.",
            Schema(("dashboard_id", "string", "Dashboard id", true))),
        ("get_tile_data", "The rows behind one tile of a dashboard you may view (at most 200 rows and 256 KB; the answer says when it was cut).",
            Schema(("dashboard_id", "string", "Dashboard id", true), ("tile_id", "string", "Tile id from list_dashboard_tiles", true))),
        ("read_document", "Read the text of a WorkIQ file (docx, txt, md, csv, json) or wiki page you may view: the answer is at most 100 KB; it says when the text was cut. Word files over 25 MB are refused.",
            Schema(("id", "string", "A file id (from create_document or the app) or a wiki page number", true))),
        ("export_wiki_page", "Export a wiki page (and optionally its subtree) as Markdown with a manifest: only pages you can read; data blocks are a dated snapshot of your own result. At most 100 KB come back.",
            Schema(("page_id", "integer", "Wiki page number", true), ("subtree", "boolean", "Include the pages below it (default false)", false))),
        ("list_channels", "The CollabIQ channels you are a member of (id, name, topic).", Schema()),
        ("post_message", "Post text (at most 4,000 characters) to a CollabIQ channel you are a member of. The message shows the AI agent badge. Posting to a channel you are not in is refused.",
            Schema(("channel_id", "string", "Channel id from list_channels", true), ("text", "string", "The message", true))),
    };

    public static readonly IReadOnlySet<string> NewNames = new HashSet<string>(New.Select(t => t.Name), StringComparer.Ordinal);

    public static bool IsNew(string? name) => name != null && NewNames.Contains(name);

    private static AgentToolMeta M(string module, bool write, params string[] scopes) => new(module, write, scopes);

    /// <summary>
    /// Per tool, every role permission its handler checks before it does anything (module:permission), so the Tools panel
    /// says what a call would. A tool that needs no role permission (the vault: access is per secret, granted by its owner)
    /// has an empty list. Keep this in step with the handler: OntologyMcpController (and .Drawings), AgentToolService,
    /// AgentContentService, WorkTrackerService.ActorAsync, VaultService.
    /// </summary>
    private static readonly Dictionary<string, AgentToolMeta> Meta = new()
    {
        // AgentToolService
        ["search_glossary"] = M("Catalog", false, "products:productGlossaryRead"),
        ["search_kpis"] = M("Catalog", false, "repositories:repositoryDetailsRead"),
        ["get_lineage"] = M("Catalog", false, "products:productLineageRead"),
        ["get_certification"] = M("Catalog", false, "products:productOntologyRead"),
        ["run_query"] = M("Data", false, "products:productQuery"),
        ["list_dashboard_tiles"] = M("PulseBI", false, "bi:biBoardDetailsRead"),
        ["get_tile_data"] = M("PulseBI", false, "bi:biBoardDetailsRead", "products:productQuery"),
        ["read_document"] = M("WorkIQ", false, "workiq:workiqAccess"),
        ["export_wiki_page"] = M("WorkIQ", false, "workiq:workiqAccess"),
        ["list_channels"] = M("CollabIQ", false, "collabiq:collabAccess"),
        ["post_message"] = M("CollabIQ", true, "collabiq:collabAccess"),
        // OntologyMcpController
        ["list_products"] = M("Catalog", false, "products:productOntologyRead"),
        ["describe_ontology"] = M("Catalog", false, "products:productOntologyRead"),
        ["get_rows"] = M("Data", false, "products:productQuery"),
        ["ask"] = M("Data", false, "products:productQuery"),
        ["list_scenarios"] = M("DecisionIQ", false, "products:productOntologyRead"),
        ["run_scenario"] = M("DecisionIQ", false, "products:productQuery"),
        ["create_scenario"] = M("DecisionIQ", true, "products:productOntologyRead", "products:productQuery"),
        ["request_action"] = M("Data", true, "products:productQuery"),
        ["create_dashboard"] = M("PulseBI", true, "products:productQuery", "bi:biBoardCreate"),
        // AgentContentService (an agent's documents, decks and wiki pages)
        ["create_document"] = M("WorkIQ", true, "workiq:workiqAccess", "workiq:workiqFileCreate"),
        ["create_deck"] = M("WorkIQ", true, "workiq:workiqAccess", "workiq:workiqFileCreate"),
        ["create_wiki_page"] = M("WorkIQ", true, "workiq:workiqAccess", "workiq:workiqFileCreate"),
        ["update_document"] = M("WorkIQ", true, "workiq:workiqAccess", "workiq:workiqFileCreate"),
        // OntologyMcpController.WikiOrganise: edit rights on both spaces are checked by WikiService
        ["move_wiki_page"] = M("WorkIQ", true, "workiq:workiqAccess"),
        ["copy_wiki_page"] = M("WorkIQ", true, "workiq:workiqAccess"),
        // OntologyMcpController.Drawings
        ["create_drawing"] = M("WorkIQ", true, "workiq:workiqAccess", "workiq:workiqFileCreate"),
        ["get_drawing"] = M("WorkIQ", false, "workiq:workiqAccess"),
        ["update_drawing"] = M("WorkIQ", true, "workiq:workiqAccess"),
        ["comment_drawing"] = M("WorkIQ", true, "workiq:workiqAccess"),
        ["export_drawing"] = M("WorkIQ", false, "workiq:workiqAccess"),
        // WorkTrackerService: reading needs work:read, changing needs work:read and work:write
        ["list_work_items"] = M("WorkTracker", false, "work:read"),
        ["create_work_item"] = M("WorkTracker", true, "work:read", "work:write"),
        ["update_work_item"] = M("WorkTracker", true, "work:read", "work:write"),
        ["comment_work_item"] = M("WorkTracker", true, "work:read", "work:write"),
        ["work_sprint_report"] = M("WorkTracker", false, "work:read"),
        ["work_velocity_report"] = M("WorkTracker", false, "work:read"),
        ["work_releases"] = M("WorkTracker", false, "work:read"),
        // a lead's decision: also refused for any service account (agents included) by WorkTrackerService
        ["work_release_change"] = M("WorkTracker", true, "work:read", "work:write"),
        // VaultService: no role permission; what an agent sees and gets is per secret, granted by its owner
        ["list_secrets"] = M("Vault", false),
        ["request_secret_access"] = M("Vault", true),
    };

    /// <summary>The reason shown for a tool the catalogue has no permission mapping for: it is never shown as usable.</summary>
    public const string UnknownPermission = "unknown permission"; // the panel shows "Not available: unknown permission"

    /// <summary>Whether the catalogue knows which role permissions a tool needs.</summary>
    public static bool IsMapped(string name) => Meta.ContainsKey(name);

    /// <summary>Module, read/write and the role permissions a tool needs. An unmapped tool has no scopes (null): it fails closed.</summary>
    public static AgentToolMeta MetaFor(string name)
    {
        if (Meta.TryGetValue(name, out var m)) return m;
        var write = name.StartsWith("create_") || name.StartsWith("update_") || name.StartsWith("comment_");
        return new("Other", write, null);
    }

    /// <summary>
    /// null when a role holding these permissions (module → permission keys) can call the tool, otherwise why not: the
    /// permissions it lacks, or <see cref="UnknownPermission"/> for a tool without a mapping.
    /// </summary>
    public static string? Unavailable(string name, IReadOnlyDictionary<string, List<string>>? roleScopes)
    {
        var scopes = MetaFor(name).Scopes;
        if (scopes == null) return UnknownPermission;
        var missing = scopes.Where(s =>
        {
            var (module, permission) = (s.Split(':')[0], s.Split(':')[1]);
            return !(roleScopes != null && roleScopes.TryGetValue(module, out var perms) && perms.Contains(permission));
        }).Select(s => s.Split(':')[1]).ToList();
        return missing.Count == 0 ? null : $"the agent's role does not include {string.Join(" or ", missing)}";
    }
}
