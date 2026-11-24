using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Connectors.AI;

namespace ValuePulse.Backend.API.Services.DecisionIq;

public sealed class DecisionAnswer
{
    public string Markdown { get; set; } = "";
    public string? Title { get; set; }
    /// <summary>The scenario and run the answer is about (opened from the answer).</summary>
    public List<(string Label, string Url)> Links { get; } = new();
    /// <summary>A what-if the person can review and run in DecisionIQ (nothing runs from chat).</summary>
    public (string Label, string Url, string Changes)? WhatIf { get; set; }
    public List<string> Next { get; } = new();
    public List<string> Used { get; } = new();
}

/// <summary>
/// PulseIQ's DecisionIQ analyst: answers questions about optimisation scenarios and their runs (cost vs baseline, which
/// decision rules bound, why a person or flight was planned the way it was, where a plan was published) from the stored
/// runs, and proposes what-ifs as links that open the scenario with the changes filled in, so a person reviews and runs
/// them. Read-only: it never runs or changes a scenario.
/// </summary>
public sealed class DecisionIqAgent
{
    private readonly DecisionIqService _service;
    private readonly OpenAIService _ai;
    private readonly ICurrentUserContext _user;
    private readonly ILogger<DecisionIqAgent> _log;

    public DecisionIqAgent(DecisionIqService service, OpenAIService ai, ICurrentUserContext user, ILogger<DecisionIqAgent> log)
    { _service = service; _ai = ai; _user = user; _log = log; }

