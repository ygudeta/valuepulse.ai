using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Catalog;

public sealed class PlanColumn { public string Name { get; set; } = ""; public string ColumnKey { get; set; } = ""; public string Text { get; set; } = ""; public string Action { get; set; } = ""; }
public sealed class PlanLink { public string Name { get; set; } = ""; public string TableKey { get; set; } = ""; }
public sealed class PlanTest { public string Name { get; set; } = ""; public string? Column { get; set; } public string Status { get; set; } = "unknown"; }
public sealed class PlanTable
{
    public string TableKey { get; set; } = "";
    public string Schema { get; set; } = "";
    public string Name { get; set; } = "";
    public string ModelId { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>none | add | update | same | kept (kept: a person edited the text, so it stays)</summary>
    public string DescriptionAction { get; set; } = "none";
    public string? CurrentText { get; set; }
    public List<string> Tags { get; set; } = new();
    public List<PlanColumn> Columns { get; set; } = new();
    public List<PlanLink> Upstream { get; set; } = new();
    public List<PlanTest> Tests { get; set; } = new();
}
public sealed class PlanUnmatched { public string Name { get; set; } = ""; public string Reason { get; set; } = ""; }
public sealed class ImportPlan
{
    public string Project { get; set; } = "";
    public bool Existing { get; set; }
    public bool HasRunResults { get; set; }
    public List<PlanTable> Matched { get; set; } = new();
    public List<PlanUnmatched> Unmatched { get; set; } = new();
    /// <summary>Tables an earlier upload of this project imported that this upload no longer holds.</summary>
    public List<string> Stale { get; set; } = new();
}

/// <summary>
/// Imports a transformation project's manifest (and run results) onto a connection's catalog: descriptions, tags, column
/// documentation, model lineage and last test status, each kept as the import's own rows so it carries its origin and can be
/// removed. A description is written to a catalog page only when the page is empty or holds only text this import wrote
/// (the same rule as the source sync), so a person's edit always stays. Re-uploading updates in place.
/// </summary>
public sealed class ProjectImportService
{
    private readonly AppDbContext _db;
    private readonly ICatalogTargets _targets;
    private readonly AccessEventLog? _audit;

    public ProjectImportService(AppDbContext db, ICatalogTargets targets, AccessEventLog? audit = null) { _db = db; _targets = targets; _audit = audit; }

    /// <summary>
    /// Name matching: database (when both sides know it), schema and name, by the platform's rules. Platforms that fold or ignore
    /// case match on letters regardless of case; platforms that keep case match exactly.
    /// </summary>
    public static bool IgnoresCase(string? platform) => (platform ?? "").ToLowerInvariant() is not ("bigquery" or "clickhouse" or "mysql" or "mariadb");

    public static TargetTable? Resolve(string database, string schema, string name, List<TargetTable> tables, bool ignoreCase, out string reason)
    {
        var cmp = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        bool Db(TargetTable t) => database.Length == 0 || string.IsNullOrEmpty(t.Database) || string.Equals(t.Database, database, cmp);
        var inSchema = tables.Where(t => Db(t) && string.Equals(t.Schema, schema, cmp)).ToList();
        var exact = inSchema.Where(t => string.Equals(t.Name, name, StringComparison.Ordinal)).ToList();
        if (exact.Count == 1) { reason = ""; return exact[0]; }
        if (exact.Count > 1) { reason = $"More than one catalog table is named {schema}.{name} (in different databases): not guessed."; return null; }
        var folded = inSchema.Where(t => string.Equals(t.Name, name, cmp)).ToList();
        if (folded.Count == 1) { reason = ""; return folded[0]; }
        if (folded.Count > 1) { reason = $"Several catalog tables match {schema}.{name} apart from letter case: not guessed."; return null; }
        var elsewhere = tables.Where(t => string.Equals(t.Name, name, cmp)).Select(t => t.Schema).Distinct().Take(3).ToList();
        reason = elsewhere.Count > 0
            ? $"No table {schema}.{name} in the catalog; a table named {name} exists only in another schema ({string.Join(", ", elsewhere)}), so it was not matched."
            : $"No table {schema}.{name} in the catalog. Run the source's metadata refresh if it is new.";
        return null;
    }

    private static string Key(string tableKey, string columnKey, string kind, string name) => $"{tableKey}\u0001{columnKey}\u0001{kind}\u0001{name}";
    private static string KeyOf(ProjectImportItemDb i) => Key(i.TableKey, i.ColumnKey, i.Kind, i.Name);

    private sealed class Desired
    {
        public ProjectImportItemDb Item { get; init; } = null!;
        /// <summary>Text to write into the catalog page (description rows only); null for nothing.</summary>
        public string? Write { get; set; }
    }

