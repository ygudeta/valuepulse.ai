using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Models.API.Explorer;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Explorer's AI helpers for grid columns: a formula from plain English (written with the company's KPI and glossary
/// definitions), and AI columns (a prompt answered for each distinct value of a column). Both are cheap-model calls
/// (tier 3), logged per company like every other AI call; the column endpoint reports what each batch cost.
/// </summary>
[ApiController]
[Route("explorer/ai")]
public class ExplorerAiController : ControllerBase
{
    /// <summary>Distinct values per call (the client sends a run in batches) and characters kept per value.</summary>
    public const int MaxBatch = 60, MaxValueChars = 600;

    private readonly OpenAIService _ai;
    private readonly IAiModelSelectionResolver _resolver;
    private readonly AiLocalModelCatalog _catalog;
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly IServiceProvider _services;
    private readonly ILogger<ExplorerAiController> _log;

    public ExplorerAiController(OpenAIService ai, IAiModelSelectionResolver resolver, AiLocalModelCatalog catalog, AppDbContext db,
        ICurrentUserContext user, IServiceProvider services, ILogger<ExplorerAiController> log)
    {
        _ai = ai; _resolver = resolver; _catalog = catalog; _db = db; _user = user; _services = services; _log = log;
    }

    public sealed class ColumnInfo
    {
        public string Name { get; set; } = "";
        public string? Type { get; set; }
        public List<string>? Samples { get; set; }
    }
    public sealed class SourceInfo
    {
        public string? From { get; set; }
        public string? Entity { get; set; }
    }
    public sealed class FormulaInput
    {
        public string Prompt { get; set; } = "";
        public List<ColumnInfo> Columns { get; set; } = new();
        /// <summary>the function library as signatures, one per line (the client's own list)</summary>
        public string? Functions { get; set; }
        public SourceInfo? Source { get; set; }
        /// <summary>a previous attempt that didn't parse, and why (one repair round)</summary>
        public string? Previous { get; set; }
        public string? Error { get; set; }
    }
    public sealed class ColumnInput
    {
        public string Prompt { get; set; } = "";
        /// <summary>text | category | number | yesno</summary>
        public string Kind { get; set; } = "text";
        public List<string>? Categories { get; set; }
        public List<string> Values { get; set; } = new();
    }

    // ---------------------------------------------------------------- formula from English

