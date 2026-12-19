using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.DecisionIq;

/// <summary>
/// "Describe it in words": reads the person's request, picks the closest existing template and proposes bindings, an
/// objective and which decision rules apply, accounting for every part of the request. It builds a draft only: nothing
/// is saved and nothing runs. It sees only the data the requesting person can read, and writes no solver code.
/// </summary>
public sealed class DecisionIqDescriber
{
    private static readonly string[] RuleKinds =
    {
        "qualification", "max_tasks_in_duty", "max_duty_span", "max_work_in_duty", "min_rest_before_duty", "max_work_rolling",
        "min_time_off_in_window", "max_duties_in_window", "max_consecutive_duty_days", "max_capacity_utilization", "max_source_share",
        "min_fill_rate", "max_continuous_work",
    };

    private readonly DecisionIqService _service;
    private readonly AppDbContext _db;
    private readonly OpenAIService _ai;
    private readonly ICurrentUserContext _user;
    private readonly AccessEventLog _audit;
    private readonly ILogger<DecisionIqDescriber> _log;

    public DecisionIqDescriber(DecisionIqService service, AppDbContext db, OpenAIService ai, ICurrentUserContext user, AccessEventLog audit, ILogger<DecisionIqDescriber> log)
    { _service = service; _db = db; _ai = ai; _user = user; _audit = audit; _log = log; }

    /// <param name="canQueryProduct">whether the person may read a data product's data (asset products on a table gate its entity)</param>
    public async Task<DescribeProposal> ProposeAsync(long productId, DescribeRequest req, Func<long, Task<bool>> canQueryProduct, CancellationToken ct)
    {
        var text = Regex.Replace(req.Text ?? "", @"\s+", " ").Trim();
        if (text.Length == 0) throw new DecisionIqException(400, "Describe the decision you want to plan.");
        if (text.Length > 1000) throw new DecisionIqException(400, "Keep the description under 1000 characters.");
        var (ontology, rules, specs) = await _service.LoadDescribeBasisAsync(productId, ct);

        // only data the person can read: an entity on a table whose data products they cannot query is left out
        var unreadable = await UnreadableEntitiesAsync(ontology, canQueryProduct, ct);
        var readable = new DecisionOntologyDto
        {
            Version = ontology.Version, Certified = ontology.Certified, CertifiedBy = ontology.CertifiedBy, CertifiedAt = ontology.CertifiedAt,
            CertifiedVersion = ontology.CertifiedVersion, Entities = ontology.Entities.Where(e => !unreadable.ContainsKey(e.Key)).ToList(),
        };
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var candidates = new List<TemplateCandidate>();
        foreach (var raw in specs)
        {
            var spec = raw.Deserialize<TemplateSpecDto>(json)!;
            var ties = new Dictionary<string, List<DatasetBinding>>();
            var c = new TemplateCandidate { Spec = spec, Raw = raw, Suggested = DecisionIqService.Suggest(spec, readable, ties), Ties = ties };
            if (unreadable.Count > 0)
                foreach (var b in DecisionIqService.Suggest(spec, ontology))
                    if (b.EntityKey != null && unreadable.TryGetValue(b.EntityKey, out var name) && c.Suggested.All(x => x.Dataset != b.Dataset))
                        c.Unreadable[b.Dataset] = name;
            candidates.Add(c);
        }

        var parts = RequestParser.Parse(text);
        if (parts.Any(p => p.Kind == "other")) await RefineAsync(parts, ct);

        var proposal = DecisionIqDescribe.Propose(text, req.Answer, parts, candidates, rules);
        // the log keeps counts only: the request itself stays in the tenant's own scenario
        await _audit.WriteAsync(_user.CompanyId, "decisioniq_scenario", productId.ToString(), _user.UserId, "decisioniq.propose", true, "web",
            detail: $"product={productId}; template={proposal.Template ?? "none"}; included={proposal.Included}; assumed={proposal.Assumed}; notIncluded={proposal.NotIncluded}; question={proposal.Question?.Kind ?? "none"}",
            collapse: false, ct: ct);
        return proposal;
    }