    /// <summary>Works out what an upload would do, without writing anything. <paramref name="desired"/> carries the rows to store.</summary>
    private async Task<(ImportPlan Plan, List<Desired> Desired, ProjectImportDb? Import, List<ProjectImportItemDb> Existing)> PlanAsync(
        long companyId, long connectionId, string? platform, ParsedManifest m, CancellationToken ct)
    {
        var import = await _db.ProjectImports.FirstOrDefaultAsync(i => i.CompanyId == companyId && i.ConnectionId == connectionId && i.Name == m.Project, ct);
        var existing = import == null ? new List<ProjectImportItemDb>() : await _db.ProjectImportItems.Where(i => i.ImportId == import.Id).ToListAsync(ct);
        var tables = await _targets.LoadAsync(connectionId, ct);
        var ci = IgnoresCase(platform);
        var cmp = ci ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var plan = new ImportPlan { Project = m.Project, Existing = import != null, HasRunResults = m.HasRunResults };
        var desired = new List<Desired>();

        // each model against the catalog
        var byModel = new Dictionary<string, TargetTable>();
        foreach (var model in m.Models)
        {
            var t = Resolve(model.Database, model.Schema, model.Name, tables, ci, out var reason);
            if (t == null) plan.Unmatched.Add(new PlanUnmatched { Name = $"{model.Schema}.{model.Name}", Reason = reason });
            else if (byModel.Values.Any(x => x.Key == t.Key)) plan.Unmatched.Add(new PlanUnmatched { Name = $"{model.Schema}.{model.Name}", Reason = $"Another model in the project already matched the catalog table {t.Schema}.{t.Name}: not guessed." });
            else byModel[model.UniqueId] = t;
        }
        var tablesByKey = tables.ToDictionary(t => t.Key);

        PlanLink LinkOf(string id)
        {
            if (byModel.TryGetValue(id, out var t)) return new PlanLink { Name = $"{t.Schema}.{t.Name}", TableKey = t.Key };
            var other = m.Models.FirstOrDefault(x => x.UniqueId == id);
            if (other != null) return new PlanLink { Name = $"{other.Schema}.{other.Name}" };
            if (m.Sources.TryGetValue(id, out var s))
            {
                var st = Resolve(s.Database, s.Schema, s.Name, tables, ci, out _);
                return new PlanLink { Name = st != null ? $"{st.Schema}.{st.Name}" : $"{s.Schema}.{s.Name}", TableKey = st?.Key ?? "" };
            }
            return new PlanLink { Name = id.Split('.').Last() };
        }

        foreach (var model in m.Models)
        {
            if (!byModel.TryGetValue(model.UniqueId, out var t)) continue;
            var row = new PlanTable { TableKey = t.Key, Schema = t.Schema, Name = t.Name, ModelId = model.UniqueId };
            var now = DateTime.UtcNow;
            ProjectImportItemDb Item(string col, string kind, string name, string value, string? applied = null) =>
                existing.FirstOrDefault(x => KeyOf(x) == Key(t.Key, col, kind, name)) is { } e
                    ? new ProjectImportItemDb { Id = e.Id, ImportId = e.ImportId, TableKey = t.Key, ColumnKey = col, Kind = kind, Name = name, Value = value, AppliedText = applied, UpdatedAt = now }
                    : new ProjectImportItemDb { TableKey = t.Key, ColumnKey = col, Kind = kind, Name = name, Value = value, AppliedText = applied, UpdatedAt = now };
            ProjectImportItemDb? Old(string col, string kind, string name) => existing.FirstOrDefault(x => KeyOf(x) == Key(t.Key, col, kind, name));

            desired.Add(new Desired { Item = Item("", "model", $"{t.Schema}.{t.Name}", model.UniqueId) });

            // description: written only when the page is empty or holds only this import's own text
            if (!string.IsNullOrWhiteSpace(model.Description))
            {
                var outcome = SourceCatalogSyncService.Decide(t.Description, Old("", "description", "description")?.AppliedText, model.Description);
                row.Description = model.Description; row.CurrentText = t.Description;
                var hadOwn = Old("", "description", "description")?.AppliedText != null;
                var d = new Desired { Item = Item("", "description", "description", model.Description, outcome is SourceCatalogSyncService.DescriptionOutcome.Write ? model.Description : Old("", "description", "description")?.AppliedText) };
                switch (outcome)
                {
                    case SourceCatalogSyncService.DescriptionOutcome.Write: row.DescriptionAction = hadOwn ? "update" : "add"; d.Write = model.Description; break;
                    case SourceCatalogSyncService.DescriptionOutcome.Same: row.DescriptionAction = "same"; break;
                    default: row.DescriptionAction = "kept"; break;
                }
                desired.Add(d);
            }

            foreach (var tag in model.Tags.Distinct(StringComparer.Ordinal)) { row.Tags.Add(tag); desired.Add(new Desired { Item = Item("", "tag", tag, "") }); }

            var seenCols = new HashSet<string>();
            foreach (var c in model.Columns)
            {
                if (string.IsNullOrWhiteSpace(c.Description)) continue;
                var col = t.Columns.FirstOrDefault(x => string.Equals(x.Name, c.Name, cmp));
                if (col == null) { plan.Unmatched.Add(new PlanUnmatched { Name = $"{t.Schema}.{t.Name}.{c.Name}", Reason = "The catalog table has no column of that name, so its documentation was not imported." }); continue; }
                if (!seenCols.Add(col.Key)) continue;
                var old = Old(col.Key, "column", col.Name);
                var outcome = SourceCatalogSyncService.Decide(col.Description, old?.AppliedText, c.Description);
                var pc = new PlanColumn { Name = col.Name, ColumnKey = col.Key, Text = c.Description };
                var d = new Desired { Item = Item(col.Key, "column", col.Name, c.Description, outcome is SourceCatalogSyncService.DescriptionOutcome.Write ? c.Description : old?.AppliedText) };
                switch (outcome)
                {
                    case SourceCatalogSyncService.DescriptionOutcome.Write: pc.Action = old?.AppliedText != null ? "update" : "add"; d.Write = c.Description; break;
                    case SourceCatalogSyncService.DescriptionOutcome.Same: pc.Action = "same"; break;
                    default: pc.Action = "kept"; break;
                }
                row.Columns.Add(pc); desired.Add(d);
            }

            foreach (var up in model.DependsOn.Select(LinkOf).GroupBy(l => l.Name).Select(g => g.First()))
            {
                if (up.TableKey == t.Key) continue;
                row.Upstream.Add(up);
                desired.Add(new Desired { Item = Item("", "lineage", up.Name, up.TableKey) });
            }

            var rank = new Dictionary<string, int> { ["failed"] = 3, ["warning"] = 2, ["unknown"] = 1, ["passed"] = 0 };
            foreach (var g in m.Tests.Where(x => x.ModelId == model.UniqueId).GroupBy(x => (x.Name, Column: x.Column == null ? "" : (t.Columns.FirstOrDefault(c => string.Equals(c.Name, x.Column, cmp))?.Key ?? ""))))
            {
                var status = g.Select(x => m.TestStatus.GetValueOrDefault(x.UniqueId, "unknown")).OrderByDescending(s => rank[s]).First();
                var colName = g.First().Column;
                row.Tests.Add(new PlanTest { Name = g.Key.Name, Column = colName, Status = status });
                desired.Add(new Desired { Item = Item(g.Key.Column, "test", g.Key.Name, status) });
            }
            plan.Matched.Add(row);
        }

        // what an earlier upload imported for tables this upload no longer holds
        var matchedKeys = plan.Matched.Select(x => x.TableKey).ToHashSet();
        plan.Stale = existing.Where(i => i.Kind == "model" && !matchedKeys.Contains(i.TableKey)).Select(i => i.Name).OrderBy(x => x).ToList();
        return (plan, desired, import, existing);
    }

