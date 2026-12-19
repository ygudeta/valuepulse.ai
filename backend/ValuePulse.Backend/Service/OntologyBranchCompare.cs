using System.Text.Json;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>One thing in an ontology (entity, relationship, action or rule), reduced to what Compare shows.</summary>
    public sealed class OntologyItem
    {
        public string Kind { get; set; } = "";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>Label, fingerprint (what decides "changed"; uses ids so a rename does not change dependants) and display text.</summary>
        public List<(string Label, string Fp, string Show)> Fields { get; set; } = new();
        /// <summary>Entity attributes by name (fingerprint), for "added a, removed b".</summary>
        public Dictionary<string, string> Parts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string Fingerprint => string.Join("\u0001", Fields.Select(f => f.Label + "=" + f.Fp)) + "\u0002" + string.Join("\u0001", Parts.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => p.Key + "=" + p.Value));
        public List<string> Lines => Fields.Where(f => !string.IsNullOrWhiteSpace(f.Show)).Select(f => $"{f.Label}: {f.Show}").ToList();
    }

    public sealed class OntologyChangeItem
    {
        public string Kind { get; set; } = "";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>added | changed | removed</summary>
        public string Change { get; set; } = "";
        public string Sentence { get; set; } = "";
        public List<string> Before { get; set; } = new();
        public List<string> After { get; set; } = new();
        public string? RenamedFrom { get; set; }
    }

    public sealed class OntologyConflictItem
    {
        public string Key { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Sentence { get; set; } = "";
        public List<string> Certified { get; set; } = new();
        public List<string> Branch { get; set; } = new();
        public bool CertifiedRemoved { get; set; }
        public bool BranchRemoved { get; set; }
    }

    public sealed class OntologyCompareResult
    {
        public List<OntologyChangeItem> Added { get; set; } = new();
        public List<OntologyChangeItem> Changed { get; set; } = new();
        public List<OntologyChangeItem> Removed { get; set; } = new();
        public List<OntologyConflictItem> Conflicts { get; set; } = new();
    }

    /// <summary>Compares ontology documents item by item, by stable id (a rename is a change, not a remove plus an add).</summary>
    public static class OntologyBranchCompare
    {
        public const string Entity = "Entity", Relationship = "Relationship", Action = "Action", Rule = "Rule";

        public static string EdgeId(SemanticEdge r) => $"{r.SourceEntityId}|{r.TargetEntityId}|{r.RelationshipVerb}";

        public static List<OntologyItem> Items(BusinessOntology? o)
        {
            var list = new List<OntologyItem>();
            if (o == null) return list;
            var names = (o.Entities ?? new()).Where(e => e.Id != null).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First().Name ?? g.Key);
            string N(string? id) => id != null && names.TryGetValue(id, out var n) ? n : (id ?? "?");

            foreach (var e in o.Entities ?? new())
            {
                var it = new OntologyItem { Kind = Entity, Id = e.Id ?? "", Name = e.Name ?? e.Id ?? "" };
                it.Fields.Add(("Name", e.Name ?? "", e.Name ?? ""));
                it.Fields.Add(("Type", e.Type ?? "", e.Type ?? ""));
                it.Fields.Add(("Description", e.Description ?? "", e.Description ?? ""));
                it.Fields.Add(("Who sees rows", e.Access ?? "", e.Access ?? ""));
                it.Fields.Add(("Table", string.Join(",", (e.MappedTableIds ?? new()).OrderBy(x => x)), string.Join(", ", e.MappedTableIds ?? new())));
                var attrs = e.KeyAttributes ?? new();
                it.Fields.Add(("Attributes", "", string.Join(", ", attrs.Select(a => a.Name))));
                foreach (var a in attrs)
                    if (a.Name != null) it.Parts[a.Name] = $"{a.DataType}|{a.Description}|{a.Column}|{a.Access}";
                it.Fields.Add(("Computed", string.Join(",", (e.Computed ?? new()).Select(c => c.Name).OrderBy(x => x)), string.Join(", ", (e.Computed ?? new()).Select(c => c.Name))));
                list.Add(it);
            }
            foreach (var r in o.Relationships ?? new())
            {
                var it = new OntologyItem { Kind = Relationship, Id = EdgeId(r), Name = $"{N(r.SourceEntityId)} {r.RelationshipVerb} {N(r.TargetEntityId)}" };
                it.Fields.Add(("From", r.SourceEntityId ?? "", N(r.SourceEntityId)));
                it.Fields.Add(("Verb", r.RelationshipVerb ?? "", r.RelationshipVerb ?? ""));
                it.Fields.Add(("To", r.TargetEntityId ?? "", N(r.TargetEntityId)));
                it.Fields.Add(("Description", r.Description ?? "", r.Description ?? ""));
                it.Fields.Add(("Cardinality", r.Cardinality ?? "", r.Cardinality ?? ""));
                var join = string.Join(", ", (r.JoinColumns ?? new()).Select(j => $"{j.SourceColumn} = {j.TargetColumn}"));
                it.Fields.Add(("Joins on", join, join));
                list.Add(it);
            }
            foreach (var a in o.Actions ?? new())
            {
                var it = new OntologyItem { Kind = Action, Id = a.Id ?? "", Name = a.Name ?? a.Id ?? "" };
                it.Fields.Add(("Name", a.Name ?? "", a.Name ?? ""));
                it.Fields.Add(("Description", a.Description ?? "", a.Description ?? ""));
                it.Fields.Add(("Changes", a.EntityId ?? "", N(a.EntityId)));
                it.Fields.Add(("Key column", a.KeyColumn ?? "", a.KeyColumn ?? ""));
                var fields = string.Join(", ", (a.Fields ?? new()).Select(f => f.Column + (f.Allowed is { Count: > 0 } ? $" ({string.Join("/", f.Allowed)})" : "") + (f.Required ? "" : " optional")));
                it.Fields.Add(("Fields", fields, fields));
                it.Fields.Add(("Needs approval", a.RequiresApproval.ToString(), a.RequiresApproval ? "yes" : "no"));
                it.Fields.Add(("Enabled", a.Enabled.ToString(), a.Enabled ? "yes" : "no"));
                list.Add(it);
            }
            foreach (var r in o.Rules ?? new())
            {
                var it = new OntologyItem { Kind = Rule, Id = r.Id ?? "", Name = r.Name ?? r.Id ?? "" };
                it.Fields.Add(("Name", r.Name ?? "", r.Name ?? ""));
                it.Fields.Add(("Description", r.Description ?? "", r.Description ?? ""));
                it.Fields.Add(("Kind", r.Kind ?? "", r.Kind ?? ""));
                it.Fields.Add(("Applies to", r.AppliesTo ?? "", N(r.AppliesTo)));
                it.Fields.Add(("Severity", r.Severity ?? "", r.Severity ?? ""));
                it.Fields.Add(("Penalty", r.Penalty?.ToString() ?? "", r.Penalty?.ToString() ?? ""));
                it.Fields.Add(("Enabled", r.Enabled.ToString(), r.Enabled ? "yes" : "no"));
                var p = r.Params?.GetRawText() ?? "";
                it.Fields.Add(("Settings", p, p));
                list.Add(it);
            }
            return list;
        }

        private static string Key(OntologyItem i) => i.Kind + ":" + i.Id;

        /// <summary>What the branch changes compared with the version it started from.</summary>
        public static OntologyCompareResult Compare(BusinessOntology? from, BusinessOntology? to)
        {
            var a = Items(from).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
            var b = Items(to).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
            var result = new OntologyCompareResult();
            string Name(string? id, BusinessOntology? o) => o?.Entities?.FirstOrDefault(e => e.Id == id)?.Name ?? id ?? "?";

            foreach (var kv in b)
            {
                if (!a.TryGetValue(kv.Key, out var before))
                {
                    result.Added.Add(new OntologyChangeItem { Kind = kv.Value.Kind, Id = kv.Value.Id, Name = kv.Value.Name, Change = "added", After = kv.Value.Lines, Sentence = $"{kv.Value.Kind} {kv.Value.Name} added." });
                    continue;
                }
                if (before.Fingerprint == kv.Value.Fingerprint) continue;
                result.Changed.Add(Describe(before, kv.Value, from, to));
            }
            foreach (var kv in a)
                if (!b.ContainsKey(kv.Key))
                {
                    var users = Followers(kv.Value, from);
                    result.Removed.Add(new OntologyChangeItem
                    {
                        Kind = kv.Value.Kind, Id = kv.Value.Id, Name = kv.Value.Name, Change = "removed", Before = kv.Value.Lines,
                        Sentence = $"{kv.Value.Kind} {kv.Value.Name} removed" + (users.Length > 0 ? $"; {users} in the certified version used it." : "."),
                    });
                }
            return result;
        }

        private static OntologyChangeItem Describe(OntologyItem before, OntologyItem after, BusinessOntology? from, BusinessOntology? to)
        {
            var changed = after.Fields.Where(f => before.Fields.FirstOrDefault(x => x.Label == f.Label) is var o && o.Label != null && o.Fp != f.Fp).Select(f => f.Label).ToList();
            var parts = new List<string>();
            string? renamedFrom = null;
            var nameChanged = before.Name != after.Name && after.Kind != Relationship;
            if (nameChanged)
            {
                renamedFrom = before.Name;
                parts.Add($"{after.Kind} {before.Name} renamed to {after.Name}");
            }
            var other = changed.Where(c => c != "Name" && c != "Attributes").Select(c => c.ToLowerInvariant()).ToList();
            var added = after.Parts.Keys.Where(k => !before.Parts.ContainsKey(k)).ToList();
            var gone = before.Parts.Keys.Where(k => !after.Parts.ContainsKey(k)).ToList();
            var edited = after.Parts.Where(p => before.Parts.TryGetValue(p.Key, out var v) && v != p.Value).Select(p => p.Key).ToList();
            var attr = new List<string>();
            if (added.Count > 0) attr.Add("added " + string.Join(", ", added));
            if (gone.Count > 0) attr.Add("removed " + string.Join(", ", gone));
            if (edited.Count > 0) attr.Add("changed " + string.Join(", ", edited));
            var detail = new List<string>();
            if (other.Count > 0) detail.Add(string.Join(", ", other));
            if (attr.Count > 0) detail.Add("attributes (" + string.Join("; ", attr) + ")");
            string sentence;
            if (nameChanged)
            {
                sentence = parts[0] + (detail.Count > 0 ? "; also changed: " + string.Join(", ", detail) : "");
                var follow = Followers(after, to);
                if (follow.Length > 0)
                    sentence += $"; {follow} {(follow.StartsWith("1 ") && !follow.Contains(" and ") && !follow.Contains(',') ? "follows" : "follow")} it";
            }
            else
                sentence = $"{after.Kind} {after.Name} changed: " + (detail.Count > 0 ? string.Join(", ", detail) : "details");
            return new OntologyChangeItem
            {
                Kind = after.Kind, Id = after.Id, Name = after.Name, Change = "changed", Sentence = sentence + ".",
                Before = before.Lines, After = after.Lines, RenamedFrom = renamedFrom,
            };
        }

        /// <summary>For an entity: "2 relationships, 1 rule and 1 action" that point at it in this version (empty for other kinds).</summary>
        private static string Followers(OntologyItem item, BusinessOntology? o)
        {
            if (item.Kind != Entity || o == null) return "";
            var rel = (o.Relationships ?? new()).Count(r => r.SourceEntityId == item.Id || r.TargetEntityId == item.Id);
            var rules = (o.Rules ?? new()).Count(r => r.AppliesTo == item.Id);
            var acts = (o.Actions ?? new()).Count(r => r.EntityId == item.Id);
            var bits = new List<string>();
            if (rel > 0) bits.Add($"{rel} relationship{(rel == 1 ? "" : "s")}");
            if (rules > 0) bits.Add($"{rules} rule{(rules == 1 ? "" : "s")}");
            if (acts > 0) bits.Add($"{acts} action{(acts == 1 ? "" : "s")}");
            if (bits.Count == 0) return "";
            return bits.Count == 1 ? bits[0] : string.Join(", ", bits.Take(bits.Count - 1)) + " and " + bits[^1];
        }

        // ---------------------------------------------------------------- three-way merge

        public sealed class Resolution
        {
            /// <summary>certified | branch | edit</summary>
            public string Choice { get; set; } = "";
            public string? Name { get; set; }
            public string? Description { get; set; }
        }

        /// <summary>Items changed on both sides since the branch started, and not changed the same way.</summary>
        public static List<OntologyConflictItem> Conflicts(BusinessOntology baseO, BusinessOntology certified, BusinessOntology branch)
        {
            var b = Items(baseO).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
            var m = Items(certified).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
            var r = Items(branch).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
            var list = new List<OntologyConflictItem>();
            foreach (var key in b.Keys.Concat(m.Keys).Concat(r.Keys).Distinct())
            {
                b.TryGetValue(key, out var bi); m.TryGetValue(key, out var mi); r.TryGetValue(key, out var ri);
                var fb = bi?.Fingerprint; var fm = mi?.Fingerprint; var fr = ri?.Fingerprint;
                if (fb == fr || fb == fm || fm == fr) continue;
                var any = (mi ?? ri ?? bi)!;
                var how = (mi == null ? "removed in the certified version" : "changed in the certified version") + " and " + (ri == null ? "removed on the branch" : "changed on the branch");
                list.Add(new OntologyConflictItem
                {
                    Key = key, Kind = any.Kind, Id = any.Id, Name = (ri ?? mi ?? bi)!.Name,
                    Sentence = $"{any.Kind} {(ri ?? mi ?? bi)!.Name}: {how}.",
                    Certified = mi?.Lines ?? new(), Branch = ri?.Lines ?? new(), CertifiedRemoved = mi == null, BranchRemoved = ri == null,
                });
            }
            return list;
        }

        private static T Clone<T>(T x) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(x))!;

        /// <summary>The new certified content: the certified version plus the branch's changes; conflicting items follow the merger's choice.</summary>
        public static BusinessOntology Merge(BusinessOntology baseO, BusinessOntology certified, BusinessOntology branch, IReadOnlyDictionary<string, Resolution> picks)
        {
            var result = Clone(certified);
            var b = Items(baseO).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
            var m = Items(certified).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
            var r = Items(branch).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
            var conflicts = Conflicts(baseO, certified, branch).ToDictionary(c => c.Key);

            foreach (var key in b.Keys.Concat(m.Keys).Concat(r.Keys).Distinct())
            {
                b.TryGetValue(key, out var bi); r.TryGetValue(key, out var ri);
                var branchChanged = bi?.Fingerprint != ri?.Fingerprint;
                if (conflicts.ContainsKey(key))
                {
                    var pick = picks.TryGetValue(key, out var p) ? p : throw new OntologyEditException(409, "Choose what to do with every conflicting item.");
                    if (pick.Choice == "certified") continue;
                    if (pick.Choice is not ("branch" or "edit")) throw new OntologyEditException(400, "Choose Keep certified, Use branch or Edit.");
                    ApplyBranch(result, branch, key, ri, pick.Choice == "edit" ? pick : null, m.ContainsKey(key));
                }
                else if (branchChanged)
                    ApplyBranch(result, branch, key, ri, null, m.ContainsKey(key));
            }
            if (baseO.Description == certified.Description) result.Description = branch.Description;
            return result;
        }

        private static void ApplyBranch(BusinessOntology target, BusinessOntology branch, string key, OntologyItem? branchItem, Resolution? edit, bool existsInTarget)
        {
            var kind = key[..key.IndexOf(':')];
            var id = key[(key.IndexOf(':') + 1)..];
            switch (kind)
            {
                case Entity:
                    Put(target.Entities ??= new(), e => e.Id == id, branch.Entities?.FirstOrDefault(e => e.Id == id), edit, (e, x) => { if (!string.IsNullOrWhiteSpace(x.Name)) e.Name = x.Name!; if (x.Description != null) e.Description = x.Description; });
                    break;
                case Relationship:
                    Put(target.Relationships ??= new(), e => EdgeId(e) == id, branch.Relationships?.FirstOrDefault(e => EdgeId(e) == id), edit, (e, x) => { if (x.Description != null) e.Description = x.Description; });
                    break;
                case Action:
                    Put(target.Actions ??= new(), e => e.Id == id, branch.Actions?.FirstOrDefault(e => e.Id == id), edit, (e, x) => { if (!string.IsNullOrWhiteSpace(x.Name)) e.Name = x.Name!; if (x.Description != null) e.Description = x.Description; });
                    break;
                case Rule:
                    Put(target.Rules ??= new(), e => e.Id == id, branch.Rules?.FirstOrDefault(e => e.Id == id), edit, (e, x) => { if (!string.IsNullOrWhiteSpace(x.Name)) e.Name = x.Name!; if (x.Description != null) e.Description = x.Description; });
                    break;
            }
        }

        private static void Put<T>(List<T> list, Func<T, bool> match, T? from, Resolution? edit, Action<T, Resolution> apply) where T : class
        {
            var at = list.FindIndex(x => match(x));
            if (from == null) { if (at >= 0) list.RemoveAt(at); return; }
            var copy = Clone(from);
            if (edit != null) apply(copy, edit);
            if (at >= 0) list[at] = copy; else list.Add(copy);
        }

        /// <summary>Things in the merged content that point at an entity that no longer exists.</summary>
        public static List<string> Dangling(BusinessOntology o)
        {
            var ids = (o.Entities ?? new()).Select(e => e.Id).ToHashSet();
            var bad = new List<string>();
            bad.AddRange((o.Relationships ?? new()).Where(r => !ids.Contains(r.SourceEntityId) || !ids.Contains(r.TargetEntityId)).Select(r => $"relationship {r.RelationshipVerb}"));
            bad.AddRange((o.Rules ?? new()).Where(r => !ids.Contains(r.AppliesTo)).Select(r => $"rule {r.Name}"));
            bad.AddRange((o.Actions ?? new()).Where(a => !ids.Contains(a.EntityId)).Select(a => $"action {a.Name}"));
            return bad;
        }
    }
}
