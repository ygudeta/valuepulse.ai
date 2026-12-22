using System.Globalization;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Computed properties and business rules. A rule is structured data (conditions over properties, linked objects and other
    /// rules) compiled to SQL from allow-listed operators, validated identifiers and typed literals, never from user text.
    /// An input the viewer may not see compiles to an unknown (NULL) condition: SQL's three-valued logic then gives the
    /// value only when the visible inputs decide it, and the explanation shows that the part is hidden, not what it says.
    /// </summary>
    public partial class OntologyGraphExplorerService : IComputedQueries
    {
        private const string Unknown = "(1 = NULL)";
        private static readonly string[] CompareOps = { "eq", "neq", "gt", "gte", "lt", "lte" };

        private sealed class CompCtx
        {
            public string ProductId = "";
            public ExploreCtx C = null!;
            public List<BusinessEntity> All = new();
            public List<SemanticEdge> Rels = new();
            public bool ForSave;
            public Dictionary<string, ExploreLinkInfoInternal?> Links = new();
            public List<ComputedProperty> Defs = new();
        }

        private sealed record CondSql(string? Value, string Test, bool Hidden, string Label, string Expected, string? Path, string Kind, string Text);
        private sealed record RuleSql(ComputedProperty Rule, string Expr, List<CondSql> Conds, bool PartlyHidden)
        {
            public string ValueSql => $"CASE WHEN {Expr} THEN 1 WHEN NOT {Expr} THEN 0 END";
        }

        private async Task<CompCtx> ComputedCtxAsync(string productId, string entityKey, bool forSave = false)
        {
            var (all, rels, _) = await ExploreOntologyAsync(productId);
            var c = await ExploreCtxAsync(productId, FindExploreEntity(all, entityKey));
            return new CompCtx { ProductId = productId, C = c, All = all, Rels = rels, ForSave = forSave, Defs = c.Entity.Computed ?? new() };
        }

        private static string Slug(string s) => Regex.Replace((s ?? "").Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        private static string Tidy(string? s) => Regex.Replace(s ?? "", @"\s+", " ").Trim();

        private static string OpWord(string op) => op switch
        {
            "eq" => "is", "neq" => "is not", "gt" => "is more than", "gte" => "is at least", "lt" => "is less than", "lte" => "is at most",
            "contains" => "contains", "starts" => "starts with", "empty" => "is empty", "notempty" => "is not empty",
            "withinDays" => "is within the last", "olderThanDays" => "is older than", _ => op,
        };

        private static string ExpectedText(string op, string? value, string kind)
        {
            var sym = op switch { "eq" => "=", "neq" => "≠", "gt" => ">", "gte" => "≥", "lt" => "<", "lte" => "≤", _ => null };
            if (sym != null) return $"{sym} {value}";
            return op switch
            {
                "withinDays" => $"within the last {value} days",
                "olderThanDays" => $"older than {value} days",
                "empty" => "is empty", "notempty" => "is not empty",
                _ => $"{OpWord(op)} {value}",
            };
        }

        private static string KindWord(string kind) => kind switch { "number" => "a number", "date" => "a date", "bool" => "true or false", _ => "text" };

        private static ExploreException Bad(string message) => new(400, message);

        /// <summary>One typed test on an expression: the operator must suit the type and the value must parse as that type.</summary>
        private static string Typed(string rule, string label, string kind, string temporal, string expr, string op, string? value, string dialect)
        {
            op = (op ?? "").Trim();
            var allowed = kind switch
            {
                "text" => new[] { "eq", "neq", "contains", "starts", "empty", "notempty" },
                "bool" => new[] { "eq" },
                "date" => new[] { "eq", "neq", "gt", "gte", "lt", "lte", "empty", "notempty", "withinDays", "olderThanDays" },
                _ => new[] { "eq", "neq", "gt", "gte", "lt", "lte", "empty", "notempty" },
            };
            if (!allowed.Contains(op))
                throw Bad($"Rule \"{rule}\": \"{label}\" is {KindWord(kind)}, so \"{OpWord(op)}\" can't be used on it. Expected {KindWord(kind)} to be compared in a way that fits.");
            var p = new ExploreProp(label, "", kind, temporal);
            switch (op)
            {
                case "empty": return kind == "text" ? $"({expr} IS NULL OR {expr} = '')" : $"{expr} IS NULL";
                case "notempty": return kind == "text" ? $"({expr} IS NOT NULL AND {expr} <> '')" : $"{expr} IS NOT NULL";
                case "contains": return $"LOWER({expr}) LIKE '%{LikeText(value, dialect)}%'{LikeEscapeClause(dialect)}";
                case "starts": return $"LOWER({expr}) LIKE '{LikeText(value, dialect)}%'{LikeEscapeClause(dialect)}";
                case "withinDays":
                case "olderThanDays":
                {
                    if (!int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) || days < 0 || days > 36500)
                        throw Bad($"Rule \"{rule}\": \"{label}\" is a date, so \"{OpWord(op)}\" needs a number of days (0 to 36,500); \"{value}\" isn't one.");
                    var cut = DateTime.UtcNow.Date.AddDays(-days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var lit = TemporalLiteral(cut, temporal == "" ? "date" : temporal, dialect);
                    return op == "withinDays" ? $"{expr} >= {lit}" : $"{expr} < {lit}";
                }
            }
            var v = value?.Trim() ?? "";
            if (kind == "number" && !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                throw Bad($"Rule \"{rule}\": \"{label}\" is a number, so it can't be compared with \"{value}\". Expected a number.");
            if (kind == "date" && !TryDay(v, out _))
                throw Bad($"Rule \"{rule}\": \"{label}\" is a date, so it can't be compared with \"{value}\". Expected a date (like 2026-01-31).");
            if (kind == "bool" && !(v.ToLowerInvariant() is "true" or "false" or "yes" or "no" or "1" or "0"))
                throw Bad($"Rule \"{rule}\": \"{label}\" is true or false, so it can't be compared with \"{value}\". Expected true or false.");
            var sym = op switch { "eq" => "=", "neq" => "<>", "gt" => ">", "gte" => ">=", "lt" => "<", _ => "<=" };
            return $"{expr} {sym} {ExploreLit(p, v, dialect)}";
        }

        private async Task<ExploreLinkInfoInternal?> LinkAsync(CompCtx x, string? link)
        {
            link ??= "";
            if (!x.Links.TryGetValue(link, out var info))
            {
                try { info = await ExploreLinkAsync(x.ProductId, x.C, link, x.All, x.Rels); }
                catch (ExploreException) { info = null; }
                x.Links[link] = info;
            }
            return info;
        }

        private static CondSql HiddenCond() => new(null, Unknown, true, "Hidden", "", null, "text", "Part of this rule uses information you can't see.");

        /// <summary>An input that is missing: refused when saving (the same words for hidden and absent), hidden when reading.</summary>
        private static CondSql Missing(CompCtx x, string rule, string what)
        {
            if (x.ForSave) throw Bad($"Rule \"{rule}\": {what} isn't available here. Pick it from the lists.");
            return HiddenCond();
        }

        private async Task<CondSql> CompileCondAsync(CompCtx x, ComputedProperty rule, ComputedCondition cond, Stack<string> stack)
        {
            var d = x.C.Dialect;
            var kind = (cond.Kind ?? "property").ToLowerInvariant();
            if (kind == "property")
            {
                var p = x.C.Props.FirstOrDefault(q => string.Equals(q.Name, cond.Property, StringComparison.OrdinalIgnoreCase));
                if (p == null) return Missing(x, rule.Name, $"the property \"{cond.Property}\" of {x.C.Entity.Name}");
                var expr = $"r.{QuoteIdentifier(p.Col, d)}";
                var op = cond.Op ?? "eq";
                var test = Typed(rule.Name, p.Name, p.Kind, p.Temporal, expr, op, cond.Value, d);
                return new CondSql(expr, test, false, p.Name, ExpectedText(op, cond.Value, p.Kind), x.C.Entity.Name, p.Kind, $"{p.Name} {ExpectedText(op, cond.Value, p.Kind)}");
            }
            if (kind == "computed")
            {
                var other = x.Defs.FirstOrDefault(q => string.Equals(q.Name, cond.Computed, StringComparison.OrdinalIgnoreCase));
                if (other == null) return Missing(x, rule.Name, $"the computed property \"{cond.Computed}\"");
                if (stack.Contains(other.Id)) throw Bad(CycleText(stack.Reverse().Append(other.Id).Select(id => x.Defs.FirstOrDefault(q => q.Id == id)?.Name ?? id).ToList()));
                var inner = await CompileRuleAsync(x, other, stack);
                var want = !string.Equals(cond.Value?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
                var test = want ? inner.Expr : $"NOT {inner.Expr}";
                return new CondSql(inner.ValueSql, test, false, other.Name, want ? "is true" : "is false", x.C.Entity.Name, "bool", $"{other.Name} {(want ? "is true" : "is false")}");
            }
            if (kind != "link") throw Bad($"Rule \"{rule.Name}\": a condition has an unknown kind \"{cond.Kind}\".");

            var info = await LinkAsync(x, cond.Link);
            if (info == null) return Missing(x, rule.Name, "a linked object type");
            var oc = info.Ctx;
            var parts = new List<string> { "(" + string.Join(" OR ", info.Pairs.Select(pr => $"l.{QuoteIdentifier(pr.RightCol, d)} = r.{QuoteIdentifier(pr.LeftCol, d)}")) + ")" };
            var whereText = "";
            if (!string.IsNullOrWhiteSpace(cond.WhereProperty))
            {
                var wp = oc.Props.FirstOrDefault(q => string.Equals(q.Name, cond.WhereProperty, StringComparison.OrdinalIgnoreCase));
                if (wp == null) return Missing(x, rule.Name, $"the property \"{cond.WhereProperty}\" of {oc.Entity.Name}");
                var wop = cond.WhereOp ?? "eq";
                parts.Add(Typed(rule.Name, wp.Name, wp.Kind, wp.Temporal, $"l.{QuoteIdentifier(wp.Col, d)}", wop, cond.WhereValue, d));
                whereText = $" where {wp.Name} {ExpectedText(wop, cond.WhereValue, wp.Kind)}";
            }
            var from = $"FROM {QuoteIdentifier(oc.TableName, d)} l WHERE {string.Join(" AND ", parts)}";
            var agg = (cond.Agg ?? "count").ToLowerInvariant();
            string valueExpr, valueKind, valueTemporal = "", label;
            if (agg == "count")
            {
                valueExpr = $"(SELECT COUNT(*) {from})"; valueKind = "number"; label = $"Number of {oc.Entity.Name} records{whereText}";
            }
            else
            {
                if (agg is not ("sum" or "avg" or "min" or "max")) throw Bad($"Rule \"{rule.Name}\": \"{cond.Agg}\" isn't a way to summarise linked {oc.Entity.Name} records.");
                var ap = oc.Props.FirstOrDefault(q => string.Equals(q.Name, cond.AggProperty, StringComparison.OrdinalIgnoreCase));
                if (ap == null) return Missing(x, rule.Name, $"the property \"{cond.AggProperty}\" of {oc.Entity.Name}");
                if (agg is "sum" or "avg" && ap.Kind != "number")
                    throw Bad($"Rule \"{rule.Name}\": \"{ap.Name}\" is {KindWord(ap.Kind)}, so it can't be {(agg == "sum" ? "summed" : "averaged")}. Expected a number.");
                if (agg is "min" or "max" && ap.Kind is not ("number" or "date"))
                    throw Bad($"Rule \"{rule.Name}\": \"{ap.Name}\" is {KindWord(ap.Kind)}, so its {(agg == "min" ? "lowest" : "highest")} value can't be compared. Expected a number or a date.");
                valueExpr = $"(SELECT {agg.ToUpperInvariant()}(l.{QuoteIdentifier(ap.Col, d)}) {from})"; valueKind = ap.Kind; valueTemporal = ap.Temporal;
                label = $"{(agg == "sum" ? "Total" : agg == "avg" ? "Average" : agg == "min" ? (ap.Kind == "date" ? "Earliest" : "Lowest") : ap.Kind == "date" ? "Latest" : "Highest")} {ap.Name} of {oc.Entity.Name} records{whereText}";
            }
            var lop = cond.Op ?? "eq";
            var ltest = Typed(rule.Name, label, valueKind, valueTemporal, valueExpr, lop, cond.Value, d);
            return new CondSql(valueExpr, ltest, false, label, ExpectedText(lop, cond.Value, valueKind), $"{x.C.Entity.Name} → {oc.Entity.Name}", valueKind, $"{label} {ExpectedText(lop, cond.Value, valueKind)}");
        }

        private async Task<RuleSql> CompileRuleAsync(CompCtx x, ComputedProperty rule, Stack<string> stack)
        {
            if (stack.Contains(rule.Id)) throw Bad(CycleText(stack.Reverse().Append(rule.Id).Select(id => x.Defs.FirstOrDefault(q => q.Id == id)?.Name ?? rule.Name).ToList()));
            if (rule.Conditions == null || rule.Conditions.Count == 0) throw Bad($"Rule \"{rule.Name}\" needs at least one condition.");
            stack.Push(rule.Id);
            try
            {
                var conds = new List<CondSql>();
                foreach (var cond in rule.Conditions) conds.Add(await CompileCondAsync(x, rule, cond, stack));
                var glue = string.Equals(rule.Combine, "any", StringComparison.OrdinalIgnoreCase) ? " OR " : " AND ";
                return new RuleSql(rule, "(" + string.Join(glue, conds.Select(c => $"({c.Test})")) + ")", conds, conds.Any(c => c.Hidden));
            }
            finally { stack.Pop(); }
        }

        private static string CycleText(List<string> names) =>
            $"Rule \"{names[0]}\" depends on itself: {string.Join(" → ", names.Select(n => $"\"{n}\""))}. Remove one of these links so no rule needs its own result.";

        /// <summary>Cycles between computed properties of an entity, with the new or changed rule in place.</summary>
        private static void CheckCycles(List<ComputedProperty> rules)
        {
            var byName = rules.GroupBy(r => r.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Last());
            var state = new Dictionary<string, int>();
            void Visit(ComputedProperty r, List<string> path)
            {
                var key = r.Name.ToLowerInvariant();
                if (state.TryGetValue(key, out var s))
                {
                    if (s == 1) throw Bad(CycleText(path.SkipWhile(n => !string.Equals(n, r.Name, StringComparison.OrdinalIgnoreCase)).Append(r.Name).ToList()));
                    return;
                }
                state[key] = 1;
                foreach (var c in r.Conditions ?? new())
                    if (string.Equals(c.Kind, "computed", StringComparison.OrdinalIgnoreCase) && c.Computed != null
                        && byName.TryGetValue(c.Computed.Trim().ToLowerInvariant(), out var dep))
                        Visit(dep, path.Append(r.Name).ToList());
                state[key] = 2;
            }
            // the rule being saved is last: start there so the message begins with the rule the person just changed
            foreach (var r in Enumerable.Reverse(rules)) Visit(r, new());
        }

        // ------------------------------------------------------------------ list / validate

        private static string ViewText(RuleSql? compiled, ComputedCondition cond, int i) =>
            compiled != null ? compiled.Conds[i].Text : $"Condition {i + 1}";

        public async Task<ComputedList> ComputedListAsync(string productId, string entityKey, bool canEdit)
        {
            var x = await ComputedCtxAsync(productId, entityKey);
            var rules = new List<ComputedView>();
            foreach (var r in x.Defs)
            {
                RuleSql? compiled = null;
                try { compiled = await CompileRuleAsync(x, r, new()); } catch (ExploreException) { /* a stale rule is listed without detail */ }
                var conds = r.Conditions.Select((c, i) =>
                {
                    var hidden = compiled == null || compiled.Conds[i].Hidden;
                    return new ComputedConditionView(hidden ? null : c, hidden, hidden ? "Part of this rule uses information you can't see." : compiled!.Conds[i].Text);
                }).ToList();
                var partly = compiled == null || compiled.PartlyHidden;
                rules.Add(new ComputedView(r.Id, r.Name, r.Description, partly ? null : r.Sentence, r.Combine, conds,
                    canEdit && _viewerIsOwner && !partly ? compiled!.Expr : null, r.UpdatedBy, r.UpdatedAt, partly));
            }
            return new ComputedList(x.C.Entity.Id, x.C.Entity.Name, rules);
        }

        public async Task<(string EntityId, ComputedProperty Rule)> ComputedForRemovalAsync(string productId, string entityKey, string ruleId)
        {
            var x = await ComputedCtxAsync(productId, entityKey);
            var rule = x.Defs.FirstOrDefault(r => r.Id == ruleId) ?? throw new ExploreException(404, "That computed property doesn't exist.");
            var users = x.Defs.Where(r => r.Id != ruleId && r.Conditions.Any(c => string.Equals(c.Computed, rule.Name, StringComparison.OrdinalIgnoreCase))).Select(r => r.Name).ToList();
            if (users.Count > 0) throw new ExploreException(409, $"\"{rule.Name}\" is used by {string.Join(", ", users.Select(u => $"\"{u}\""))}. Change those first.");
            return (x.C.Entity.Id, rule);
        }

        private static ComputedProperty Cleaned(ComputedProperty r, ComputedProperty? old)
        {
            var name = Tidy(r.Name);
            return new ComputedProperty
            {
                Id = string.IsNullOrWhiteSpace(r.Id) ? $"computed.{Slug(name)}" : r.Id.Trim(),
                Name = name,
                Description = string.IsNullOrWhiteSpace(r.Description) ? null : Tidy(r.Description),
                Sentence = string.IsNullOrWhiteSpace(r.Sentence) ? null : Tidy(r.Sentence),
                Combine = string.Equals(r.Combine, "any", StringComparison.OrdinalIgnoreCase) ? "any" : "all",
                Conditions = (r.Conditions ?? new()).Select((c, i) => new ComputedCondition
                {
                    Id = string.IsNullOrWhiteSpace(c.Id) ? $"c{i + 1}" : c.Id.Trim(),
                    Kind = (c.Kind ?? "property").Trim().ToLowerInvariant(), Property = c.Property?.Trim(), Op = (c.Op ?? "eq").Trim(), Value = c.Value?.Trim(),
                    Link = c.Link?.Trim(), Agg = c.Agg?.Trim().ToLowerInvariant(), AggProperty = c.AggProperty?.Trim(),
                    WhereProperty = string.IsNullOrWhiteSpace(c.WhereProperty) ? null : c.WhereProperty.Trim(), WhereOp = c.WhereOp?.Trim(), WhereValue = c.WhereValue?.Trim(),
                    Computed = c.Computed?.Trim(),
                }).ToList(),
            };
        }

        public async Task<(ComputedProperty Rule, string Sql, string EntityId)> ComputedValidateAsync(string productId, string entityKey, ComputedProperty rule)
        {
            var x = await ComputedCtxAsync(productId, entityKey, forSave: true);
            return await ValidateAsync(x, rule);
        }

        private async Task<(ComputedProperty Rule, string Sql, string EntityId)> ValidateAsync(CompCtx x, ComputedProperty input)
        {
            var old = x.Defs.FirstOrDefault(r => !string.IsNullOrWhiteSpace(input.Id) && r.Id == input.Id);
            if (old != null)
            {
                // a rule with inputs this person can't see isn't theirs to change: saving would rewrite what they can't read
                var probe = new CompCtx { ProductId = x.ProductId, C = x.C, All = x.All, Rels = x.Rels, ForSave = false, Defs = x.Defs };
                RuleSql? current = null;
                try { current = await CompileRuleAsync(probe, old, new()); } catch (ExploreException) { }
                if (current == null || current.PartlyHidden) throw new ExploreException(403, "This rule uses inputs you can't see, so you can't change it.");
            }
            var rule = Cleaned(input, old);
            if (rule.Name.Length == 0 || rule.Name.Length > 60) throw Bad("Give the rule a name of up to 60 characters.");
            // a new rule whose id (made from the name) is already taken would silently replace that rule
            if (old == null && x.Defs.Any(r => string.Equals(r.Id, rule.Id, StringComparison.OrdinalIgnoreCase)))
                throw Bad($"The name \"{rule.Name}\" is too close to an existing computed property on {x.C.Entity.Name}. Choose a different name.");
            if (x.Defs.Any(r => r.Id != rule.Id && string.Equals(r.Name, rule.Name, StringComparison.OrdinalIgnoreCase)))
                throw Bad($"There is already a computed property called \"{rule.Name}\" on {x.C.Entity.Name}.");
            if (x.C.Props.Any(p => string.Equals(p.Name, rule.Name, StringComparison.OrdinalIgnoreCase)) || (x.C.Entity.KeyAttributes ?? new()).Any(a => string.Equals(a.Name, rule.Name, StringComparison.OrdinalIgnoreCase)))
                throw Bad($"\"{rule.Name}\" is already a property of {x.C.Entity.Name}. Choose another name.");
            if (rule.Conditions.Count is 0 or > 10) throw Bad($"Rule \"{rule.Name}\" needs between 1 and 10 conditions.");
            // the rule in its place among the others, for cycle detection and for rules that read it
            var others = x.Defs.Where(r => r.Id != rule.Id).ToList();
            var all = others.Append(rule).ToList();
            CheckCycles(all);
            x.Defs = all;
            // an old rule that depends on the one being changed keeps working only if the types still fit: compile them too
            var compiled = await CompileRuleAsync(x, rule, new());
            return (rule, compiled.Expr, x.C.Entity.Id);
        }

        // ------------------------------------------------------------------ preview and check

        private static bool? Flag(object? v) => v switch
        {
            null or DBNull => null,
            bool b => b,
            string s => s is "1" or "true" or "True" or "TRUE" or "t",
            _ => Convert.ToDouble(v, CultureInfo.InvariantCulture) != 0,
        };

        public async Task<ComputedPreview> ComputedPreviewAsync(string productId, string entityKey, ComputedProperty rule)
        {
            var x = await ComputedCtxAsync(productId, entityKey, forSave: true);
            var (r, sql, _) = await ValidateAsync(x, rule);
            var c = x.C; var d = c.Dialect;
            var compiled = await CompileRuleAsync(x, r, new());
            var total = await ExecuteCountAsync(c.Connection, d, $"SELECT COUNT(*) AS cnt FROM {c.From}", -1);
            var matching = await ExecuteCountAsync(c.Connection, d, $"SELECT COUNT(*) AS cnt FROM {c.From} WHERE {sql}", -1);
            if (total < 0 || matching < 0) throw new ExploreException(500, "The matching objects couldn't be counted.");
            var idQ = $"r.{QuoteIdentifier(c.IdCol, d)}";
            var nameProp = ExploreNameProp(c);
            var cols = nameProp == null ? idQ : $"{idQ}, r.{QuoteIdentifier(nameProp.Col, d)}";
            var res = await ExecuteRawSqlAsync(c.Connection, ExplorePage(c, cols, $" WHERE {sql}", $"ORDER BY {idQ}", 5, 0), d, 5, 0);
            var examples = (res?.Output?.Rows?.Data ?? new()).Select(row =>
            {
                var id = Cell(row[0])?.ToString() ?? "";
                var nm = nameProp != null && row.Count > 1 ? Cell(row[1])?.ToString() : null;
                return new ComputedExample(id, string.IsNullOrWhiteSpace(nm) ? $"{c.Entity.Name} {id}" : nm);
            }).ToList();
            return new ComputedPreview(total, matching, examples, sql, compiled.PartlyHidden,
                compiled.PartlyHidden ? "Some inputs are hidden from you, so these counts only include objects the visible inputs decide." : null);
        }

        public async Task<ComputedCheck> ComputedCheckAsync(string productId, string entityKey, ComputedProperty rule)
        {
            var x = await ComputedCtxAsync(productId, entityKey, forSave: true);
            var (r, sql, _) = await ValidateAsync(x, rule);
            var c = x.C; var d = c.Dialect;
            var compiled = await CompileRuleAsync(x, r, new());
            var matching = await ExecuteCountAsync(c.Connection, d, $"SELECT COUNT(*) AS cnt FROM {c.From} WHERE {sql}", -1);
            // an independent count: every condition on its own, the combination done here, not in SQL
            const int cap = 200_000;
            var idQ = $"r.{QuoteIdentifier(c.IdCol, d)}";
            async Task<HashSet<string>?> KeysAsync(string test)
            {
                var set = new HashSet<string>();
                while (true)
                {
                    // a page is at most 1,000 rows (the same page size the explorer reads keys in)
                    var res = await ExecuteRawSqlAsync(c.Connection, ExplorePage(c, idQ, $" WHERE {test}", $"ORDER BY {idQ}", 1000, set.Count), d, 1000, set.Count);
                    var page = (res?.Output?.Rows?.Data ?? new()).Select(row => Cell(row[0])?.ToString() ?? "").ToList();
                    foreach (var k in page) set.Add(k);
                    if (page.Count < 1000) return set;
                    if (set.Count >= cap) return null;
                }
            }
            HashSet<string>? acc = null;
            var any = string.Equals(r.Combine, "any", StringComparison.OrdinalIgnoreCase);
            foreach (var cond in compiled.Conds)
            {
                var keys = cond.Hidden ? new HashSet<string>() : await KeysAsync(cond.Test);
                if (keys == null) return new ComputedCheck(matching, -1, false, "each condition counted on its own, then combined", "Too many objects to check one by one.");
                if (acc == null) acc = keys;
                else if (any) acc.UnionWith(keys);
                else acc.IntersectWith(keys);
            }
            var direct = acc?.Count ?? 0;
            return new ComputedCheck(matching, direct, direct == matching, "Each condition was counted on its own, then combined here, instead of one combined query.", null);
        }

        // ------------------------------------------------------------------ columns, filters, values for the explorer

        /// <summary>The entity's computed properties that compile for this viewer (a stale one is left out).</summary>
        private async Task<List<RuleSql>> ComputedRulesAsync(string productId, ExploreCtx c, List<BusinessEntity> all, List<SemanticEdge> rels)
        {
            var list = new List<RuleSql>();
            if ((c.Entity.Computed?.Count ?? 0) == 0) return list;
            var x = new CompCtx { ProductId = productId, C = c, All = all, Rels = rels, Defs = c.Entity.Computed! };
            foreach (var r in c.Entity.Computed!)
            {
                try { list.Add(await CompileRuleAsync(x, r, new())); }
                catch (ExploreException) { /* stale: its inputs changed since it was saved */ }
            }
            return list;
        }

        private static object? ComputedCell(object? raw, RuleSql r)
        {
            var f = Flag(raw);
            if (f == null) return r.PartlyHidden ? Masked : null;
            return f.Value;
        }

        private async Task<string?> ComputedWhereAsync(string productId, ExploreCtx c, List<ExploreComputedFilter> filters, List<BusinessEntity> all, List<SemanticEdge> rels)
        {
            if (filters.Count == 0) return null;
            var rules = await ComputedRulesAsync(productId, c, all, rels);
            var parts = new List<string>();
            foreach (var f in filters)
            {
                var r = rules.FirstOrDefault(q => string.Equals(q.Rule.Name, f.Name, StringComparison.OrdinalIgnoreCase)) ?? throw new ExploreException(400, "That property isn't available.");
                parts.Add(f.Value ? r.Expr : $"NOT {r.Expr}");
            }
            return string.Join(" AND ", parts);
        }

        // ------------------------------------------------------------------ why

        public async Task<ComputedExplanation> ComputedExplainAsync(string productId, string entityKey, string ruleKey, string objectId)
        {
            var x = await ComputedCtxAsync(productId, entityKey);
            var rule = x.Defs.FirstOrDefault(r => r.Id == ruleKey || string.Equals(r.Name, ruleKey, StringComparison.OrdinalIgnoreCase))
                       ?? throw new ExploreException(404, "That computed property isn't available.");
            var rs = await CompileRuleAsync(x, rule, new());
            var c = x.C; var d = c.Dialect;
            var cols = new List<string> { $"r.{QuoteIdentifier(c.IdCol, d)}" };
            var nameProp = ExploreNameProp(c);
            cols.Add(nameProp == null ? "NULL" : $"r.{QuoteIdentifier(nameProp.Col, d)}");
            cols.Add($"{rs.ValueSql}");
            for (var i = 0; i < rs.Conds.Count; i++)
            {
                var cs = rs.Conds[i];
                // a hidden input is never read: its value is not selected at all
                cols.Add(cs.Hidden || cs.Value == null ? "NULL" : cs.Value);
                cols.Add(cs.Hidden ? "NULL" : $"CASE WHEN {cs.Test} THEN 1 WHEN NOT ({cs.Test}) THEN 0 END");
            }
            var where = $" WHERE r.{QuoteIdentifier(c.IdCol, d)} = {ExploreLit(c.IdProp, objectId, d)}";
            var res = await ExecuteRawSqlAsync(c.Connection, ExplorePage(c, string.Join(", ", cols), where, "", 2, 0), d, 2, 0);
            var row = res?.Output?.Rows?.Data?.FirstOrDefault() ?? throw new ExploreException(404, $"No {c.Entity.Name} has that key.");
            var name = Cell(row[1])?.ToString();
            var objName = string.IsNullOrWhiteSpace(name) ? $"{c.Entity.Name} {objectId}" : name!;
            var result = Flag(row[2]);
            var items = new List<ComputedExplainItem>();
            for (var i = 0; i < rs.Conds.Count; i++)
            {
                var cs = rs.Conds[i];
                if (cs.Hidden) { items.Add(new ComputedExplainItem("Part of this rule uses information you can't see.", true, null, null, null, null)); continue; }
                var val = Cell(row[3 + 2 * i]);
                var shown = val is bool b ? (b ? "true" : "false") : cs.Kind == "bool" && Flag(val) is { } fb ? (fb ? "true" : "false") : val?.ToString() ?? "no value";
                items.Add(new ComputedExplainItem(cs.Label, false, shown, cs.Expected, Flag(row[4 + 2 * i]), cs.Path));
            }
            var lower = rule.Name.ToLowerInvariant();
            var headline = result switch
            {
                true => $"{objName} is {lower}.",
                false => $"{objName} is not {lower}.",
                _ => $"Whether {objName} is {lower} can't be shown to you.",
            };
            var notice = rs.PartlyHidden ? "Part of this rule uses information you can't see, so that part is hidden." : null;
            return new ComputedExplanation(rule.Name, c.Entity.Name, objectId, objName, result, headline, rule.Combine, items, notice);
        }
    }
}
