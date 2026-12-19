using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Drafts a structured computed property from a plain sentence. Common phrasings are read directly (no model call, same
    /// answer every time); anything else goes to the model, which can only fill in the same structure. Either way the draft is
    /// data that the owner edits and that is checked and compiled like any other, never code that runs as written.
    /// </summary>
    public partial class OntologyGraphExplorerService
    {
        private static string Norm(string? s) => Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]+", "");

        private static string Singular(string s)
        {
            s = Norm(s);
            if (s.EndsWith("ies") && s.Length > 4) return s[..^3] + "y";
            if (s.EndsWith("ses") && s.Length > 4) return s[..^2];
            return s.EndsWith("s") && s.Length > 3 ? s[..^1] : s;
        }

        private static string TitleCase(string s)
        {
            s = Tidy(s).Trim(' ', '.', '?');
            return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
        }

        private static string CmpOp(string w) => w.ToLowerInvariant() switch
        {
            "more than" or "over" or "greater than" or "above" or ">" => "gt",
            "at least" or ">=" => "gte",
            "fewer than" or "less than" or "under" or "below" or "<" => "lt",
            "at most" or "<=" => "lte",
            _ => "eq",
        };

        public async Task<ComputedDraft> ComputedDraftAsync(string productId, string entityKey, string sentence, CancellationToken ct)
        {
            sentence = Tidy(sentence);
            if (sentence.Length == 0) throw Bad("Write the rule in a sentence first.");
            if (sentence.Length > 600) throw Bad("Keep the sentence under 600 characters.");
            var x = await ComputedCtxAsync(productId, entityKey);
            var links = new List<ExploreLinkInfoInternal>();
            foreach (var r in x.Rels.Where(r => r.SourceEntityId == x.C.Entity.Id || r.TargetEntityId == x.C.Entity.Id))
            {
                var other = r.SourceEntityId == x.C.Entity.Id ? r.TargetEntityId : r.SourceEntityId;
                var info = await LinkAsync(x, other);
                if (info != null && links.All(l => l.Other.Id != info.Other.Id)) links.Add(info);
            }
            var notes = new List<string>();
            var rule = ReadSentence(x, links, sentence, notes);
            if (rule.Conditions.Count == 0)
            {
                var viaModel = await DraftWithModelAsync(x, links, sentence, ct);
                if (viaModel != null) { rule = viaModel; notes.Add("Drafted by PulseIQ from your sentence; check every condition."); }
                else notes.Add("I couldn't turn that into conditions. Add them by hand below.");
            }
            var problems = new List<string>();
            try { await ValidateAsync(new CompCtx { ProductId = productId, C = x.C, All = x.All, Rels = x.Rels, ForSave = true, Defs = x.Defs }, rule); }
            catch (ExploreException ex) { problems.Add(ex.Message); }
            return new ComputedDraft(rule, notes, problems);
        }

        private static ComputedProperty ReadSentence(CompCtx x, List<ExploreLinkInfoInternal> links, string sentence, List<string> notes)
        {
            var m = Regex.Match(sentence, @"^(?<name>.+?)\s+(?:when|if|whenever|where)\s+(?<body>.+)$", RegexOptions.IgnoreCase);
            var name = m.Success ? Regex.Replace(m.Groups["name"].Value, @"^(?:a|an|the)\s+|\s+(?:is|are|=)$", "", RegexOptions.IgnoreCase) : "New rule";
            var body = m.Success ? m.Groups["body"].Value : sentence;
            var rule = new ComputedProperty { Name = TitleCase(name), Sentence = sentence, Combine = Regex.IsMatch(body, @"\sor\s", RegexOptions.IgnoreCase) && !Regex.IsMatch(body, @"\sand\s", RegexOptions.IgnoreCase) ? "any" : "all" };
            var n = 0;
            foreach (var raw in Regex.Split(body.Trim().TrimEnd('.', '?'), @"\s+(?:and|or)\s+|\s*,\s*", RegexOptions.IgnoreCase))
            {
                var clause = Tidy(raw);
                if (clause.Length == 0) continue;
                var cond = ReadClause(x, links, clause, notes);
                if (cond == null) { notes.Add($"I couldn't read \"{clause}\"."); continue; }
                cond.Id = $"c{++n}";
                rule.Conditions.Add(cond);
            }
            return rule;
        }

        private static ExploreLinkInfoInternal? FindLink(List<ExploreLinkInfoInternal> links, string noun)
        {
            var s = Singular(noun);
            if (s.Length == 0) return null;
            return links.FirstOrDefault(l => Singular(l.Other.Name) == s) ?? links.FirstOrDefault(l => Singular(l.Other.Name).EndsWith(s) || s.EndsWith(Singular(l.Other.Name)));
        }

        private static ExploreProp? FindProp(IEnumerable<ExploreProp> props, string text, string? kind = null)
        {
            var t = Norm(text);
            if (t.Length == 0) return null;
            var list = props.Where(p => kind == null || p.Kind == kind).ToList();
            return list.FirstOrDefault(p => Norm(p.Name) == t) ?? list.FirstOrDefault(p => Norm(p.Name).Contains(t) || (t.Length > 3 && t.Contains(Norm(p.Name))));
        }

        private static ComputedCondition? ReadClause(CompCtx x, List<ExploreLinkInfoInternal> links, string clause, List<string> notes)
        {
            var mm = Regex.Match(clause, @"^(?:has |have |had )?no (?<noun>[a-z][a-z ]*?)\s+(?:in|within|during|for|since)\s+(?:the\s+)?(?:last|past)?\s*(?<n>\d+)\s+days?$", RegexOptions.IgnoreCase);
            if (mm.Success)
            {
                var link = FindLink(links, mm.Groups["noun"].Value);
                if (link == null) { notes.Add($"\"{mm.Groups["noun"].Value}\" isn't linked to {x.C.Entity.Name}."); return null; }
                var dateProp = link.Ctx.Props.Where(p => p.Kind == "date").OrderByDescending(p => Norm(p.Name).Contains("date")).FirstOrDefault();
                if (dateProp == null) { notes.Add($"{link.Other.Name} has no date property to apply \"{mm.Groups["n"].Value} days\" to."); return null; }
                return new ComputedCondition
                {
                    Kind = "link", Link = link.Other.Id, Agg = "count", WhereProperty = dateProp.Name, WhereOp = "withinDays", WhereValue = mm.Groups["n"].Value, Op = "eq", Value = "0",
                };
            }
            mm = Regex.Match(clause, @"^(?:has |have |had )?(?<cmp>more than|over|greater than|at least|fewer than|less than|under|at most|exactly)\s+(?<n>\d+)\s+(?<adj>open|unresolved|active|pending|overdue|late|closed|new)?\s*(?<noun>[a-z][a-z ]*)$", RegexOptions.IgnoreCase);
            if (mm.Success)
            {
                var link = FindLink(links, mm.Groups["noun"].Value);
                if (link == null) { notes.Add($"\"{mm.Groups["noun"].Value}\" isn't linked to {x.C.Entity.Name}."); return null; }
                var cond = new ComputedCondition { Kind = "link", Link = link.Other.Id, Agg = "count", Op = CmpOp(mm.Groups["cmp"].Value), Value = mm.Groups["n"].Value };
                var adj = mm.Groups["adj"].Value;
                if (adj.Length > 0)
                {
                    var status = link.Ctx.Props.FirstOrDefault(p => p.Kind == "text" && Regex.IsMatch(p.Name, "status|state|stage", RegexOptions.IgnoreCase));
                    if (status != null) { cond.WhereProperty = status.Name; cond.WhereOp = "eq"; cond.WhereValue = adj.ToLowerInvariant(); notes.Add($"\"{adj}\" is read as {status.Name} is \"{adj.ToLowerInvariant()}\"; check the spelling stored in your data."); }
                    else notes.Add($"{link.Other.Name} has no status property, so \"{adj}\" was left out.");
                }
                return cond;
            }
            mm = Regex.Match(clause, @"^(?<prop>[a-z0-9][a-z0-9 _]*?)\s+(?:is |are )?older than\s+(?<n>\d+)\s+days?$", RegexOptions.IgnoreCase);
            if (mm.Success)
            {
                var p = FindProp(x.C.Props, mm.Groups["prop"].Value, "date");
                return p == null ? null : new ComputedCondition { Kind = "property", Property = p.Name, Op = "olderThanDays", Value = mm.Groups["n"].Value };
            }
            mm = Regex.Match(clause, @"^(?<prop>[a-z0-9][a-z0-9 _]*?)\s+(?:is |are )?(?<cmp>more than|over|greater than|above|at least|fewer than|less than|under|below|at most|>=|<=|>|<|=|equals|is)\s+(?<v>.+)$", RegexOptions.IgnoreCase);
            if (mm.Success)
            {
                var p = FindProp(x.C.Props, mm.Groups["prop"].Value);
                if (p == null) { notes.Add($"{x.C.Entity.Name} has no property like \"{mm.Groups["prop"].Value}\"."); return null; }
                return new ComputedCondition { Kind = "property", Property = p.Name, Op = CmpOp(mm.Groups["cmp"].Value), Value = mm.Groups["v"].Value.Trim().Trim('"', '\'') };
            }
            return null;
        }

        private async Task<ComputedProperty?> DraftWithModelAsync(CompCtx x, List<ExploreLinkInfoInternal> links, string sentence, CancellationToken ct)
        {
            try
            {
                var props = string.Join("; ", x.C.Props.Select(p => $"{p.Name} ({p.Kind})"));
                var lk = string.Join("\n", links.Select(l => $"- id \"{l.Other.Id}\" = {l.Other.Name}: {string.Join("; ", l.Ctx.Props.Select(p => $"{p.Name} ({p.Kind})"))}"));
                var prompt = $@"Turn the sentence into a structured business rule for the object type ""{x.C.Entity.Name}"". Use ONLY these names.
Properties: {props}
Linked object types:
{lk}
Sentence: ""{sentence.Replace("\"", "'")}""
Return ONLY JSON: {{""name"": ""..."", ""combine"": ""all|any"", ""conditions"": [
 {{""kind"": ""property"", ""property"": ""..."", ""op"": ""eq|neq|gt|gte|lt|lte|contains|starts|empty|notempty|withinDays|olderThanDays"", ""value"": ""...""}},
 {{""kind"": ""link"", ""link"": ""<linked id>"", ""agg"": ""count|sum|avg|min|max"", ""aggProperty"": ""(not for count)"", ""whereProperty"": ""(optional)"", ""whereOp"": ""..."", ""whereValue"": ""..."", ""op"": ""eq|neq|gt|gte|lt|lte|olderThanDays|withinDays"", ""value"": ""...""}}]}}
Dates with days use withinDays / olderThanDays and a whole number of days. No code, no SQL.";
                var raw = await _openAi.GetCachedChatCompletionAsync("You turn plain business sentences into structured rule definitions. You never write code or SQL.", prompt, SqlEngineLlm, ct);
                var block = ExtractJsonObject(raw);
                if (block == null) return null;
                var parsed = JsonSerializer.Deserialize<ComputedProperty>(block, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, AllowTrailingCommas = true });
                if (parsed == null || parsed.Conditions == null || parsed.Conditions.Count == 0) return null;
                parsed.Sentence = sentence;
                if (string.IsNullOrWhiteSpace(parsed.Name)) parsed.Name = "New rule";
                return parsed;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogInformation(ex, "Computed property draft: the model could not draft a rule");
                return null;
            }
        }
    }
}
