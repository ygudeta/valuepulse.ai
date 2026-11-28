using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Services;

namespace ValuePulse.Backend.API.Services.BiCalculations;

/// <summary>
/// The calculated-field editor's "Describe it" mode: a request in plain words ("share of flights that were cancelled",
/// "routes whose cancel rate is above 6%") becomes a formula over the dataset's real fields and values. The formula is
/// then checked on the data like a typed one; when the check fails, the database's message goes back once for a fix.
/// The person sees the formula, the check result and a one-line explanation, and saves it or edits it.
/// </summary>
public sealed class CalcAssistant
{
    private readonly OpenAIService _ai;
    private readonly BoardFilteringService _boards;
    private readonly ICurrentUserContext _user;
    private readonly ILogger<CalcAssistant> _log;

    public CalcAssistant(OpenAIService ai, BoardFilteringService boards, ICurrentUserContext user, ILogger<CalcAssistant> log)
    {
        _ai = ai; _boards = boards; _user = user; _log = log;
    }

    public sealed record Suggestion(string Name, string Formula, string? Kind, string? Format, string? Explanation);

    public async Task<object> SuggestAsync(string boardId, string semantic, string ask, CancellationToken ct)
    {
        ask = (ask ?? "").Trim();
        if (ask.Length < 3) return new { ok = false, error = "Say what the field should calculate." };
        if (ask.Length > 600) ask = ask[..600];
        var catalog = await _boards.CalcCatalogAsync(boardId, semantic, ask);
        if (catalog == null) return new { ok = false, error = "The dataset of this field isn't available." };
        var (fields, dataset) = catalog.Value;

        var s = await AskAsync(Prompt(ask, dataset, fields, null, null), ct);
        if (s == null) return new { ok = false, error = "The assistant couldn't write a formula for that; try saying it another way." };
        var check = await _boards.CheckCalculationAsync(boardId, semantic, s.Formula, s.Kind);
        var ok = Ok(check);
        string? warning = null;
        // it ran but says nothing (0 everywhere, one label for every row): usually a text value that doesn't match
        if (ok && Suspicious(check) is { } hint)
        {
            var retry = await AskAsync(Prompt(ask, dataset, fields, s.Formula, hint), ct);
            var check2 = retry == null ? null : await _boards.CheckCalculationAsync(boardId, semantic, retry.Formula, retry.Kind);
            if (retry != null && check2 != null && Ok(check2) && Suspicious(check2) == null) { s = retry; check = check2; }
            else warning = hint;
        }
        if (!ok)
        {
            // one repair: the formula and the database's (or the checker's) message go back
            var retry = await AskAsync(Prompt(ask, dataset, fields, s.Formula, Error(check)), ct);
            if (retry != null)
            {
                var check2 = await _boards.CheckCalculationAsync(boardId, semantic, retry.Formula, retry.Kind);
                if (Ok(check2)) { s = retry; check = check2; ok = true; }
            }
        }
        return new { ok = true, name = s.Name, formula = s.Formula, kind = s.Kind, format = s.Format, explanation = s.Explanation, check, warning };
    }

    /// <summary>A check that ran but looks empty: a measure of 0 or nothing, or one value for every row.</summary>
    private static string? Suspicious(object check)
    {
        var c = JsonSerializer.SerializeToElement(check);
        if (c.TryGetProperty("kind", out var k) && k.GetString() == "measure" && c.TryGetProperty("value", out var v))
        {
            var n = v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.TryParse(v.ToString(), out var d) ? d : (double?)null;
            if (n is null or 0) return "It runs but gives 0 (or nothing) on all rows: a condition probably never matches, e.g. a text value spelled differently from the data.";
        }
        if (c.TryGetProperty("top", out var t) && t.ValueKind == JsonValueKind.Array && t.GetArrayLength() == 1)
            return "It runs but gives the same value on every row: a condition probably never matches, e.g. a text value spelled differently from the data.";
        return null;
    }

    private static bool Ok(object check) => JsonSerializer.SerializeToElement(check).TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True;
    private static string Error(object check) => JsonSerializer.SerializeToElement(check).TryGetProperty("error", out var e) ? e.ToString() : "";

