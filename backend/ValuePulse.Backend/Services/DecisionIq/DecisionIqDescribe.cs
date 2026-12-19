using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Services.DecisionIq;

// ------------------------------------------------------------------ API shapes

/// <summary>A plain-words request, and (at most once) the answer to the one question the proposal asked.</summary>
public sealed class DescribeRequest
{
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("answer")] public DescribeAnswer? Answer { get; set; }
}

public sealed class DescribeAnswer
{
    /// <summary>objective | dataset</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("dataset")] public string? Dataset { get; set; }
    [JsonPropertyName("value")] public string Value { get; set; } = "";
}

public sealed class DescribeOption
{
    [JsonPropertyName("value")] public string Value { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
}

public sealed class DescribeQuestion
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("dataset")] public string? Dataset { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("options")] public List<DescribeOption> Options { get; set; } = new();
}

/// <summary>
/// What the planner reviews: a draft scenario (nothing saved, nothing run) and the review list that accounts for every
/// part of the request. Either a question (with nothing else) or a proposal.
/// </summary>
public sealed class DescribeProposal
{
    [JsonPropertyName("question")] public DescribeQuestion? Question { get; set; }
    /// <summary>false when no existing template fits: nothing to save, every part is listed as not included</summary>
    [JsonPropertyName("runnable")] public bool Runnable { get; set; }
    [JsonPropertyName("template")] public string? Template { get; set; }
    [JsonPropertyName("templateName")] public string? TemplateName { get; set; }
    [JsonPropertyName("templateReason")] public string? TemplateReason { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("request")] public string Request { get; set; } = "";
    [JsonPropertyName("bindings")] public List<DatasetBinding> Bindings { get; set; } = new();
    [JsonPropertyName("objective")] public JsonElement? Objective { get; set; }
    [JsonPropertyName("review")] public List<ReviewItem> Review { get; set; } = new();
    [JsonPropertyName("included")] public int Included => Review.Count(r => r.Group == ReviewItem.Included);
    [JsonPropertyName("assumed")] public int Assumed => Review.Count(r => r.Group == ReviewItem.Assumed);
    [JsonPropertyName("notIncluded")] public int NotIncluded => Review.Count(r => r.Group == ReviewItem.NotIncluded);
}

// ------------------------------------------------------------------ understanding the words

/// <summary>One part of the request: the objective, one constraint, or something the proposer could not place.</summary>
public sealed class RequestPart
{
    public string Text { get; set; } = "";
    /// <summary>objective | constraint | other</summary>
    public string Kind { get; set; } = "other";
    /// <summary>The decision-rule shape (rules.py KINDS) a constraint maps to; null = no rule shape expresses it.</summary>
    public string? Metric { get; set; }
    public double? Limit { get; set; }
    /// <summary>min | max, for objectives</summary>
    public string? Sense { get; set; }
    /// <summary>Set when the words fit more than one reading and one was picked: said to the planner as an assumption.</summary>
    public string? Assumption { get; set; }
}

