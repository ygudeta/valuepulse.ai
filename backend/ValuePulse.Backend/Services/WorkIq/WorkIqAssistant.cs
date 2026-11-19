using System.Text;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.AIModels;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// The WorkIQ assistant for writing tasks on the open file (summarize, outline, rewrite, draft, brainstorm). Research on
/// data products goes through PulseIQ deep research (SearchHub) from the page; this answers from the file itself.
/// Returns an HTML fragment the editor can paste (headings, paragraphs, lists, tables).
/// </summary>
public sealed class WorkIqAssistant
{
    private const int MaxDocChars = 40_000;
    private readonly OpenAIService _ai;
    private readonly ValuePulse.Backend.API.Service.InternalSearchService _search;
    public WorkIqAssistant(OpenAIService ai, ValuePulse.Backend.API.Service.InternalSearchService search) { _ai = ai; _search = search; }

    /// <summary>What PulseIQ should do with a request in WorkIQ.</summary>
    public sealed record Route(string Name, string Query, string Why);

    public static readonly string[] Routes = { "write", "polish", "research", "find_data", "search_files", "search_catalog" };

    private static bool Has(string text, params string[] words) => words.Any(w => System.Text.RegularExpressions.Regex.IsMatch(text, $@"\b{w}", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    /// <summary>
    /// The PulseIQ router: keyword rules decide the clear cases instantly; anything else is classified by a small AI call.
    /// Routes: write (draft/rewrite/summarize from the file), polish (beautify the open Word / Excel / PowerPoint file),
    /// research (deep research on the added data products), find_data (pull a dataset from a data product into a sheet),
    /// search_files (find documents, sheets, decks, PDFs), search_catalog (find 360 products and assets).
    /// </summary>
    public async Task<Route> RouteAsync(long companyId, string kind, string prompt, bool hasSources, CancellationToken ct)
    {
        var q = (prompt ?? "").Trim();
        if (q.Length == 0) throw new WorkIqException(400, "Ask something.");
        var fileWords = new[] { "document", "doc", "docs", "file", "files", "report", "deck", "presentation", "slides", "spreadsheet", "workbook", "pdf", "memo", "wiki" };
        if (Has(q, "polish", "beautif", "make (it|this) look", "format (it|this|the)", "restyle", "style (it|this)", "design (it|this)", "clean ?up the (format|layout|design)", "make it (professional|pretty|nicer)"))
            return new("polish", q, "asks to improve how the file looks");
        if (Has(q, "search", "find", "where (is|are)", "look for", "locate") && Has(q, fileWords))
            return new("search_files", q, "looks for files");
        if (Has(q, "which", "what", "find", "search", "list", "show") && Has(q, "data product", "products?", "assets?", "datasets?", "tables?", "360") && !Has(q, "revenue", "by (region|month|year|status)"))
            return new("search_catalog", q, "looks for data products or assets");
        if (kind == "spreadsheet" && !hasSources && Has(q, "get", "pull", "import", "load", "bring", "fetch", "show", "give me", "data (on|about|for)", "by (region|month|year|status|airport|product)"))
            return new("find_data", q, "wants data in the sheet");
        if (hasSources && Has(q, "research", "analy", "investigate", "deep", "report on", "insight", "why", "trend", "impact", "compare"))
            return new("research", q, "analysis on the added sources");
        if (hasSources) return new(kind == "spreadsheet" ? "find_data" : "research", q, "sources are added");

        // unclear: a small AI classification
        var raw = await _ai.GetChatCompletionAsync($$"""
Classify a request made inside a {{kind}} in an enterprise workspace. Routes:
- write: draft, rewrite, summarize, translate or outline using the open file's own content
- polish: make the open file look professional (formatting, design)
- research: deep analysis of company data (needs a data product)
- find_data: put a dataset from company data into the spreadsheet
- search_files: find existing documents, spreadsheets, presentations or PDFs
- search_catalog: find data products, assets or tables
Reply JSON only: {"route": "<one>", "query": "<the search or task, short>"}
Request: {{q}}
""", new AiModelRequestContext { CompanyId = companyId > 0 ? companyId : null, ComponentId = "workiq-router", ComponentName = "WorkIQ Router", TierKey = "tier3" }, ct);
        try
        {
            var j = raw[raw.IndexOf('{')..(raw.LastIndexOf('}') + 1)];
            using var doc = System.Text.Json.JsonDocument.Parse(j);
            var name = doc.RootElement.GetProperty("route").GetString() ?? "write";
            var query = doc.RootElement.TryGetProperty("query", out var qq) ? qq.GetString() ?? q : q;
            return new(Routes.Contains(name) ? name : "write", query, "classified");
        }
        catch { return new("write", q, "default"); }
    }

    public sealed record AskSource(int N, string Name, string Type, string Route, string Snippet, string? Owner);
    public sealed record AskAnswer(string Html, List<AskSource> Sources);

    /// <summary>
    /// Ask WorkIQ ("Get answers from Drive"): the most relevant passages from files the person can open, then an answer
    /// grounded in them with [n] citations. Says so when the files don't answer it.
    /// </summary>
    public async Task<AskAnswer> AskFilesAsync(long companyId, long userId, string question, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(question)) throw new WorkIqException(400, "Ask something.");
        var decision = new ValuePulse.Backend.API.Service.RouterDecision
        {
            SearchQuery = question, Intent = ValuePulse.Backend.API.Service.SearchIntent.ContextualSearch,
            FocusEntities = new() { "Document", "Spreadsheet", "Presentation", "PDF", "Wiki" },
        };
        var docs = (await _search.ExecuteInternalSearchAsync(decision, companyId, userId, passagesPerFile: 3)).Take(8).ToList();
        if (docs.Count == 0) return new AskAnswer("<p>No file you can open answers this.</p>", new());
        var sources = docs.Select((d, i) =>
        {
            var text = d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("text", out var t) ? t?.ToString() ?? "" : d.Description ?? "";
            // the files' own reference markers (e.g. a research report's [3]) would read as passage numbers
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\[\d+\]", "");
            return (Src: new AskSource(i + 1, d.Name, d.Type, d.Route, (d.Description ?? "").Length > 200 ? d.Description![..200] + "…" : d.Description ?? "", d.Owner), Text: text);
        }).ToList();
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Answer the question using ONLY the file passages below. Cite each fact with its passage number like [1].");
        sb.AppendLine("If the passages don't contain the answer, say that briefly. Reply with a short HTML fragment (<p>, <ul>, <li>, <strong>), no markdown.");
        sb.AppendLine();
        foreach (var x in sources) sb.AppendLine($"[{x.Src.N}] {x.Src.Type} \"{x.Src.Name}\":\n{(x.Text.Length > 1800 ? x.Text[..1800] : x.Text)}\n");
        sb.AppendLine("Question: " + question.Trim());
        var html = (await _ai.GetChatCompletionAsync(sb.ToString(), new AiModelRequestContext
        {
            CompanyId = companyId > 0 ? companyId : null, ComponentId = "workiq-assistant", ComponentName = "WorkIQ Assistant", TierKey = "tier2",
        }, ct) ?? "").Trim();
        if (html.StartsWith("```")) html = html.Trim('`').Replace("html\n", "", StringComparison.OrdinalIgnoreCase).Trim();
        return new AskAnswer(html, sources.Select(x => x.Src).ToList());
    }

    public sealed record SearchHit(string Type, string Name, string Description, string Route, string? Id, string? Owner);

    /// <summary>Panel search through PulseIQ enterprise search: files (access-filtered) or the catalog (360 products, assets, tables).</summary>
    public async Task<List<SearchHit>> SearchAsync(long companyId, long userId, string scope, string query, CancellationToken ct)
    {
        var decision = new ValuePulse.Backend.API.Service.RouterDecision
        {
            SearchQuery = query, Intent = ValuePulse.Backend.API.Service.SearchIntent.ContextualSearch,
            FocusEntities = scope == "files" ? new() { "Document", "Spreadsheet", "Presentation", "PDF", "Wiki" } : new() { "Product", "Table" },
        };
        var docs = await _search.ExecuteInternalSearchAsync(decision, companyId, userId);
        return docs.Select(d => new SearchHit(d.Type, d.Name, d.Description ?? "", d.Route ?? "",
            d.Id?.Split('/') is { Length: > 1 } parts ? parts[1] : d.Id, d.Owner)).Take(10).ToList();
    }

    public async Task<string> AskAsync(long companyId, string kind, string fileName, string prompt, string? document, string? selection, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(prompt)) throw new WorkIqException(400, "Ask something.");
        var doc = document ?? "";
        if (doc.Length > MaxDocChars) doc = doc[..MaxDocChars] + "\n[…truncated]";
        var sb = new StringBuilder();
        sb.AppendLine($"You are PulseIQ, the assistant inside ValuePulse WorkIQ. The person is working on the {kind} \"{fileName}\".");
        sb.AppendLine("Do what they ask using the file's content below when it is relevant. Do not invent figures, names or facts that");
        sb.AppendLine("are not in the file or the request; when something is needed that you don't have, say so in one short line.");
        sb.AppendLine();
        sb.AppendLine("Reply ONLY with an HTML fragment ready to insert into the file: <h2>, <h3>, <p>, <ul>/<ol>/<li>, <table> with");
        sb.AppendLine("<thead>/<tbody>/<tr>/<th>/<td>, <strong>, <em>. No <html>, <body>, <style>, scripts, images, markdown or code fences.");
        sb.AppendLine("Keep it concise and well structured. When the person asks to edit or rewrite, change only what they asked for and keep the file's own voice.");
        sb.AppendLine(ValuePulse.Backend.API.Service.WorkStyle.Writing);
        sb.AppendLine(kind == "presentation" ? ValuePulse.Backend.API.Service.WorkStyle.Deck : ValuePulse.Backend.API.Service.WorkStyle.Document);
        if (!string.IsNullOrWhiteSpace(selection))
        {
            sb.AppendLine();
            sb.AppendLine("Selected text (the request is about this):");
            sb.AppendLine(selection.Length > 8000 ? selection[..8000] : selection);
        }
        sb.AppendLine();
        sb.AppendLine("File content:");
        sb.AppendLine(string.IsNullOrWhiteSpace(doc) ? "(empty)" : doc);
        sb.AppendLine();
        sb.AppendLine("Request: " + prompt.Trim());
        var raw = await _ai.GetChatCompletionAsync(sb.ToString(), new AiModelRequestContext
        {
            CompanyId = companyId > 0 ? companyId : null, ComponentId = "workiq-assistant", ComponentName = "WorkIQ Assistant", TierKey = "tier2",
        }, ct);
        var html = ValuePulse.Backend.API.Service.WorkStyle.Clean((raw ?? "").Trim()) ?? "";
        if (html.StartsWith("```")) html = html.Trim('`').Replace("html\n", "", StringComparison.OrdinalIgnoreCase).Trim();
        return html;
    }
}
