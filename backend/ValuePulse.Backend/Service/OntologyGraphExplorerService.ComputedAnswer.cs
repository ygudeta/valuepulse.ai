using System.Text;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// PulseIQ answers about saved computed properties: "how many customers are at risk?", "which customers are at risk?" and
    /// "why is Acme at risk?" read the saved rule, so the answer is the same as the Data tab's and names the rule. Questions
    /// that mention none of them go on to the normal SQL engine.
    /// </summary>
    public partial class OntologyGraphExplorerService
    {
        public static string ExplanationText(ComputedExplanation e)
        {
            var sb = new StringBuilder();
            sb.AppendLine(e.Headline);
            sb.AppendLine();
            sb.AppendLine($"Rule \"{e.Rule}\" ({(e.Combine == "any" ? "any one of these is enough" : "all of these must be true")}):");
            foreach (var i in e.Items)
            {
                if (i.Hidden) { sb.AppendLine($"- {i.Text}"); continue; }
                sb.AppendLine($"- {i.Text}: {i.Value} (needs {i.Expected}) → {(i.Met == true ? "met" : i.Met == false ? "not met" : "unknown")}{(i.Path == null ? "" : $" · path: {i.Path}")}");
            }
            if (e.Notice != null) { sb.AppendLine(); sb.AppendLine(e.Notice); }
            return sb.ToString().TrimEnd();
        }

        public async Task<SqlEngineAnswer?> TryAnswerComputedAsync(string productId, string question, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(question)) return null;
            List<BusinessEntity> all;
            try { (all, _, _) = await ExploreOntologyAsync(productId); }
            catch (ExploreException) { return null; }
            var hit = all.Where(e => !EntityHidden(e) && (e.Computed?.Count ?? 0) > 0)
                .SelectMany(e => e.Computed.Select(r => (Entity: e, Rule: r)))
                .Where(x => Regex.IsMatch(question, $@"\b{Regex.Escape(x.Rule.Name)}\b", RegexOptions.IgnoreCase))
                .OrderByDescending(x => x.Rule.Name.Length).Select(x => ((BusinessEntity, ComputedProperty)?)x).FirstOrDefault();
            if (hit == null) return null;
            var (entity, rule) = hit.Value;
            var answer = new SqlEngineAnswer { Question = question.Trim(), Reading = $"Uses the saved rule \"{rule.Name}\" on {entity.Name}." };
            var lower = rule.Name.ToLowerInvariant();
            try
            {
                var why = Regex.Match(question, @"\bwhy\s+(?:is|are|was|were|does|did)\s+(?<who>.+?)\s+(?:the\s+|a\s+|an\s+)?" + Regex.Escape(rule.Name), RegexOptions.IgnoreCase);
                if (why.Success)
                {
                    var who = Tidy(why.Groups["who"].Value).Trim('"', '\'', '?');
                    // an object with no name column is called "<Type> <key>" (Account 37), so that form names its key
                    var byKey = Regex.Match(who, @"^" + Regex.Escape(entity.Name) + @"\s+(?<k>\S+)$", RegexOptions.IgnoreCase);
                    string? key = byKey.Success ? byKey.Groups["k"].Value : null;
                    if (key == null)
                    {
                        var found = await ExploreAsync(productId, entity.Id, new ExploreQuery { Search = who, Limit = 5 });
                        var row = found.Rows.FirstOrDefault(r => string.Equals(r.Name, who, StringComparison.OrdinalIgnoreCase)) ?? (found.Rows.Count == 1 ? found.Rows[0] : null);
                        if (row == null)
                        {
                            answer.Success = false;
                            answer.Error = found.Rows.Count == 0 ? $"I couldn't find a {entity.Name} called \"{who}\"." : $"More than one {entity.Name} matches \"{who}\": {string.Join(", ", found.Rows.Select(r => r.Name))}. Use the full name.";
                            return answer;
                        }
                        key = row.Id;
                    }
                    var ex = await ComputedExplainAsync(productId, entity.Id, rule.Id, key);
                    var wx = await ComputedCtxAsync(productId, entity.Id);
                    var wc = await CompileRuleAsync(wx, rule, new());
                    // the statement behind the answer: the rule's compiled test on this one object (hidden inputs are unknown in it)
                    answer.Sql = $"SELECT {wc.ValueSql} AS result FROM {wx.C.From} WHERE r.{QuoteIdentifier(wx.C.IdCol, wx.C.Dialect)} = {ExploreLit(wx.C.IdProp, key, wx.C.Dialect)}";
                    answer.Tables = new() { wx.C.TableName };
                    // the reading is what the answer's summary is written from: the explanation as the viewer may see it
                    answer.Success = true; answer.Summary = ExplanationText(ex); answer.Reading = answer.Summary;
                    answer.Columns = new() { "Condition", "Actual value", "Needs", "Met", "Path" };
                    answer.Rows = ex.Items.Select(i => new List<object> { i.Text, i.Value ?? "hidden", i.Expected ?? "", i.Met == null ? "" : i.Met.Value ? "yes" : "no", i.Path ?? "" }).ToList();
                    return answer;
                }
                var x = await ComputedCtxAsync(productId, entity.Id);
                var compiled = await CompileRuleAsync(x, rule, new());
                var asksList = Regex.IsMatch(question, @"\b(which|who|list|show|name)\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(question, @"\bhow many\b", RegexOptions.IgnoreCase);
                var asksCount = Regex.IsMatch(question, @"\b(how many|number of|count)\b", RegexOptions.IgnoreCase);
                if (!asksList && !asksCount) return null;
                var res = await ExploreAsync(productId, entity.Id, new ExploreQuery { Computed = new() { new ExploreComputedFilter { Name = rule.Name, Value = true } }, Limit = asksList ? 25 : 1 });
                answer.Success = true;
                answer.Sql = $"SELECT COUNT(*) FROM {x.C.From} WHERE {compiled.Expr}";
                var note = compiled.PartlyHidden ? " Part of the rule uses information you can't see, so only objects the visible parts decide are counted." : "";
                if (asksList)
                {
                    answer.Columns = new() { entity.Name, "Key" };
                    answer.Rows = res.Rows.Select(r => new List<object> { r.Name, r.Id }).ToList();
                    answer.Summary = $"{res.Total:N0} {entity.Name.ToLowerInvariant()} record(s) are {lower} (rule \"{rule.Name}\"){(res.Total > answer.Rows.Count ? $"; showing the first {answer.Rows.Count}" : "")}.{note}";
                }
                else
                {
                    answer.Columns = new() { "Count" };
                    answer.Rows = new() { new List<object> { res.Total } };
                    answer.Summary = $"{res.Total:N0} {entity.Name.ToLowerInvariant()} record(s) are {lower} (rule \"{rule.Name}\").{note}";
                }
                answer.Tables = new() { x.C.TableName };
                return answer;
            }
            catch (ExploreException ex)
            {
                answer.Success = false; answer.Error = ex.Message;
                return answer;
            }
        }
    }
}