    private async Task<Suggestion?> AskAsync(string prompt, CancellationToken ct)
    {
        try
        {
            var raw = await _ai.GetChatCompletionAsync(prompt, new AiModelRequestContext
            {
                CompanyId = _user.CompanyId, UserId = _user.UserId, SessionId = "calc-" + Guid.NewGuid().ToString("N")[..10],
                ComponentId = "bi-calc-assistant", ComponentName = "PulseBI Formula Assistant", TierKey = "tier2",
            }, ct);
            var json = Regex.Match(raw ?? "", @"\{[\s\S]*\}").Value;
            if (json.Length == 0) return null;
            var j = JsonDocument.Parse(json).RootElement;
            string? Str(string n) => j.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var formula = Str("formula");
            if (string.IsNullOrWhiteSpace(formula)) return null;
            var kind = Str("kind") is "measure" or "dimension" ? Str("kind") : null;
            var format = Str("format") is "number" or "percent" or "currency" ? Str("format") : "number";
            var name = Str("name") ?? "Calculated field";
            return new Suggestion(name.Length > 80 ? name[..80] : name, formula.Trim(), kind, format, Str("explanation"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Formula assistant failed: {Message}", ex.Message);
            return null;
        }
    }

    private static string Prompt(string ask, string dataset, List<(string Name, string Type, string? Label, string? Description, List<string> Values)> fields, string? previous, string? error)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You write ONE calculated field for a BI dashboard, in Tableau-style formula syntax, over a single table.");
        sb.AppendLine($"Table: {dataset}");
        sb.AppendLine("Fields (write them in square brackets exactly as named; values shown are the real most common ones):");
        foreach (var f in fields.Take(120))
        {
            sb.Append($"- [{f.Name}] {f.Type}");
            if (!string.IsNullOrWhiteSpace(f.Label) && !f.Label.Equals(f.Name, StringComparison.OrdinalIgnoreCase)) sb.Append($" \"{f.Label}\"");
            if (!string.IsNullOrWhiteSpace(f.Description)) sb.Append($" — {(f.Description.Length > 140 ? f.Description[..140] : f.Description)}");
            if (f.Values.Count > 0) sb.Append($" — values: {string.Join(", ", f.Values.Select(v => $"'{v}'"))}");
            sb.AppendLine();
        }
        sb.AppendLine();
        sb.AppendLine("Syntax you may use: [Field], + - * /, = <> < > <= >=, AND OR NOT, IF … THEN … ELSEIF … ELSE … END, IIF(test, a, b), CASE WHEN … END,");
        sb.AppendLine("SUM AVG MIN MAX COUNT(*) COUNT([f]) COUNTD([f]) ZN([f]) COALESCE NULLIF ROUND ABS, 'text', and levels of detail {FIXED [a], [b] : SUM([x])}");
        sb.AppendLine("(an aggregate per combination of a and b, on every row; only FIXED, not INCLUDE/EXCLUDE).");
        sb.AppendLine("Rules:");
        sb.AppendLine("- Use only the fields above and, for text comparisons, only the values shown (exact spelling and case).");
        sb.AppendLine("- A rate or share is a ratio of aggregates: SUM(IIF(test, 1, 0)) / COUNT(*), or with NULLIF(…, 0) when the divisor can be 0.");
        sb.AppendLine("- kind: measure if the formula aggregates (one number per group), dimension if it is a value per row (a band, a label, a flag).");
        sb.AppendLine("- format: percent for a 0-1 rate or share, currency for money, else number.");
        sb.AppendLine("- No SELECT, FROM, subqueries, comments or ';'. One expression only.");
        if (previous != null)
        {
            sb.AppendLine();
            sb.AppendLine($"Your previous formula failed: {previous}");
            sb.AppendLine($"Error: {error}");
            sb.AppendLine("Fix it.");
        }
        sb.AppendLine();
        sb.AppendLine($"Request: {ask}");
        sb.AppendLine();
        sb.AppendLine("Reply with JSON only: {\"name\": \"short field name\", \"formula\": \"…\", \"kind\": \"measure|dimension\", \"format\": \"number|percent|currency\", \"explanation\": \"one plain sentence on what it computes\"}");
        return sb.ToString();
    }
}