    [HttpPost("formula")]
    public async Task<IActionResult> Formula([FromBody] FormulaInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input?.Prompt)) return BadRequest(new { message = "Describe the column you want." });
        var definitions = await DefinitionsAsync(input.Source);
        var sb = new StringBuilder();
        sb.AppendLine("You write ONE formula for a calculated column in a data grid (Sigma-style formula language).");
        sb.AppendLine("Rules: columns go in square brackets exactly as named, e.g. [order_total]; text in double quotes; operators + - * / ^ % & = != < > <= >= AND OR NOT;");
        sb.AppendLine("only the functions listed below, with their argument order. Aggregates (Sum, Avg, PercentOfTotal, …) run over the current group; window functions (CumulativeSum, Lag, Rank, MovingAvg, …) run in the grid's row order.");
        sb.AppendLine("When the request names a business metric that has a definition below, follow that definition (it is the company's certified meaning), mapped onto these columns.");
        sb.AppendLine("Ratios: guard division by zero with If([den] = 0, Null, [num] / [den]) when the denominator can be zero. Rates as a fraction 0–1 (formatted as percent), not ×100.");
        sb.AppendLine();
        sb.AppendLine("Columns (name · type · sample values):");
        foreach (var c in input.Columns.Take(120))
            sb.AppendLine($"- [{c.Name}] · {c.Type} · {string.Join(", ", (c.Samples ?? new()).Take(3).Select(s => s.Length > 40 ? s[..40] : s))}");
        if (!string.IsNullOrWhiteSpace(definitions))
        {
            sb.AppendLine();
            sb.AppendLine("Business definitions (KPIs and glossary):");
            sb.AppendLine(definitions);
        }
        sb.AppendLine();
        sb.AppendLine("Functions:");
        sb.AppendLine(input.Functions?.Length > 12000 ? input.Functions[..12000] : input.Functions);
        sb.AppendLine();
        sb.AppendLine($"Request: {input.Prompt.Trim()}");
        if (!string.IsNullOrWhiteSpace(input.Previous))
            sb.AppendLine($"Your previous formula `{input.Previous}` failed: {input.Error}. Fix it.");
        sb.AppendLine();
        sb.AppendLine("Answer with JSON only: {\"name\": \"short column name in plain words\", \"formula\": \"the formula, without a leading = or name\", \"format\": \"auto|number|currency|percent\", \"explanation\": \"one sentence a business user understands\", \"definition\": \"the business definition you followed, or empty\"}");
        try
        {
            var ctx = Context("explorer-formula", "Explorer Formula Writer");
            var raw = await _ai.GetChatCompletionAsync(sb.ToString(), ctx, ct);
            var json = JsonOf(raw);
            return Ok(new
            {
                name = json?.GetPropertyOrDefault("name") ?? "",
                formula = (json?.GetPropertyOrDefault("formula") ?? "").Trim().TrimStart('='),
                format = json?.GetPropertyOrDefault("format") ?? "auto",
                explanation = json?.GetPropertyOrDefault("explanation") ?? "",
                definition = json?.GetPropertyOrDefault("definition") ?? "",
            });
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Explorer formula writer failed");
            return StatusCode(502, new { message = Friendly(ex) });
        }
    }

    // ---------------------------------------------------------------- AI column (one batch of distinct values)

    [HttpPost("column")]
    public async Task<IActionResult> Column([FromBody] ColumnInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input?.Prompt)) return BadRequest(new { message = "Write what the column should say about each row." });
        if (input.Values.Count == 0) return Ok(new { answers = Array.Empty<object>() });
        if (input.Values.Count > MaxBatch) return BadRequest(new { message = $"At most {MaxBatch} values per call." });
        var kind = (input.Kind ?? "text").ToLowerInvariant();
        var cats = (input.Categories ?? new()).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct().Take(40).ToList();
        var shape = kind switch
        {
            "category" when cats.Count > 0 => $"exactly one of: {string.Join(" | ", cats)} (or \"Other\" when none fits)",
            "number" => "a number only (no units, no text), or null when it cannot be told",
            "yesno" => "true or false",
            _ => "a short text (at most 12 words)",
        };
        var sb = new StringBuilder();
        sb.AppendLine("You fill one column of a table. For each input value below, apply the instruction and answer.");
        sb.AppendLine($"Instruction: {input.Prompt.Trim()}");
        sb.AppendLine($"Each answer is {shape}.");
        sb.AppendLine("Only use what the value says; when it doesn't say, answer null. No explanations.");
        sb.AppendLine();
        sb.AppendLine("Values (id: value):");
        for (var i = 0; i < input.Values.Count; i++)
        {
            var v = (input.Values[i] ?? "").Replace("\r", " ").Replace("\n", " ");
            sb.AppendLine($"{i + 1}: {(v.Length > MaxValueChars ? v[..MaxValueChars] + "…" : v)}");
        }
        sb.AppendLine();
        sb.AppendLine("Answer with JSON only: {\"answers\": {\"1\": answer, \"2\": answer, …}} with every id.");
        var prompt = sb.ToString();
        try
        {
            var ctx = Context("explorer-ai-column", "Explorer AI Column");
            var raw = await _ai.GetChatCompletionAsync(prompt, ctx, ct);
            var json = JsonOf(raw);
            var answers = new List<object?>();
            JsonElement map = default;
            var ok = json?.TryGetProperty("answers", out map) == true && map.ValueKind == JsonValueKind.Object;
            for (var i = 0; i < input.Values.Count; i++)
            {
                object? a = null;
                if (ok && map.TryGetProperty((i + 1).ToString(), out var e))
                    a = e.ValueKind switch
                    {
                        JsonValueKind.String => e.GetString(),
                        JsonValueKind.Number => e.GetDouble(),
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Null => null,
                        _ => e.ToString(),
                    };
                if (kind == "category" && a is string s && cats.Count > 0)
                    a = cats.FirstOrDefault(c => string.Equals(c, s.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Other";
                answers.Add(a);
            }
            // what the call cost: tokens estimated from the text (≈ 4 characters a token), priced from the model catalog
            var (model, inPrice, outPrice) = await PriceAsync(ctx, ct);
            double inTok = prompt.Length / 4.0, outTok = (raw?.Length ?? 0) / 4.0;
            return Ok(new
            {
                answers,
                model,
                usage = new { inputTokens = (int)inTok, outputTokens = (int)outTok },
                costUsd = inPrice == null ? (double?)null : Math.Round((inTok * inPrice.Value + outTok * (outPrice ?? 0)) / 1_000_000, 6),
            });
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Explorer AI column failed");
            return StatusCode(502, new { message = Friendly(ex) });
        }
    }

    // ---------------------------------------------------------------- helpers

    private AiModelRequestContext Context(string id, string name) => new()
    {
        CompanyId = _user.CompanyId,
        UserId = _user.UserId,
        SessionId = "explorer-" + Guid.NewGuid().ToString("N")[..12],
        ComponentId = id,
        ComponentName = name,
        TierKey = "tier3",
    };

    private async Task<(string? Model, double? In, double? Out)> PriceAsync(AiModelRequestContext ctx, CancellationToken ct)
    {
        try
        {
            var resolved = await _resolver.ResolveChatAsync(ctx, ct);
            var m = (string.IsNullOrWhiteSpace(resolved.ProviderId) ? null : _catalog.TryGetModel(resolved.ProviderId, resolved.ModelId ?? ""))
                    ?? _catalog.TryGetModel(resolved.ModelId ?? "");
            return (m?.Name ?? resolved.ModelId, (double?)m?.Costs?.Input, (double?)m?.Costs?.Output);
        }
        catch { return (null, null, null); }
    }

    /// <summary>The KPI and glossary definitions of the data product behind the query (a table's own 360 when it has one).</summary>
    private async Task<string?> DefinitionsAsync(SourceInfo? source)
    {
        try
        {
            if (source?.Entity == null) return null;
            var sources = new List<SourceRequest> { new SourceRequest { From = source.From ?? "repository", Entity = source.Entity } };
            if (string.Equals(source.From, "repository", StringComparison.OrdinalIgnoreCase))
            {
                var repo = source.Entity.Split('/').Last();
                var asset = await _db.Products.AsNoTracking().Where(p => p.RepositoryId == repo).Select(p => new { p.Id }).FirstOrDefaultAsync();
                if (asset != null)
                {
                    var holders = await _db.Products.AsNoTracking().Where(p => p.Kit == "360").Select(p => new { p.Id, p.Assets }).ToListAsync();
                    var owner = holders.FirstOrDefault(p => p.Assets != null && p.Assets.Contains(asset.Id))?.Id ?? asset.Id;
                    sources = new List<SourceRequest> { new SourceRequest { From = "product", Entity = owner.ToString() } };
                }
            }
            var svc = _services.GetService<ValuePulse.Backend.API.Hubs.Dashboard.DashboardBusinessContextService>();
            if (svc == null) return null;
            var knowledge = await svc.LoadAsync(new OrchestrationContext { TenantId = _user.CompanyId, UserId = _user.UserId, Sources = sources });
            if (knowledge == null || knowledge.IsEmpty) return null;
            var lines = knowledge.Metrics.Take(40)
                .Select(m => $"- {m.Name} ({m.Source}){(m.Formula != null ? " = " + m.Formula : "")}{(m.Meaning != null ? " — " + m.Meaning : "")}")
                .Concat(knowledge.ProductGlossaries.Select(g => g.Glossary).Concat(knowledge.TableGlossaries.Values.Select(v => v.Glossary))
                    .SelectMany(g => g.Terms).Distinct().Take(40).Select(t => "- " + t));
            var text = string.Join("\n", lines);
            return text.Length > 8000 ? text[..8000] : text;
        }
        catch (Exception ex)
        {
            _log.LogInformation(ex, "No business definitions for the Explorer formula writer");
            return null;
        }
    }

    private static JsonElement? JsonOf(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var m = Regex.Match(raw, @"\{[\s\S]*\}");
        if (!m.Success) return null;
        try { return JsonDocument.Parse(m.Value).RootElement.Clone(); } catch { return null; }
    }

    private static string Friendly(Exception ex)
    {
        var m = ex.Message ?? "";
        if (m.Contains("credit balance", StringComparison.OrdinalIgnoreCase) || m.Contains("billing", StringComparison.OrdinalIgnoreCase))
            return "The AI provider account is out of credit. An administrator can add credit or pick another model under Settings → AI Models.";
        if (m.Contains("429") || m.Contains("rate limit", StringComparison.OrdinalIgnoreCase)) return "The AI model is busy right now. Try again in a minute.";
        return "The AI model could not answer: " + (m.Length > 200 ? m[..200] + "…" : m);
    }
}

internal static class JsonElementExtensions
{
    public static string? GetPropertyOrDefault(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString())
            : null;
}