    /// <summary>Entities whose table belongs to data products the person cannot query: key → name.</summary>
    private async Task<Dictionary<string, string>> UnreadableEntitiesAsync(DecisionOntologyDto ontology, Func<long, Task<bool>> canQuery, CancellationToken ct)
    {
        static string Key(string? t) => (t ?? "").Trim() is var s && s.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? s[6..] : s;
        var keys = ontology.Entities.Select(e => Key(e.TableId)).Where(k => k.Length > 0).Distinct().ToList();
        var co = _user.CompanyId;
        var products = keys.Count == 0 ? new() : await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == co && p.RepositoryId != null && keys.Contains(p.RepositoryId)).Select(p => new { p.Id, p.RepositoryId }).ToListAsync(ct);
        var readable = new Dictionary<string, bool>();
        foreach (var g in products.GroupBy(p => p.RepositoryId!))
        {
            var ok = false;
            foreach (var p in g)
                if (await canQuery(p.Id)) { ok = true; break; }
            readable[g.Key] = ok;
        }
        // a table with no asset product of its own is read through the 360 product the person already has
        return ontology.Entities.Where(e => readable.TryGetValue(Key(e.TableId), out var ok) && !ok).ToDictionary(e => e.Key, e => e.Name);
    }

    /// <summary>
    /// Parts the word rules could not place are put to the model once, in a closed vocabulary (the rule shapes DecisionIQ
    /// enforces). A reading is kept only when its limit is a number written in the part itself. Any failure leaves the part
    /// as it was: it then shows as not included.
    /// </summary>
    private async Task RefineAsync(List<RequestPart> parts, CancellationToken ct)
    {
        var open = parts.Select((p, i) => (p, i)).Where(x => x.p.Kind == "other").ToList();
        try
        {
            var prompt = "Classify parts of an operations planner's request for an optimisation scenario. For each part answer whether it is an objective (min or max), " +
                         "a constraint, or neither. For a constraint give metric = one of [" + string.Join(", ", RuleKinds) + "] or null when none fits, and limit = the number written in the part or null.\n" +
                         "Parts:\n" + string.Join("\n", open.Select(x => $"{x.i}: {x.p.Text}")) +
                         "\nJSON array only: [{\"i\": <index>, \"kind\": \"objective|constraint|other\", \"sense\": \"min|max|null\", \"metric\": \"<kind>|null\", \"limit\": <number>|null}]";
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            var raw = await _ai.GetChatCompletionAsync(prompt, new AiModelRequestContext
            {
                CompanyId = _user.CompanyId, UserId = _user.UserId, SessionId = "diq-describe-" + Guid.NewGuid().ToString("N")[..10],
                ComponentId = "pulseiq-decisioniq", ComponentName = "PulseIQ · DecisionIQ", TierKey = "tier3", MaxTokens = 600,
            }, cts.Token) ?? "";
            using var doc = JsonDocument.Parse(Regex.Match(raw, @"\[[\s\S]*\]").Value);
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (!e.TryGetProperty("i", out var iv) || !iv.TryGetInt32(out var i) || open.All(x => x.i != i)) continue;
                var part = parts[i];
                var kind = e.TryGetProperty("kind", out var kv) ? kv.GetString() : null;
                var sense = e.TryGetProperty("sense", out var sv) && sv.ValueKind == JsonValueKind.String ? sv.GetString() : null;
                var metric = e.TryGetProperty("metric", out var mv) && mv.ValueKind == JsonValueKind.String ? mv.GetString() : null;
                double? limit = e.TryGetProperty("limit", out var lv) && lv.ValueKind == JsonValueKind.Number ? lv.GetDouble() : null;
                if (kind == "objective" && sense is "min" or "max") { part.Kind = "objective"; part.Sense = sense; }
                else if (kind == "constraint")
                {
                    part.Kind = "constraint";
                    part.Metric = metric != null && RuleKinds.Contains(metric) ? metric : null;
                    var written = limit != null && Regex.IsMatch(part.Text, $@"(?<![\d.]){Regex.Escape(limit.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))}(?![\d])");
                    part.Limit = part.Metric != null && part.Metric != "qualification" && written ? limit : null;
                    if (part.Metric != null && part.Metric != "qualification" && part.Limit == null) part.Metric = null; // a limit that is not in the words is not guessed
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.LogInformation("DecisionIQ describe: model reading not used ({Type})", ex.GetType().Name);
        }
    }
}