    public async Task<ImportPlan> PreviewAsync(long companyId, long connectionId, string? platform, ParsedManifest m, CancellationToken ct) =>
        (await PlanAsync(companyId, connectionId, platform, m, ct)).Plan;

    public async Task<ImportPlan> ApplyAsync(long companyId, long connectionId, string? platform, long byId, ParsedManifest m, CancellationToken ct)
    {
        var (plan, desired, import, existing) = await PlanAsync(companyId, connectionId, platform, m, ct);
        var tables = (await _targets.LoadAsync(connectionId, ct)).ToDictionary(t => t.Key);
        if (import == null)
        {
            import = new ProjectImportDb { CompanyId = companyId, ConnectionId = connectionId, Name = m.Project, CreatedById = byId };
            _db.ProjectImports.Add(import);
            await _db.SaveChangesAsync(ct);
        }

        // catalog writes first, undone if anything fails, so the import record never claims text that was not written
        var done = new List<(bool Column, string Key, string Previous)>();
        try
        {
            foreach (var d in desired.Where(x => x.Write != null))
            {
                var isCol = d.Item.Kind == "column";
                var t = tables[d.Item.TableKey];
                var previous = isCol ? t.Columns.First(c => c.Key == d.Item.ColumnKey).Description ?? "" : t.Description ?? "";
                if (isCol) await _targets.SetColumnDescriptionAsync(d.Item.ColumnKey, d.Write!, ct); else await _targets.SetTableDescriptionAsync(d.Item.TableKey, d.Write!, ct);
                done.Add((isCol, isCol ? d.Item.ColumnKey : d.Item.TableKey, previous));
            }

            var matched = plan.Matched.Select(x => x.TableKey).ToHashSet();
            var wanted = desired.Select(x => KeyOf(x.Item)).ToHashSet();
            var byKey = existing.ToDictionary(KeyOf);
            foreach (var d in desired)
            {
                if (byKey.TryGetValue(KeyOf(d.Item), out var e))
                { e.Value = d.Item.Value; e.AppliedText = d.Item.AppliedText; e.Stale = false; e.UpdatedAt = d.Item.UpdatedAt; }
                else _db.ProjectImportItems.Add(new ProjectImportItemDb { ImportId = import.Id, TableKey = d.Item.TableKey, ColumnKey = d.Item.ColumnKey, Kind = d.Item.Kind, Name = d.Item.Name, Value = d.Item.Value, AppliedText = d.Item.AppliedText, UpdatedAt = d.Item.UpdatedAt });
            }
            foreach (var e in existing.Where(x => !wanted.Contains(KeyOf(x))))
            {
                if (!matched.Contains(e.TableKey)) { e.Stale = true; continue; }
                // a table that is still in the project lost this item: take it off, and take back text the import itself wrote
                await UndoTextAsync(e, tables, done, ct);
                _db.ProjectImportItems.Remove(e);
            }

            import.UpdatedAt = DateTime.UtcNow; import.HasRunResults = m.HasRunResults;
            import.Matched = plan.Matched.Count; import.Unmatched = plan.Unmatched.Count; import.Stale = plan.Stale.Count;
            import.UnmatchedJson = System.Text.Json.JsonSerializer.Serialize(plan.Unmatched);
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            foreach (var w in Enumerable.Reverse(done))
            {
                try { if (w.Column) await _targets.SetColumnDescriptionAsync(w.Key, w.Previous, CancellationToken.None); else await _targets.SetTableDescriptionAsync(w.Key, w.Previous, CancellationToken.None); }
                catch { /* best effort: the original failure is the one reported */ }
            }
            throw;
        }
        plan.Existing = existing.Count > 0;
        await AuditAsync(companyId, connectionId, byId, "catalog.project-import",
            $"Imported project {m.Project}: {plan.Matched.Count} table(s) matched, {plan.Unmatched.Count} not matched, {plan.Stale.Count} no longer in the project", ct);
        return plan;
    }