    /// <summary>One line per scenario, for the supervisor (what DecisionIQ can answer about).</summary>
    public async Task<List<string>> CatalogAsync(Func<long, Task<bool>> canRead, CancellationToken ct)
    {
        try
        {
            var list = await _service.ListScenariosAsync(canRead, ct);
            return list.Take(30).Select(s => $"{s.Name} ({s.TemplateName}) on {s.Product}" + (s.LastRun == null ? ", never run" : $", last run {s.LastRun.At:MMM d}")).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "DecisionIQ catalog for PulseIQ failed"); return new(); }
    }

    private static string Clip(string? s, int n) => s == null ? "" : s.Length <= n ? s : s[..n] + "…";

    private async Task<string> AskAsync(string prompt, string tier, int maxTokens, CancellationToken ct) =>
        await _ai.GetChatCompletionAsync(prompt, new AiModelRequestContext
        {
            CompanyId = _user.CompanyId, UserId = _user.UserId, SessionId = "pulseiq-diq-" + Guid.NewGuid().ToString("N")[..10],
            ComponentId = "pulseiq-decisioniq", ComponentName = "PulseIQ · DecisionIQ", TierKey = tier, MaxTokens = maxTokens,
        }, ct) ?? "";

    public async Task<DecisionAnswer> AnswerAsync(string question, IReadOnlyList<string> history, Func<long, Task<bool>> canRead,
        Func<string, Task> step, CancellationToken ct)
    {
        var answer = new DecisionAnswer();
        await step("Looking through DecisionIQ scenarios...");
        var scenarios = await _service.ListScenariosAsync(canRead, ct);
        if (scenarios.Count == 0)
        {
            answer.Markdown = "There are no DecisionIQ scenarios you can open yet. Create one on the DecisionIQ page from a certified data product.";
            return answer;
        }

        // 1. which scenario the question is about
        var pick = new StringBuilder();
        pick.AppendLine("Pick the DecisionIQ optimisation scenario a question is about.");
        if (history.Count > 0) pick.AppendLine("Earlier questions in this chat: " + string.Join(" | ", history.TakeLast(3).Select(h => Clip(h, 160))));
        pick.AppendLine($"Question: {Clip(question, 1000)}");
        pick.AppendLine("Scenarios (key | name | kind | data product | last run):");
        foreach (var s in scenarios.Take(60))
            pick.AppendLine($"{s.Key} | {s.Name} | {s.TemplateName} | {s.Product} | {(s.LastRun == null ? "never run" : $"{s.LastRun.At:yyyy-MM-dd} {s.LastRun.Status}, {s.LastRun.Label} {s.LastRun.Optimized:0.##} vs baseline {s.LastRun.Baseline:0.##}")}");
        pick.AppendLine("Prefer a scenario that has been run, then the most recent. JSON only: {\"key\": \"<scenario key>\", \"why\": \"<6 words>\"}");
        ScenarioListItemDto? chosen = null;
        try
        {
            var raw = await AskAsync(pick.ToString(), "tier3", 200, ct);
            var key = Regex.Match(raw, "\"key\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
            chosen = scenarios.FirstOrDefault(s => s.Key == key);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "DecisionIQ scenario pick failed"); }
        chosen ??= scenarios.Where(s => s.LastRun != null).OrderByDescending(s => s.LastRun!.At).FirstOrDefault() ?? scenarios[0];
        var pid = long.Parse(chosen.ProductId);
        await step($"Reading {chosen.Name} on {chosen.Product}...");
        answer.Used.Add($"{chosen.Name} · {chosen.Product}");
        var scenarioUrl = $"/decisioniq/{chosen.ProductId}/{chosen.Key}";
        answer.Links.Add(($"Open {chosen.Name} in DecisionIQ", scenarioUrl));

        // 2. the scenario, its template's levers and its last run
        var detail = await _service.GetScenarioAsync(pid, chosen.Key, ct);
        var ws = await _service.GetWorkspaceAsync(pid, ct);
        var spec = ws.Templates.Select(t => t.Spec).FirstOrDefault(t => t.ValueKind == JsonValueKind.Object && t.TryGetProperty("id", out var id) && id.GetString() == chosen.Template);
        var specParams = spec is { ValueKind: JsonValueKind.Object } sp && sp.TryGetProperty("params", out var pa) && pa.ValueKind == JsonValueKind.Array
            ? pa.EnumerateArray().ToList() : new List<JsonElement>();
        DecisionRunDoc? run = null;
        if (chosen.LastRun?.RunKey is { Length: > 0 } rk)
            try { run = await _service.GetRunAsync(pid, rk, ct); } catch (DecisionIqException) { }

        var ctx = new StringBuilder();
        ctx.AppendLine($"Scenario: {chosen.Name} ({chosen.TemplateName}) on data product {chosen.Product}. Problem: {Clip(chosen.Problem, 300)}");
        if (!string.IsNullOrWhiteSpace(chosen.Description)) ctx.AppendLine("Description: " + Clip(chosen.Description, 300));
        ctx.AppendLine("Current what-if levers and costs (name: value; empty = read from data or template default):");
        var levers = new List<string>();
        foreach (var p in specParams)
        {
            var name = p.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            if (name.Length == 0) continue;
            levers.Add(name);
            var label = p.TryGetProperty("label", out var l) ? l.GetString() : name;
            var unit = p.TryGetProperty("unit", out var u) ? u.GetString() : "";
            var def = p.TryGetProperty("default", out var d) ? d.ToString() : "";
            var set = detail.Scenario.Params.TryGetValue(name, out var v) ? v.ToString() : "";
            ctx.AppendLine($"- {name} ({label}{(string.IsNullOrEmpty(unit) ? "" : ", " + unit)}): {(set.Length > 0 ? set : "(not set)")}{(def.Length > 0 ? $", default {def}" : "")}");
        }
        if (detail.Scenario.Objective is { } obj) ctx.AppendLine("Objective settings: " + Clip(obj.GetRawText(), 600));
        if (run == null) ctx.AppendLine("The scenario has never been run: there are no results yet.");
        else
        {
            ctx.AppendLine($"Last run {run.Key}: {run.StartedAt:yyyy-MM-dd HH:mm} UTC by {run.By}, status {run.Status}, engine {run.Engine}, solver {run.Solver}, ontology v{run.Ontology.Version}{(run.Ontology.CertifiedBy != null ? $" certified by {run.Ontology.CertifiedBy}" : "")}.");
            if (!string.IsNullOrEmpty(run.Error)) ctx.AppendLine("Error: " + Clip(run.Error, 400));
            foreach (var s in run.Steps)
                ctx.AppendLine($"Step: {s.Label}{(string.IsNullOrEmpty(s.Detail) ? "" : " — " + Clip(s.Detail, 300))}");
            foreach (var p in run.Published ?? new())
                ctx.AppendLine($"Published: {p.Table} → {p.Target} on {p.Connection} ({p.Rows} rows, {p.At:yyyy-MM-dd} by {p.By})");
            if (run.Result is { ValueKind: JsonValueKind.Object } r)
            {
                if (r.TryGetProperty("objective", out var o)) ctx.AppendLine("Objective: " + Clip(o.GetRawText(), 400));
                if (r.TryGetProperty("summary", out var sm)) ctx.AppendLine("Summary: " + Clip(sm.ToString(), 1200));
                if (r.TryGetProperty("kpis", out var kp)) ctx.AppendLine("KPIs (baseline = the plan before optimising): " + Clip(kp.GetRawText(), 2500));
                if (r.TryGetProperty("objectiveReport", out var orp)) ctx.AppendLine("Objective report: " + Clip(orp.GetRawText(), 1200));
                // tables: the rows that mention the question's words, else the first rows
                var words = Regex.Matches(question, @"[\p{L}\p{N}][\p{L}\p{N}_-]{2,}").Select(m => m.Value.ToLowerInvariant())
                    .Where(w => w is not ("the" or "and" or "why" or "what" or "which" or "how" or "was" or "for" or "who" or "plan" or "with")).ToHashSet();
                if (r.TryGetProperty("tables", out var ts) && ts.ValueKind == JsonValueKind.Array)
                    foreach (var t in ts.EnumerateArray())
                    {
                        var rows = t.TryGetProperty("rows", out var rr) && rr.ValueKind == JsonValueKind.Array ? rr.EnumerateArray().ToList() : new();
                        var hits = rows.Where(x => words.Any(w => x.GetRawText().ToLowerInvariant().Contains(w))).ToList();
                        var shown = (hits.Count is > 0 and <= 80 ? hits : rows).Take(t.GetProperty("key").GetString() == "rules" ? 40 : 30).ToList();
                        ctx.AppendLine($"Table {t.GetProperty("key").GetString()} \"{(t.TryGetProperty("title", out var ti) ? ti.GetString() : "")}\" ({rows.Count} rows{(hits.Count is > 0 and <= 80 ? $", {hits.Count} match the question" : "")}; showing {shown.Count}):");
                        foreach (var x in shown) ctx.AppendLine("  " + Clip(x.GetRawText(), 400));
                    }
            }
        }

        // 3. the answer
        await step("Explaining the plan...");
        var sb = new StringBuilder();
        sb.AppendLine("You are PulseIQ answering a business user about a DecisionIQ optimisation scenario (mathematical optimisation: a MIP/LP solved with HiGHS on the company's certified data, under decision rules from the ontology). Use ONLY the facts below; never invent numbers. Say \"the optimized plan\" vs \"the baseline\" (the plan before optimising). Quote rule names and citations when rules matter. If the data below can't answer, say what is missing and how to get it (e.g. run the scenario).");
        sb.AppendLine("Write short markdown: a one-line direct answer first, then 2-5 bullets with the key figures. Format money like $51,316. No preamble.");
        sb.AppendLine("If the user asks to try a change (\"what if demand rises 10%\", \"rerun with 12h rest\", \"allow 6 days\"), DO NOT claim results: propose it as a what-if using ONLY these lever names: " + (levers.Count > 0 ? string.Join(", ", levers) : "(none)") + ". The person reviews and runs it in DecisionIQ.");
        if (history.Count > 0) sb.AppendLine("Earlier in this chat: " + string.Join(" | ", history.TakeLast(3).Select(h => Clip(h, 160))));
        sb.AppendLine();
        sb.AppendLine(ctx.ToString());
        sb.AppendLine($"Question: {Clip(question, 1500)}");
        sb.AppendLine("JSON only: {\"title\": \"<4-8 words>\", \"markdown\": \"...\", \"whatIf\": null | {\"label\": \"<short, e.g. Demand +10%>\", \"params\": {\"<lever name>\": <number>}}, \"next\": [\"<2-3 short follow-up questions>\"]}");
        try
        {
            var raw = await AskAsync(sb.ToString(), "tier2", 3000, ct);
            var json = Regex.Match(raw, @"\{[\s\S]*\}").Value;
            JsonNode? root = null;
            try { root = JsonNode.Parse(json); }
            catch (JsonException)
            {
                // a cut-off or loosely quoted reply: keep its markdown and title rather than losing the answer
                Console.Error.WriteLine($"PulseIQ DecisionIQ: unreadable JSON ({raw.Length} chars): {Clip(raw, 300)}");
                string Field(string name) => Regex.Unescape(Regex.Match(raw, $"\"{name}\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)").Groups[1].Value);
                root = new JsonObject { ["title"] = Field("title"), ["markdown"] = Field("markdown") };
                if (string.IsNullOrWhiteSpace(root["markdown"]?.GetValue<string>())) root["markdown"] = Regex.Replace(raw, @"^\s*```\w*|```\s*$", "").Trim();
            }
            answer.Title = root?["title"]?.GetValue<string>();
            answer.Markdown = root?["markdown"]?.GetValue<string>() ?? "";
            foreach (var q in root?["next"]?.AsArray() ?? new JsonArray()) if (q?.GetValue<string>() is { Length: > 0 } t) answer.Next.Add(t);
            if (root?["whatIf"] is JsonObject wi && wi["params"] is JsonObject ps)
            {
                var valid = new JsonObject();
                foreach (var (k, v) in ps)
                    if (levers.Contains(k) && v is JsonValue jv && jv.TryGetValue<double>(out var num)) valid[k] = num;
                if (valid.Count > 0)
                {
                    var label = wi["label"]?.GetValue<string>() ?? "What-if";
                    var url = $"{scenarioUrl}?whatif={Uri.EscapeDataString(valid.ToJsonString())}&whatifLabel={Uri.EscapeDataString(label)}";
                    answer.WhatIf = ($"Review and run “{label}” in DecisionIQ", url, string.Join(", ", valid.Select(kv => $"{kv.Key} = {kv.Value}")));
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "PulseIQ DecisionIQ answer failed");
            Console.Error.WriteLine($"PulseIQ DecisionIQ answer failed: {ex.GetType().Name}: {ex.Message}");
            answer.Markdown = run == null
                ? $"**{chosen.Name}** on {chosen.Product} has not been run yet."
                : $"**{chosen.Name}** on {chosen.Product}: last run {run.StartedAt:MMM d} ({run.Status}). Open it in DecisionIQ for the full results.";
        }
        return answer;
    }
}
