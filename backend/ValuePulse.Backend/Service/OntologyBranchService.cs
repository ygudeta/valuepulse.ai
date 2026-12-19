using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.OntologyAutomations;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    public sealed class BranchReviewEntry
    {
        public DateTime At { get; set; } = DateTime.UtcNow;
        public long ById { get; set; }
        public string By { get; set; } = "";
        /// <summary>comment | changes_requested | approved</summary>
        public string Kind { get; set; } = "comment";
        public string? Text { get; set; }
    }

    public sealed class ImpactItem
    {
        public string Key { get; set; } = "";
        /// <summary>Saved object set | App | Automation | Verified answer</summary>
        public string Kind { get; set; } = "";
        public string Name { get; set; } = "";
        public string Uses { get; set; } = "";
    }

    public sealed class MergeRequest
    {
        public string? Note { get; set; }
        public Dictionary<string, OntologyBranchCompare.Resolution>? Resolutions { get; set; }
        public List<string>? Acknowledged { get; set; }
    }

    /// <summary>
    /// Ontology branches: a named working copy of the certified ontology that is compared, proposed, approved and merged
    /// as a new certified version; and the version list with restore (a restore is a new version). The live ontology
    /// document is only written by Merge and Restore.
    /// </summary>
    public class OntologyBranchService
    {
        private static readonly JsonSerializerOptions Json = new();
        private readonly AppDbContext _db;
        private readonly ArangoGraphService _arango;
        private readonly OntologyEditService _edits;
        private readonly ICurrentUserContext _user;

        public OntologyBranchService(AppDbContext db, ArangoGraphService arango, OntologyEditService edits, ICurrentUserContext user)
        { _db = db; _arango = arango; _edits = edits; _user = user; }

        /// <summary>Brings the concept graph PulseIQ validates against in line with the new certified content.</summary>
        protected virtual Task RebuildGraphAsync(long productId, OntologyVertex live, CancellationToken ct) => _edits.RebuildGraphAsync(productId, live, ct);

        public static BusinessOntology Read(string? json)
        {
            var o = string.IsNullOrWhiteSpace(json) ? new BusinessOntology() : JsonSerializer.Deserialize<BusinessOntology>(json, Json) ?? new BusinessOntology();
            o.Entities ??= new(); o.Relationships ??= new(); o.Rules ??= new(); o.Actions ??= new();
            return o;
        }
        public static string Write(BusinessOntology o) => JsonSerializer.Serialize(o, Json);

        private async Task<(long Id, string Name)> WhoAsync(CancellationToken ct)
        {
            var name = await _db.Users.AsNoTracking().Where(u => u.Id == _user.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct);
            return (_user.UserId, name ?? $"User {_user.UserId}");
        }

        private async Task<OntologyVertex> LiveAsync(long productId)
        {
            var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == _user.CompanyId);
            if (product == null) throw new OntologyEditException(404, "Product not found.");
            var o = await _arango.GetOntologyByProductIdAsync(productId.ToString());
            if (o?.Content == null) throw new OntologyEditException(404, "This product has no ontology yet.");
            o.History ??= new();
            return o;
        }

        public async Task<OntologyBranchDb> GetAsync(long productId, long branchId, CancellationToken ct)
        {
            var b = await _db.OntologyBranches.FirstOrDefaultAsync(x => x.Id == branchId && x.ProductId == productId && x.CompanyId == _user.CompanyId, ct);
            return b ?? throw new OntologyEditException(404, "Branch not found.");
        }

        // ---------------------------------------------------------------- versions

        /// <summary>Makes sure the certified version in place has a stored copy, so it can be compared with and restored.</summary>
        private async Task EnsureCurrentVersionAsync(OntologyVertex live, long productId, CancellationToken ct)
        {
            if (live.Certification?.Status != "certified") return;
            var v = Math.Max(1, live.Version);
            if (await _db.OntologyVersions.AnyAsync(x => x.ProductId == productId && x.Version == v, ct)) return;
            _db.OntologyVersions.Add(new OntologyVersionDb
            {
                CompanyId = _user.CompanyId, ProductId = productId, Version = v, Kind = "certify", ContentJson = Write(live.Content),
                ById = live.Certification.CertifiedById, ByName = live.Certification.CertifiedBy, At = live.Certification.CertifiedAt ?? DateTime.UtcNow,
                Note = "Certified version in place before branches",
            });
            await _db.SaveChangesAsync(ct);
        }

        /// <summary>Called after a normal certify: keeps that version so it can be restored later.</summary>
        public async Task RecordCertifiedAsync(long productId, CancellationToken ct)
        {
            try { await EnsureCurrentVersionAsync(await LiveAsync(productId), productId, ct); }
            catch (Exception) { /* the certify itself succeeded; the copy is made the next time versions are listed */ }
        }

        public async Task<object> VersionsAsync(long productId, CancellationToken ct)
        {
            var live = await LiveAsync(productId);
            await EnsureCurrentVersionAsync(live, productId, ct);
            var rows = await _db.OntologyVersions.AsNoTracking().Where(x => x.ProductId == productId && x.CompanyId == _user.CompanyId).OrderByDescending(x => x.Version).ToListAsync(ct);
            var current = live.Certification?.Status == "certified" ? Math.Max(1, live.Version) : (int?)null;
            return new
            {
                currentVersion = current,
                versions = rows.Select(r => new { r.Version, r.Kind, by = r.ByName, at = r.At, r.Note, r.RestoredFrom, r.BranchId, isCurrent = r.Version == current }).ToList(),
            };
        }

        public async Task<object> RestoreAsync(long productId, int version, string? reason, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(reason)) throw new OntologyEditException(400, "Say why you are restoring this version.");
            var live = await LiveAsync(productId);
            await EnsureCurrentVersionAsync(live, productId, ct);
            var old = await _db.OntologyVersions.AsNoTracking().FirstOrDefaultAsync(x => x.ProductId == productId && x.CompanyId == _user.CompanyId && x.Version == version, ct)
                ?? throw new OntologyEditException(404, "That version was not found.");
            var who = await WhoAsync(ct);
            var now = DateTime.UtcNow;
            var next = Math.Max(1, live.Version) + 1;
            live.Content = Read(old.ContentJson);
            live.Version = next;
            live.Certification = new OntologyCertification { Status = "certified", CertifiedBy = who.Name, CertifiedById = who.Id, CertifiedAt = now, CertifiedVersion = next };
            AddHistory(live, who, "restore", $"Restored version {version} as version {next}. Reason: {reason.Trim()}", now);
            await _arango.UpsertVertexAsync("Ontology", live.Key, live);
            await RebuildGraphAsync(productId, live, ct);
            _db.OntologyVersions.Add(new OntologyVersionDb
            {
                CompanyId = _user.CompanyId, ProductId = productId, Version = next, Kind = "restore", ContentJson = old.ContentJson,
                ById = who.Id, ByName = who.Name, At = now, Note = reason.Trim(), RestoredFrom = version,
            });
            await _db.SaveChangesAsync(ct);
            return new { version = next, restoredFrom = version };
        }

        private static void AddHistory(OntologyVertex o, (long Id, string Name) who, string action, string summary, DateTime at)
        {
            o.History.Add(new OntologyChange { At = at, By = who.Name, ById = who.Id, Action = action, Summary = summary });
            if (o.History.Count > 200) o.History.RemoveRange(0, o.History.Count - 200);
        }

        // ---------------------------------------------------------------- branches

        public static object Summary(OntologyBranchDb b, int? liveVersion = null) => new
        {
            id = b.Id, b.Name, b.Status, b.BaseVersion, createdBy = b.CreatedByName, createdById = b.CreatedById, b.CreatedAt, b.UpdatedAt, b.WorkVersion,
            proposedBy = b.ProposedByName, proposedById = b.ProposedById, b.ProposedAt, b.ProposalNote,
            approvedBy = b.ApprovedByName, approvedById = b.ApprovedById, b.ApprovedAt,
            mergedBy = b.MergedByName, b.MergedAt, b.MergeNote, b.MergedVersion,
            review = JsonSerializer.Deserialize<List<BranchReviewEntry>>(b.ReviewJson, Json) ?? new(),
            mainChanged = liveVersion != null && b.Status is "open" or "in_review" && liveVersion != b.BaseVersion,
            liveVersion,
        };

        public async Task<object> ListAsync(long productId, CancellationToken ct)
        {
            var live = await LiveAsync(productId);
            var rows = await _db.OntologyBranches.AsNoTracking().Where(x => x.ProductId == productId && x.CompanyId == _user.CompanyId).OrderByDescending(x => x.UpdatedAt).Take(50).ToListAsync(ct);
            return new
            {
                certified = live.Certification?.Status == "certified",
                liveVersion = Math.Max(1, live.Version),
                branches = rows.Select(r => Summary(r, Math.Max(1, live.Version))).ToList(),
            };
        }

        public async Task<object> DetailAsync(long productId, long branchId, CancellationToken ct)
        {
            var live = await LiveAsync(productId);
            var b = await GetAsync(productId, branchId, ct);
            return Summary(b, Math.Max(1, live.Version));
        }

        public async Task<object> StartAsync(long productId, string? name, CancellationToken ct)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new OntologyEditException(400, "Give the branch a name.");
            if (name.Length > 120) throw new OntologyEditException(400, "Keep the branch name under 120 characters.");
            var live = await LiveAsync(productId);
            if (live.Certification?.Status != "certified")
                throw new OntologyEditException(409, "Branches start from a certified ontology. Certify this one first.");
            var open = await _db.OntologyBranches.Where(x => x.ProductId == productId && x.CompanyId == _user.CompanyId && (x.Status == "open" || x.Status == "in_review")).Select(x => x.Name).ToListAsync(ct);
            if (open.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                throw new OntologyEditException(409, $"A branch named \"{name}\" is already open. Pick another name.");
            await EnsureCurrentVersionAsync(live, productId, ct);
            var who = await WhoAsync(ct);
            var json = Write(live.Content);
            var b = new OntologyBranchDb
            {
                CompanyId = _user.CompanyId, ProductId = productId, Name = name, Status = "open", BaseVersion = Math.Max(1, live.Version),
                BaseJson = json, ContentJson = json, WorkVersion = Math.Max(1, live.Version), CreatedById = who.Id, CreatedByName = who.Name,
            };
            _db.OntologyBranches.Add(b);
            await _db.SaveChangesAsync(ct);
            return Summary(b, Math.Max(1, live.Version));
        }

        public async Task CloseAsync(long productId, long branchId, CancellationToken ct)
        {
            var b = await GetAsync(productId, branchId, ct);
            if (b.Status is "merged" or "closed") throw new OntologyEditException(409, "This branch is already finished.");
            b.Status = "closed"; b.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        /// <summary>The branch's content in the graph shape the Review screen reads (entities, relationships, rules), plus its actions.</summary>
        public async Task<object> GraphAsync(long productId, long branchId, OntologyGrounding grounding, CancellationToken ct)
        {
            var live = await LiveAsync(productId);
            var b = await GetAsync(productId, branchId, ct);
            var view = new OntologyVertex
            {
                Key = live.Key, ProductId = live.ProductId, Domain = live.Domain, TypeColors = live.TypeColors, Content = Read(b.ContentJson),
                Version = b.WorkVersion, Certification = new OntologyCertification { Status = "draft" }, History = new(),
            };
            return await grounding.DecorateAsync(OntologyEditService.ToGraph(view), view);
        }

        public async Task<OntologyCompareResult> CompareAsync(long productId, long branchId, CancellationToken ct)
        {
            var live = await LiveAsync(productId);
            var b = await GetAsync(productId, branchId, ct);
            var baseO = Read(b.BaseJson);
            var res = OntologyBranchCompare.Compare(baseO, Read(b.ContentJson));
            if (b.Status is "open" or "in_review" && Math.Max(1, live.Version) != b.BaseVersion)
                res.Conflicts = OntologyBranchCompare.Conflicts(baseO, live.Content, Read(b.ContentJson));
            return res;
        }

        // ---------------------------------------------------------------- proposal and review

        public async Task<object> ProposeAsync(long productId, long branchId, string? note, CancellationToken ct)
        {
            var b = await GetAsync(productId, branchId, ct);
            if (b.Status != "open") throw new OntologyEditException(409, "Only an open branch can be proposed.");
            var diff = OntologyBranchCompare.Compare(Read(b.BaseJson), Read(b.ContentJson));
            if (diff.Added.Count + diff.Changed.Count + diff.Removed.Count == 0)
                throw new OntologyEditException(400, "This branch has no changes yet. Edit something before you propose it.");
            var who = await WhoAsync(ct);
            b.Status = "in_review"; b.ProposedById = who.Id; b.ProposedByName = who.Name; b.ProposedAt = DateTime.UtcNow;
            b.ProposalNote = (note ?? "").Trim(); b.ApprovedById = null; b.ApprovedByName = null; b.ApprovedAt = null; b.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return Summary(b);
        }

        /// <summary>action: comment | changes_requested | approve. The proposer never approves their own proposal.</summary>
        public async Task<object> ReviewAsync(long productId, long branchId, string? action, string? text, CancellationToken ct)
        {
            var b = await GetAsync(productId, branchId, ct);
            if (b.Status != "in_review") throw new OntologyEditException(409, "Only a proposal in review can be reviewed.");
            var who = await WhoAsync(ct);
            action = (action ?? "").Trim().ToLowerInvariant();
            if (action is not ("comment" or "changes_requested" or "approve")) throw new OntologyEditException(400, "Choose comment, changes requested or approve.");
            if (action == "approve" && who.Id == b.ProposedById)
                throw new OntologyEditException(403, "You proposed this change, so someone else with manage rights must approve it.");
            if (action != "approve" && string.IsNullOrWhiteSpace(text)) throw new OntologyEditException(400, "Write a comment.");
            var log = JsonSerializer.Deserialize<List<BranchReviewEntry>>(b.ReviewJson, Json) ?? new();
            log.Add(new BranchReviewEntry { ById = who.Id, By = who.Name, Kind = action == "approve" ? "approved" : action, Text = text?.Trim() });
            b.ReviewJson = JsonSerializer.Serialize(log, Json);
            if (action == "changes_requested") { b.Status = "open"; b.ApprovedById = null; b.ApprovedByName = null; b.ApprovedAt = null; }
            if (action == "approve") { b.ApprovedById = who.Id; b.ApprovedByName = who.Name; b.ApprovedAt = DateTime.UtcNow; }
            b.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return Summary(b);
        }

        // ---------------------------------------------------------------- impact

        /// <summary>Saved object sets, apps, automations and verified answers that use an entity or action the branch removes or renames.</summary>
        public async Task<List<ImpactItem>> ImpactAsync(long productId, long branchId, CancellationToken ct)
        {
            var b = await GetAsync(productId, branchId, ct);
            var diff = OntologyBranchCompare.Compare(Read(b.BaseJson), Read(b.ContentJson));
            var entities = new Dictionary<string, string>(); // id -> what happens to it
            var oldNames = new Dictionary<string, string>();
            foreach (var r in diff.Removed.Where(x => x.Kind == OntologyBranchCompare.Entity)) { entities[r.Id] = $"Entity {r.Name} (removed)"; oldNames[r.Id] = r.Name; }
            foreach (var c in diff.Changed.Where(x => x.Kind == OntologyBranchCompare.Entity && x.RenamedFrom != null)) { entities[c.Id] = $"Entity {c.RenamedFrom} (renamed to {c.Name})"; oldNames[c.Id] = c.RenamedFrom!; }
            var actions = diff.Removed.Where(x => x.Kind == OntologyBranchCompare.Action).ToDictionary(x => x.Id, x => $"Action {x.Name} (removed)");
            var list = new List<ImpactItem>();
            if (entities.Count == 0 && actions.Count == 0) return list;

            var ids = entities.Keys.ToList();
            foreach (var s in await _db.ExplorerSavedSets.AsNoTracking().Where(x => x.ProductId == productId && x.CompanyId == _user.CompanyId && ids.Contains(x.EntityId)).ToListAsync(ct))
                list.Add(new ImpactItem { Key = "set:" + s.Id, Kind = "Saved object set", Name = s.Name, Uses = entities[s.EntityId] });
            foreach (var a in await _db.Apps.AsNoTracking().Where(x => x.ProductId == productId && x.CompanyId == _user.CompanyId && ids.Contains(x.EntityId)).ToListAsync(ct))
                list.Add(new ImpactItem { Key = "app:" + a.Id, Kind = "App", Name = a.Name, Uses = entities[a.EntityId] });
            try
            {
                var autos = await _arango.QueryAsync<OntologyAutomationDoc>(
                    "FOR a IN @@c FILTER a.productId == @p AND a.companyId == @co RETURN a",
                    new Dictionary<string, object> { { "@c", OntologyAutomationService.Collection }, { "p", productId.ToString() }, { "co", _user.CompanyId } });
                foreach (var a in autos)
                {
                    if (entities.TryGetValue(a.EntityId ?? "", out var e)) list.Add(new ImpactItem { Key = "automation:" + a.Key, Kind = "Automation", Name = a.Name, Uses = e });
                    else if (a.ActionId != null && actions.TryGetValue(a.ActionId, out var ac)) list.Add(new ImpactItem { Key = "automation:" + a.Key, Kind = "Automation", Name = a.Name, Uses = ac });
                }
            }
            catch (Exception) { /* no automations stored yet */ }
            try
            {
                var answers = await _arango.QueryAsync<VerifiedAnswerDoc>(
                    "FOR v IN @@c FILTER v.companyId == @co AND v.productId == @p RETURN v",
                    new Dictionary<string, object> { { "@c", VerifiedAnswerService.Collection }, { "co", _user.CompanyId }, { "p", productId } });
                foreach (var v in answers)
                {
                    var text = string.Join(" ", new[] { v.Question, v.Sql }.Concat(v.Phrasings ?? new()));
                    foreach (var kv in oldNames)
                        if (text.Contains(kv.Value, StringComparison.OrdinalIgnoreCase)) { list.Add(new ImpactItem { Key = "verified:" + v.Key, Kind = "Verified answer", Name = v.Question, Uses = entities[kv.Key] }); break; }
                }
            }
            catch (Exception) { /* no verified answers stored yet */ }
            return list;
        }

        // ---------------------------------------------------------------- merge

        public async Task<object> MergeAsync(long productId, long branchId, MergeRequest request, CancellationToken ct, OntologyGrounding? grounding = null)
        {
            var b = await GetAsync(productId, branchId, ct);
            if (b.Status != "in_review") throw new OntologyEditException(409, "Only a proposal in review can be merged.");
            if (b.ApprovedById == null) throw new OntologyEditException(409, "Someone with manage rights has to approve this proposal first.");
            var who = await WhoAsync(ct);
            if (who.Id == b.ProposedById) throw new OntologyEditException(403, "You proposed this change, so someone else with manage rights must merge it.");

            var live = await LiveAsync(productId);
            if (live.Certification?.Status != "certified")
                throw new OntologyEditException(409, "The main ontology is not certified right now (it was edited or un-certified after this branch started). Certify it again, then merge.");
            var baseO = Read(b.BaseJson); var branchO = Read(b.ContentJson);
            var conflicts = Math.Max(1, live.Version) == b.BaseVersion ? new() : OntologyBranchCompare.Conflicts(baseO, live.Content, branchO);
            var picks = request.Resolutions ?? new();
            var open = conflicts.Where(c => !picks.ContainsKey(c.Key)).Select(c => c.Name).ToList();
            if (open.Count > 0)
                throw new OntologyEditException(409, $"Choose what to do with {open.Count} conflicting item(s): {string.Join(", ", open.Take(3))}.", new { conflicts = open });
            var impact = await ImpactAsync(productId, branchId, ct);
            var ack = (request.Acknowledged ?? new()).ToHashSet();
            var unchecked_ = impact.Where(i => !ack.Contains(i.Key)).Select(i => $"{i.Kind} {i.Name}").ToList();
            if (unchecked_.Count > 0)
                throw new OntologyEditException(409, $"Confirm you have checked {unchecked_.Count} item(s) that use removed or renamed things: {string.Join(", ", unchecked_.Take(3))}.", new { unchecked_ });

            var merged = OntologyBranchCompare.Merge(baseO, live.Content, branchO, picks);
            var dangling = OntologyBranchCompare.Dangling(merged);
            if (dangling.Count > 0)
                throw new OntologyEditException(422, $"The merged ontology would leave {string.Join(", ", dangling.Take(3))} pointing at an entity that was removed. Choose per item or fix the branch.", new { dangling });

            // the same certification checks a normal certify makes: nothing reaches the certified version unchecked
            var pending = merged.Entities.Where(e => e.Review is { Reviewed: false }).Select(e => e.Name).ToList();
            if (pending.Count > 0)
                throw new OntologyEditException(409, $"Review every entity before merging. {pending.Count} still need review: {string.Join(", ", pending.Take(5))}.", new { pending });
            if (grounding != null)
            {
                var ungrounded = new List<string>();
                foreach (var e in merged.Entities)
                    ungrounded.AddRange(OntologyGrounding.Ungrounded(e, await grounding.ColumnsForAsync(e)).Select(a => $"\"{a}\" on {e.Name}"));
                if (ungrounded.Count > 0)
                    throw new OntologyEditException(422, $"{ungrounded.Count} attribute(s) don't match any column of their source table: {string.Join(", ", ungrounded.Take(5))}. Fix them on the branch before merging.", new { ungrounded });
            }

            var now = DateTime.UtcNow;
            var next = Math.Max(1, live.Version) + 1;
            live.Content = merged;
            live.Version = next;
            live.Certification = new OntologyCertification { Status = "certified", CertifiedBy = who.Name, CertifiedById = who.Id, CertifiedAt = now, CertifiedVersion = next };
            var note = (request.Note ?? "").Trim();
            AddHistory(live, who, "merge", $"Merged branch \"{b.Name}\" as version {next}." + (note.Length > 0 ? " " + note : ""), now);
            await _arango.UpsertVertexAsync("Ontology", live.Key, live);
            await RebuildGraphAsync(productId, live, ct);
            _db.OntologyVersions.Add(new OntologyVersionDb
            {
                CompanyId = _user.CompanyId, ProductId = productId, Version = next, Kind = "merge", ContentJson = Write(merged),
                ById = who.Id, ByName = who.Name, At = now, Note = $"Merged branch \"{b.Name}\"" + (note.Length > 0 ? ": " + note : ""), BranchId = b.Id,
            });
            b.Status = "merged"; b.MergedById = who.Id; b.MergedByName = who.Name; b.MergedAt = now; b.MergeNote = note; b.MergedVersion = next; b.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            return new { version = next, branch = Summary(b) };
        }
    }
}