/// <summary>
/// Splits a request into parts and reads each one. Deterministic: the same words always give the same parts, and the
/// vocabulary is closed (the rule shapes DecisionIQ enforces), so a part nobody can express stays visible as such.
/// </summary>
public static class RequestParser
{
    private static readonly Regex Splitter = new(
        @"\s*(?:[;\n]|,|\.\s|\b(?:then|but|while)\b|\band\s+(?=(?:no|nobody|never|not|at\s+(?:most|least)|must|without|with|keep|ensure|each|every|all|max|min|maximum|minimum|\d)\b))\s*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Min = new(@"\b(lowest|cheapest|minimi[sz]e|minimi[sz]ing|minimum|least|fewest|smallest|reduce|reducing|cut)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Max = new(@"\b(maximi[sz]e|maximi[sz]ing|highest|greatest|most|best|largest|increase)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Cap = new(@"\b(over|more than|exceed\w*|at most|max|maximum|no more than|up to|under|not longer than|longer than|cap(?:ped)?|within|limit(?:ed)?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Number = new(@"(\d+(?:\.\d+)?)\s*((?:hours?|hrs?|h|days?|legs?|segments?|flights?|percent)\b|%)?",RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Strong = new(@"\b(must|never|nobody|no one|cannot|can't|without|not|no|at most|at least|no more than|no less than|more than|less than)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Rule = new(@"\b(must|never|no|nobody|not|without|always|cannot|can't|only|every|each|should|require[sd]?|need)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<RequestPart> Parse(string? text)
    {
        var parts = new List<RequestPart>();
        foreach (var raw in Splitter.Split(text ?? ""))
        {
            var t = raw.Trim(' ', '.', '\t', '\r');
            if (t.Length > 0) parts.Add(Read(t));
        }
        return parts;
    }

    public static RequestPart Read(string t)
    {
        var l = t.ToLowerInvariant();
        var part = new RequestPart { Text = t };
        var num = Number.Match(l);
        double? n = num.Success && double.TryParse(num.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
        var unit = num.Success ? num.Groups[2].Value : "";
        var hours = unit.StartsWith('h');
        var days = unit.StartsWith("day");
        var pct = unit is "%" or "percent";

        string? metric = null;
        string? assumption = null;
        if (n != null && Regex.IsMatch(l, @"\b(legs?|segments?|stops?|flights?)\b") && Regex.IsMatch(l, @"\b(per|in a|each|one)\s+(duty|day|shift)\b|\bduty\b") && !hours)
            metric = "max_tasks_in_duty";
        else if (n != null && hours && Regex.IsMatch(l, @"\brest\b|time off|off between|between (duties|shifts)|turnaround"))
            metric = "min_rest_before_duty";
        else if (n != null && days && Regex.IsMatch(l, @"consecutive|in a row"))
            metric = "max_consecutive_duty_days";
        else if (n != null && hours && Regex.IsMatch(l, @"\b(week|weekly|rolling|month|monthly)\b"))
            metric = "max_work_rolling";
        else if (n != null && days && Regex.IsMatch(l, @"\b(week|weekly|month|monthly|any)\b"))
            metric = "max_duties_in_window";
        else if (n != null && pct && Regex.IsMatch(l, @"\b(fill|demand|served|serve)\b"))
            metric = "min_fill_rate";
        else if (n != null && pct && Regex.IsMatch(l, @"\b(supplier|source|sourced|single plant)\b"))
            metric = "max_source_share";
        else if (n != null && pct && Regex.IsMatch(l, @"\b(capacity|utili[sz]ation)\b"))
            metric = "max_capacity_utilization";
        else if (n != null && hours && Cap.IsMatch(l))
        {
            if (Regex.IsMatch(l, @"\b(flight|flying|block|driv\w*|working|work time|flight time)\b")) metric = "max_work_in_duty";
            else
            {
                metric = "max_duty_span";
                assumption = $"“{t}” is read as the longest duty: {n:0.##} hours from report to release.";
            }
        }
        else if (Regex.IsMatch(l, @"\b(qualified|qualification|rated|type rating|certified for)\b"))
            metric = "qualification";

        if (metric != null)
        {
            part.Kind = "constraint";
            part.Metric = metric;
            part.Limit = metric == "qualification" ? null : n;
            part.Assumption = assumption;
            return part;
        }
        // a limit in words the vocabulary does not cover ("rotated by seniority", "never two nights in a row") stays a constraint
        if (Strong.IsMatch(l)) { part.Kind = "constraint"; return part; }
        var o = Regex.Replace(l, @"\bat (most|least)\b", " ");
        if (Min.IsMatch(o)) { part.Kind = "objective"; part.Sense = "min"; return part; }
        if (Max.IsMatch(o)) { part.Kind = "objective"; part.Sense = "max"; return part; }
        if (Rule.IsMatch(l)) { part.Kind = "constraint"; return part; }
        return part;
    }
}

// ------------------------------------------------------------------ proposing

/// <summary>A template with the bindings the person's readable data supports.</summary>
public sealed class TemplateCandidate
{
    public TemplateSpecDto Spec { get; set; } = new();
    public JsonElement Raw { get; set; }
    /// <summary>Bindings suggested from the entities the person can read.</summary>
    public List<DatasetBinding> Suggested { get; set; } = new();
    /// <summary>Datasets where two or more readable entities fit about equally (first = the one chosen).</summary>
    public Dictionary<string, List<DatasetBinding>> Ties { get; set; } = new();
    /// <summary>Dataset → entity the person cannot read that would have been bound.</summary>
    public Dictionary<string, string> Unreadable { get; set; } = new();
}

public static class DecisionIqDescribe
{
    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "to", "of", "at", "for", "and", "or", "in", "on", "with", "by", "is", "are", "be", "it", "that", "this", "my", "our", "all",
        "nobody", "over", "under", "hours", "hour", "hrs", "days", "day", "no", "more", "than", "must", "should", "never", "not", "without", "from", "as",
        "lowest", "highest", "most", "least", "minimise", "minimize", "maximise", "maximize", "best", "fewest", "make", "get", "want", "need", "please", "any", "per", "each", "every",
    };

    private static string Stem(string w) => w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss") ? w[..^1] : w;

    internal static HashSet<string> Tokens(params string?[] texts) =>
        texts.Where(t => !string.IsNullOrWhiteSpace(t))
            .SelectMany(t => Regex.Matches(Regex.Replace(t!, "([a-z0-9])([A-Z])", "$1 $2").Replace('_', ' '), "[A-Za-z]{3,}").Select(m => Stem(m.Value.ToLowerInvariant())))
            .Where(w => !Stop.Contains(w)).ToHashSet();

    private static string Clip(string s, int n) => s.Length <= n ? s : s[..n].TrimEnd() + "…";

    private static string Hours(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static List<(string Name, string Label, string Sense, string Words)> ObjectivesOf(JsonElement raw)
    {
        var list = new List<(string, string, string, string)>();
        if (raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("objectives", out var os) && os.ValueKind == JsonValueKind.Array)
            foreach (var o in os.EnumerateArray())
            {
                string S(string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                var name = S("name");
                if (name.Length > 0) list.Add((name, S("label").Length > 0 ? S("label") : name, S("sense").Length > 0 ? S("sense") : "min", $"{name} {S("label")} {S("description")}"));
            }
        return list;
    }

    /// <summary>
    /// A dataset whose best match (over the whole ontology) is an entity the person cannot read is left unbound and said so.
    /// The readable-only suggestion would otherwise fall back to the next-closest entity (e.g. Aircraft → Disruption,
    /// both have a tail number): a binding to data that is not what the template needs, chosen because the right data is hidden.
    /// </summary>
    public static void WithholdUnreadable(TemplateCandidate c, IEnumerable<DatasetBinding> bestOverAll, IReadOnlyDictionary<string, string> unreadable)
    {
        foreach (var b in bestOverAll)
        {
            if (b.EntityKey == null || !unreadable.TryGetValue(b.EntityKey, out var name)) continue;
            c.Unreadable[b.Dataset] = name;
            c.Suggested.RemoveAll(x => x.Dataset == b.Dataset);
            c.Ties.Remove(b.Dataset);
        }
    }

    private static double? LimitOf(DecisionRule r) =>
        r.Params is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("limit", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetDouble() : null;

    /// <summary>
    /// Turns the parts of a request into a draft scenario and a review list. Pure: nothing is read, saved or run here.
    /// Every part lands in exactly one group of the list; a part the chosen template cannot express is never dropped.
    /// </summary>
    public static DescribeProposal Propose(string text, DescribeAnswer? answer, List<RequestPart> parts, List<TemplateCandidate> templates, List<DecisionRule> rules)
    {
        var proposal = new DescribeProposal { Request = text };
        var n = 0;
        ReviewItem Item(string group, string kind, string part, string? landed, string? note) =>
            new() { Id = "r" + ++n, Group = group, Kind = kind, Part = part, Landed = landed, Note = note };

        // 1. the closest existing template (never a new one)
        var requestTokens = Tokens(parts.Select(p => p.Text).ToArray());
        var metrics = parts.Where(p => p.Metric != null).Select(p => p.Metric!).ToHashSet();
        var scored = templates.Select(t =>
        {
            var words = Tokens(t.Spec.Name, t.Spec.Category, t.Spec.Description, string.Join(" ", t.Spec.Datasets.SelectMany(d => new[] { d.Name, d.Label }.Concat(d.Hints))),
                string.Join(" ", ObjectivesOf(t.Raw).Select(o => o.Words)),
                string.Join(" ", (t.Spec.Rules?.Kinds ?? new()).Where(metrics.Contains).Select(k => k + " rest rule")));
            var hits = requestTokens.Where(words.Contains).OrderBy(w => w).ToList();
            var supported = metrics.Count(m => t.Spec.Rules?.Kinds.Contains(m) == true);
            var fit = t.Spec.Datasets.Count(d => d.Required) is var req and > 0 ? (double)t.Spec.Datasets.Count(d => d.Required && t.Suggested.Any(b => b.Dataset == d.Name)) / req : 1;
            return (Template: t, Hits: hits, Score: hits.Count + supported * 1.5 + fit * 0.5);
        }).OrderByDescending(x => x.Score).ToList();
        var top = scored.FirstOrDefault();
        if (top.Template == null || top.Hits.Count < 2)
        {
            // nothing fits: no scenario, and every part still shown
            proposal.TemplateReason = "No existing template fits this request. DecisionIQ does not write new templates or solver code.";
            foreach (var p in parts)
                proposal.Review.Add(Item(ReviewItem.NotIncluded, p.Kind == "other" ? "other" : p.Kind == "objective" ? "objective" : "rule", p.Text, null, "No existing template fits this request."));
            return proposal;
        }
        var tpl = top.Template;
        var spec = tpl.Spec;
        proposal.Template = spec.Id;
        proposal.TemplateName = spec.Name;
        proposal.TemplateReason = $"Closest template: {spec.Name}. It matched “{string.Join("”, “", top.Hits.Take(5))}”" +
                                  (metrics.Count(m => spec.Rules?.Kinds.Contains(m) == true) is > 0 and var k ? $" and {k} of the limits you named." : ".");

        // 2. objective: one question at most, for the objective first, then a key dataset
        var objectives = ObjectivesOf(tpl.Raw);
        var objParts = parts.Where(p => p.Kind == "objective").ToList();
        string? chosenObjective = null;
        var objAmbiguous = new List<(string Name, string Label, string Sense, string Words)>();
        RequestPart? objPart = objParts.FirstOrDefault();
        if (objPart != null && objectives.Count > 0)
        {
            var pt = Tokens(objPart.Text);
            var candidates = objectives.Where(o => objPart.Sense == null || o.Sense == objPart.Sense).ToList();
            var scoredObj = candidates.Select(o => (O: o, S: pt.Count(Tokens(o.Words).Contains))).OrderByDescending(x => x.S).ToList();
            if (scoredObj.Count > 0 && scoredObj[0].S > 0 && (scoredObj.Count == 1 || scoredObj[0].S > scoredObj[1].S)) chosenObjective = scoredObj[0].O.Name;
            else if (candidates.Count == 1) chosenObjective = candidates[0].Name;
            else objAmbiguous = scoredObj.Count > 0 && scoredObj[0].S > 0 ? scoredObj.Where(x => x.S == scoredObj[0].S).Select(x => x.O).ToList() : candidates;
        }
        if (answer is { Kind: "objective" } && objectives.Any(o => o.Name == answer.Value)) { chosenObjective = answer.Value; objAmbiguous.Clear(); }

        if (objAmbiguous.Count > 1 && answer == null)
        {
            proposal.Question = new DescribeQuestion
            {
                Kind = "objective",
                Text = $"What should the plan optimise for “{Clip(objPart!.Text, 80)}”?",
                Options = objAmbiguous.Take(4).Select(o => new DescribeOption { Value = o.Name, Label = o.Label }).ToList(),
            };
            return proposal;
        }
        if (objAmbiguous.Count > 1) chosenObjective = objAmbiguous[0].Name; // already asked once: the first reading, said below

        // key dataset with two equally good entities: the one question left (only when the objective needed none)
        var bindings = tpl.Suggested.Select(b => new DatasetBinding { Dataset = b.Dataset, EntityKey = b.EntityKey, EntityName = b.EntityName, TableId = b.TableId, Table = b.Table, Fields = new(b.Fields) }).ToList();
        var tieNotes = new Dictionary<string, string>();
        foreach (var (ds, alts) in tpl.Ties)
        {
            var dataset = spec.Datasets.FirstOrDefault(d => d.Name == ds);
            if (dataset == null || !dataset.Required) continue;
            if (answer is { Kind: "dataset" } a && a.Dataset == ds && alts.FirstOrDefault(x => x.EntityKey == a.Value) is { } picked)
            {
                bindings[bindings.FindIndex(b => b.Dataset == ds)] = picked;
                tieNotes[ds] = $"You chose {picked.EntityName} for {dataset.Label}.";
            }
            else if (answer == null && proposal.Question == null)
            {
                proposal.Question = new DescribeQuestion
                {
                    Kind = "dataset", Dataset = ds,
                    Text = $"Which data should be used for {dataset.Label}?",
                    Options = alts.Take(4).Select(x => new DescribeOption { Value = x.EntityKey ?? "", Label = x.EntityName ?? x.Table ?? "" }).ToList(),
                };
                return proposal;
            }
            else tieNotes[ds] = $"{alts[0].EntityName} was used for {dataset.Label}; {string.Join(", ", alts.Skip(1).Select(x => x.EntityName))} fit about as well.";
        }

        // 3. review list: objective
        if (objPart != null)
        {
            if (chosenObjective == null)
                proposal.Review.Add(Item(ReviewItem.NotIncluded, "objective", objPart.Text, null, $"{spec.Name} has no objective that reads this ({(objPart.Sense == "max" ? "maximising" : "minimising")})."));
            else
            {
                var o = objectives.First(x => x.Name == chosenObjective);
                proposal.Objective = JsonSerializer.SerializeToElement(new { mode = "single", kpi = o.Name });
                if (answer is { Kind: "objective" } || objAmbiguous.Count > 1)
                    proposal.Review.Add(Item(ReviewItem.Assumed, "objective", objPart.Text, $"Objective · {o.Label}", $"You chose “{o.Label}” as what to optimise."));
                else
                    proposal.Review.Add(Item(ReviewItem.Included, "objective", objPart.Text, $"Objective · {o.Label}", null));
            }
            foreach (var extra in objParts.Skip(1))
                proposal.Review.Add(Item(ReviewItem.NotIncluded, "objective", extra.Text, null, "Only one objective is set at a time; add this one in the Objective section if it should be a target or a later step."));
        }
        else if (objectives.Count > 0)
        {
            proposal.Review.Add(Item(ReviewItem.Assumed, "objective", "No objective was stated", "Objective · weighted (template default)",
                $"The template default is used: {string.Join(", ", objectives.Take(3).Select(o => o.Label))}."));
        }

        // 4. every other part
        foreach (var p in parts)
        {
            if (p.Kind == "objective") continue;
            if (p.Kind == "constraint")
            {
                proposal.Review.Add(Rule(p, tpl, bindings, rules, Item));
                continue;
            }
            // words about the task itself ("assign crews to flights") shape the template choice; anything else is not placed
            var overlap = Tokens(p.Text).Where(top.Hits.Contains).ToList();
            proposal.Review.Add(overlap.Count > 0
                ? Item(ReviewItem.Included, "template", p.Text, $"Template · {spec.Name}", "Used to choose the template.")
                : Item(ReviewItem.NotIncluded, "other", p.Text, null, "DecisionIQ could not tell what to decide or limit here. Nothing was built from it."));
        }

        // 5. data bindings, one item per template dataset
        foreach (var ds in spec.Datasets)
        {
            var b = bindings.FirstOrDefault(x => x.Dataset == ds.Name);
            if (b == null || string.IsNullOrWhiteSpace(b.EntityKey))
            {
                if (tpl.Unreadable.TryGetValue(ds.Name, out var hidden))
                    proposal.Review.Add(Item(ReviewItem.NotIncluded, "data", ds.Label, null, $"You cannot read {hidden}, so it was not bound."));
                else if (ds.Required)
                    proposal.Review.Add(Item(ReviewItem.NotIncluded, "data", ds.Label, null, "No data in this product matches it. Bind one in the editor."));
                continue;
            }
            var missing = ds.Fields.Where(f => f.Required && !b.Fields.ContainsKey(f.Name)).Select(f => f.Label).ToList();
            if (missing.Count > 0)
                proposal.Review.Add(Item(ReviewItem.NotIncluded, "data", ds.Label, $"Data · {ds.Label} → {b.EntityName}", $"Columns still to choose: {string.Join(", ", missing)}."));
            else if (tieNotes.TryGetValue(ds.Name, out var tie))
                proposal.Review.Add(Item(ReviewItem.Assumed, "data", ds.Label, $"Data · {ds.Label} → {b.EntityName}", tie));
            else
                proposal.Review.Add(Item(ReviewItem.Included, "data", ds.Label, $"Data · {ds.Label} → {b.EntityName}", null));
        }

        proposal.Bindings = bindings;
        proposal.Runnable = true;
        proposal.Name = Clip($"{spec.Name} · {Regex.Replace(text.Trim(), @"\s+", " ")}", 120);
        return proposal;
    }

    /// <summary>A constraint: included when an enabled ontology rule of that shape and limit applies to the bound people or things.</summary>
    private static ReviewItem Rule(RequestPart p, TemplateCandidate tpl, List<DatasetBinding> bindings, List<DecisionRule> rules,
        Func<string, string, string, string?, string?, ReviewItem> item)
    {
        var kinds = tpl.Spec.Rules?.Kinds ?? new List<string>();
        if (p.Metric == null)
            return item(ReviewItem.NotIncluded, "rule", p.Text, null, "No decision-rule type in DecisionIQ expresses this, so it is not part of the scenario.");
        if (!kinds.Contains(p.Metric))
            return item(ReviewItem.NotIncluded, "rule", p.Text, null, $"{tpl.Spec.Name} does not enforce this kind of limit.");
        var subjects = tpl.Spec.Rules?.Subjects ?? new List<string>();
        var applying = rules.Where(r => r.Enabled && r.Kind == p.Metric
                                        && subjects.Any(s => bindings.Any(b => b.Dataset == s && b.EntityKey == r.AppliesTo))).ToList();
        if (applying.Count == 0)
            return item(ReviewItem.NotIncluded, "rule", p.Text, null,
                "The ontology has no enabled rule of this kind for the bound data. Add it under Decision rules (needs update rights on the product), then describe it again.");
        if (p.Limit == null)
        {
            var q = applying[0];
            return item(ReviewItem.Included, "rule", p.Text, $"Decision rules · {q.Name}", "Enforced by the ontology rule.");
        }
        var exact = applying.FirstOrDefault(r => LimitOf(r) is { } l && Math.Abs(l - p.Limit.Value) < 1e-9);
        if (exact != null)
        {
            var how = exact.Severity == "soft" ? "soft: allowed at a penalty" : "hard: never broken";
            var note = $"Enforced by the ontology rule “{exact.Name}” ({how})." + (p.Assumption != null ? " " + p.Assumption : "");
            return item(p.Assumption != null ? ReviewItem.Assumed : ReviewItem.Included, "rule", p.Text, $"Decision rules · {exact.Name}", note);
        }
        var other = applying[0];
        var theirs = LimitOf(other);
        return item(ReviewItem.NotIncluded, "rule", p.Text, null, theirs == null
            ? $"The ontology rule “{other.Name}” does not use a single limit ({Hours(p.Limit.Value)} cannot be confirmed). Change it under Decision rules."
            : $"The ontology rule “{other.Name}” limits this to {Hours(theirs.Value)}, not {Hours(p.Limit.Value)}. Rules belong to the product: change it under Decision rules, then describe it again.");
    }
}