    private async Task UndoTextAsync(ProjectImportItemDb e, Dictionary<string, TargetTable> tables, List<(bool Column, string Key, string Previous)> done, CancellationToken ct)
    {
        if (e.Kind is not ("description" or "column") || e.AppliedText == null || !tables.TryGetValue(e.TableKey, out var t)) return;
        var current = e.Kind == "column" ? t.Columns.FirstOrDefault(c => c.Key == e.ColumnKey)?.Description : t.Description;
        if (!string.Equals(current, e.AppliedText, StringComparison.Ordinal)) return; // a person changed it since: it stays
        if (e.Kind == "column") { await _targets.SetColumnDescriptionAsync(e.ColumnKey, "", ct); done.Add((true, e.ColumnKey, e.AppliedText)); }
        else { await _targets.SetTableDescriptionAsync(e.TableKey, "", ct); done.Add((false, e.TableKey, e.AppliedText)); }
    }

    /// <summary>Removes an import: its descriptions (when still the import's own text), tags, column docs, lineage and test badges. Human text stays.</summary>
    public async Task<bool> RemoveAsync(long companyId, long importId, long byId, CancellationToken ct)
    {
        var import = await _db.ProjectImports.FirstOrDefaultAsync(i => i.Id == importId && i.CompanyId == companyId, ct);
        if (import == null) return false;
        var items = await _db.ProjectImportItems.Where(i => i.ImportId == importId).ToListAsync(ct);
        var tables = (await _targets.LoadAsync(import.ConnectionId, ct)).ToDictionary(t => t.Key);
        var done = new List<(bool Column, string Key, string Previous)>();
        foreach (var e in items) await UndoTextAsync(e, tables, done, ct);
        _db.ProjectImportItems.RemoveRange(items);
        _db.ProjectImports.Remove(import);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(companyId, import.ConnectionId, byId, "catalog.project-import-remove", $"Removed the import of project {import.Name}: {items.Count} item(s)", ct);
        return true;
    }

    private async Task AuditAsync(long companyId, long connectionId, long byId, string action, string detail, CancellationToken ct)
    {
        if (_audit == null) return;
        try { await _audit.WriteAsync(companyId, "connection", connectionId.ToString(), byId, action, true, "catalog", detail: detail, collapse: false, ct: ct); }
        catch { /* the audit entry is best effort; the import itself is already stored */ }
    }
}
