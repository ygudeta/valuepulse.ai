using System.Text.Json.Nodes;

namespace ValuePulse.Backend.API.Services.Mcp;

/// <summary>What the catalogue says about one tool besides its schema: where it lives, whether it writes, what the role needs.</summary>
public sealed record AgentToolMeta(string Module, bool Write, string? Scope);

/// <summary>
/// The one list of tools for both doors (POST /mcp and /api/agent-tools): the tools added with the cross-module tool set
/// (their schemas), plus module, read/write and the role permission each tool needs, for every tool. The API reference
/// page and the agent page's Tools panel are generated from it, so they cannot drift from what the endpoint does.
/// </summary>
public static class AgentToolCatalogue
{
    public const int MaxRows = 200, MaxBytes = 256 * 1024, MaxDocumentChars = 100 * 1024, MaxMessageChars = 4000, CallsPerMinute = 60;

    /// <summary>Stable refusal codes, with the HTTP status the REST door answers.</summary>
    public static readonly IReadOnlyDictionary<string, int> ErrorCodes = new Dictionary<string, int>
    {
        ["not_permitted"] = 403, ["not_a_member"] = 403, ["write_not_allowed"] = 403, ["not_found"] = 404,
        ["cap_exceeded"] = 413, ["rate_limited"] = 429, ["invalid_input"] = 400, ["invalid_query"] = 400, ["unavailable"] = 503,
    };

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
        ("search_glossary", "Glossary terms matching a text in the data products you may see: the matching lines of each product's glossary, whether the glossary is certified, and the product they belong to.",
            Schema(("query", "string", "Words to look for (at least 2 characters)", true), ("limit", "integer", "At most this many products (1-20, default 10)", false))),
        ("search_kpis", "KPI and metric definitions matching a text, with description, formula and whether the KPI's query was tested, for tables you may see.",
            Schema(("query", "string", "Words to look for (at least 2 characters)", true), ("limit", "integer", "At most this many KPIs (1-20, default 10)", false))),
        ("get_lineage", "What a data product is built from (upstream) and what was built on it (downstream: dashboards, files, wiki pages). Depth at most 3, at most 50 nodes. Items you may not read show only as 'restricted'.",
            Schema(("product_id", "integer", "Product id from list_products", true), ("depth", "integer", "How far upstream to follow (1-3, default 2)", false))),
        ("get_certification", "A data product's certification: state, who certified it and when, notes, and the state of its glossary and ontology.",
            Schema(("product_id", "integer", "Product id from list_products", true))),
        ("run_query", "Run one read-only SELECT on a product's data (the tables its ontology maps). At most 200 rows and 256 KB come back; the answer says when it was cut. INSERT, UPDATE, DELETE, DDL and several statements are refused. Columns only the product's owners may see stay hidden.",
            Schema(("product_id", "integer", "Product id (you need permission to query it)", true), ("sql", "string", "One SELECT statement", true))),
        ("list_dashboard_tiles", "The tiles (widgets) of a dashboard you may view: id, title, chart type and insight.",
            Schema(("dashboard_id", "string", "Dashboard id", true))),
        ("get_tile_data", "The rows behind one tile of a dashboard you may view (at most 200 rows and 256 KB; the answer says when it was cut).",
            Schema(("dashboard_id", "string", "Dashboard id", true), ("tile_id", "string", "Tile id from list_dashboard_tiles", true))),
        ("read_document", "Read the text of a WorkIQ file (docx, txt, md, csv, json) or wiki page you may view: at most 100 KB; the answer says when it was cut.",
            Schema(("id", "string", "A file id (from create_document or the app) or a wiki page number", true))),
        ("list_channels", "The CollabIQ channels you are a member of (id, name, topic).", Schema()),
        ("post_message", "Post text (at most 4,000 characters) to a CollabIQ channel you are a member of. The message shows the AI agent badge. Posting to a channel you are not in is refused.",
            Schema(("channel_id", "string", "Channel id from list_channels", true), ("text", "string", "The message", true))),
    };

    public static readonly IReadOnlySet<string> NewNames = new HashSet<string>(New.Select(t => t.Name), StringComparer.Ordinal);

    public static bool IsNew(string? name) => name != null && NewNames.Contains(name);

    private static readonly Dictionary<string, AgentToolMeta> Meta = new()
    {
        ["search_glossary"] = new("Catalog", false, "products:productsList"),
        ["search_kpis"] = new("Catalog", false, "repositories:repositoryDetailsRead"),
        ["get_lineage"] = new("Catalog", false, "products:productLineageRead"),
        ["get_certification"] = new("Catalog", false, "products:productOntologyRead"),
        ["run_query"] = new("Data", false, "products:productQuery"),
        ["list_dashboard_tiles"] = new("PulseBI", false, "bi:biBoardDetailsRead"),
        ["get_tile_data"] = new("PulseBI", false, "bi:biBoardDetailsRead"),
        ["read_document"] = new("WorkIQ", false, "workiq:workiqAccess"),
        ["list_channels"] = new("CollabIQ", false, "collabiq:collabAccess"),
        ["post_message"] = new("CollabIQ", true, "collabiq:collabAccess"),
        ["list_products"] = new("Catalog", false, "products:productOntologyRead"),
        ["describe_ontology"] = new("Catalog", false, "products:productOntologyRead"),
        ["get_rows"] = new("Data", false, "products:productQuery"),
        ["ask"] = new("Data", false, "products:productQuery"),
        ["list_scenarios"] = new("DecisionIQ", false, "products:productOntologyRead"),
        ["run_scenario"] = new("DecisionIQ", false, "products:productQuery"),
        ["create_scenario"] = new("DecisionIQ", true, "products:productQuery"),
        ["request_action"] = new("Data", true, "products:productQuery"),
        ["create_dashboard"] = new("PulseBI", true, "bi:biBoardCreate"),
        ["create_document"] = new("WorkIQ", true, "workiq:workiqFileCreate"),
        ["create_deck"] = new("WorkIQ", true, "workiq:workiqFileCreate"),
        ["create_wiki_page"] = new("WorkIQ", true, "workiq:workiqFileCreate"),
        ["update_document"] = new("WorkIQ", true, "workiq:workiqFileCreate"),
        ["list_secrets"] = new("Vault", false, null),
        ["request_secret_access"] = new("Vault", true, null),
    };

    /// <summary>Module, read/write and the role permission a tool needs (work items and drawings are named by prefix).</summary>
    public static AgentToolMeta MetaFor(string name)
    {
        if (Meta.TryGetValue(name, out var m)) return m;
        var write = name.StartsWith("create_") || name.StartsWith("update_") || name.StartsWith("comment_");
        if (name.EndsWith("_drawing")) return new("WorkIQ", write, "workiq:workiqAccess");
        if (name.EndsWith("_work_item") || name == "list_work_items") return new("WorkTracker", write, null);
        return new("Other", write, null);
    }

    /// <summary>"usable", or why not, for a role holding these permissions (module → permission keys).</summary>
    public static string? Unavailable(string name, IReadOnlyDictionary<string, List<string>>? roleScopes)
    {
        var scope = MetaFor(name).Scope;
        if (scope == null) return null;
        var (module, permission) = (scope.Split(':')[0], scope.Split(':')[1]);
        return roleScopes != null && roleScopes.TryGetValue(module, out var perms) && perms.Contains(permission)
            ? null
            : $"the agent's role does not include {permission}";
    }
}
