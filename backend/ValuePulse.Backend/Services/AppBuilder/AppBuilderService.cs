using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ObjectExplorer;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.AppBuilder;

public sealed class AppTile
{
    public string Label { get; set; } = "";
    /// <summary>Counts the objects that match this condition (all objects when empty).</summary>
    public ExploreFilter? Filter { get; set; }
}

/// <summary>One block of an app. Only the fields of its own type are used. Property and action ids only, never values.</summary>
public sealed class AppBlock
{
    public string Id { get; set; } = "";
    /// <summary>table | detail | tiles | chart | action | text</summary>
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>table columns / detail fields (all the viewer can see when empty)</summary>
    public List<string> Properties { get; set; } = new();
    /// <summary>table: the properties offered as filter boxes</summary>
    public List<string> FilterProps { get; set; } = new();
    /// <summary>table, chart: conditions that are always applied</summary>
    public List<ExploreFilter> Filters { get; set; } = new();
    public List<AppTile> Tiles { get; set; } = new();
    /// <summary>chart: the property whose values are counted</summary>
    public string? Property { get; set; }
    public string? ActionId { get; set; }
    public string? Label { get; set; }
    public string? Text { get; set; }
}

public sealed class AppLayout
{
    public string Name { get; set; } = "";
    public string Entity { get; set; } = "";
    public List<AppBlock> Blocks { get; set; } = new();
}

public sealed class AppSaveRequest
{
    public string? Name { get; set; }
    public AppLayout Layout { get; set; } = new();
}

public sealed class AppShareRequest { public List<long> UserIds { get; set; } = new(); }
public sealed class AppDescribeRequest { public string Text { get; set; } = ""; public string? Entity { get; set; } }

/// <summary>What a block asks for (the viewer's own choices on top of the block's fixed ones).</summary>
public sealed class AppBlockRequest
{
    public bool Preview { get; set; }
    public long? ViewAs { get; set; }
    public string? Key { get; set; }
    public string? Search { get; set; }
    public List<ExploreFilter> Filters { get; set; } = new();
    public string? Sort { get; set; }
    public bool Desc { get; set; }
    public int Skip { get; set; }
    public int Limit { get; set; } = 25;
}

public sealed class AppActionRunRequest
{
    public bool Preview { get; set; }
    public List<string> Keys { get; set; } = new();
    public Dictionary<string, string?> Values { get; set; } = new();
    public string? Reason { get; set; }
}

public sealed record AppInfo(long Id, string Name, string EntityId, string EntityName, string Status, int? Version, bool Unpublished, string Route, bool Mine, bool CanEdit, DateTime UpdatedAt, List<AppPerson>? SharedWith);
public sealed record AppPerson(long UserId, string Name);
public sealed record AppVersionInfo(int Number, DateTime PublishedAt, string PublishedBy, bool Current, int Blocks);
public sealed record AppActionState(string BlockId, string Id, string Name, bool RequiresApproval, bool Enabled, string? Reason);
public sealed record AppProperty(string Name, string Kind);
public sealed record AppOptions(string EntityId, string EntityName, List<AppProperty> Properties, List<AppActionOption> Actions);
public sealed record AppActionOption(string Id, string Name, bool RequiresApproval);
public sealed record AppView(long Id, string Name, string Status, int? Version, string EntityId, string EntityName, AppLayout Layout, List<AppProperty> Properties, List<AppActionState> Actions,
    List<string> Notices, bool Preview, AppPerson? ViewAs, bool CanEdit);
public sealed record AppDraft(AppLayout Layout, string Method, List<string> Notes);
public sealed record AppTileValue(string Label, long? Value, string? Note);
public sealed record AppBlockData(string BlockId, string Type, ExploreResult? Table, ExploreObject? Detail, List<AppTileValue>? Tiles, ExploreFacet? Chart, List<string>? Notices);
/// <summary>
/// What the caller may do on the app's product, as the access evaluator answered for this request (asked again on every request, so
/// losing product read ends app access at once). <see cref="CanRead"/> is productOntologyRead, <see cref="CanEdit"/> productUpdate
/// (builders), <see cref="CanRun"/> productQuery (the permission running an action needs anywhere).
/// </summary>
public readonly record struct AppCaller(bool CanRead, bool CanEdit, bool CanRun)
{
    /// <summary>Used after a builder's own change (create, edit, publish) to return the app as they now see it.</summary>
    public static readonly AppCaller Builder = new(true, true, false);
}

public sealed record AppRunItem(string Id, string Action, string Object, string Status, string? RequestedBy, string ActorKind, DateTime RequestedAt, string? DecidedBy, DateTime? DecidedAt);

/// <summary>
/// Apps on a data product's ontology (A32). An app is a layout of blocks on one object type. Every block reads through the object
/// explorer's read path as the person looking at it, so masked and hidden values stay masked and hidden; actions run through the
/// ordinary action request (permission, approval, audit). The draft and the published copies are separate rows.
/// </summary>
public sealed class AppBuilderService
{
    public const int MaxBlocks = 20, MaxVersions = 10, MaxProps = 40;
    public static readonly string[] BlockTypes = { "table", "detail", "tiles", "chart", "action", "text" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly IObjectExplorerQueries _explorer;
    private readonly ObjectExplorerService _sets;
    private readonly OntologyActionService _actions;
    private readonly ArangoGraphService _arango;
    private readonly IServiceScopeFactory _scopes;
    private readonly AccessEventLog? _events;

    public AppBuilderService(AppDbContext db, ICurrentUserContext user, IObjectExplorerQueries explorer, ObjectExplorerService sets, OntologyActionService actions,
        ArangoGraphService arango, IServiceScopeFactory scopes, AccessEventLog? events = null)
    {
        _db = db; _user = user; _explorer = explorer; _sets = sets; _actions = actions; _arango = arango; _scopes = scopes; _events = events;
    }

    public static string Route(long productId, long appId) => $"/apps/{productId}/{appId}";
    public static string AppKey(long appId) => $"app-{appId}";

    // ------------------------------------------------------------------ list and read

    public async Task<List<AppInfo>> ListAsync(long productId, AppCaller who, CancellationToken ct)
    {
        var me = _user.UserId;
        var canEdit = who.CanEdit;
        // the same rule as opening one: a person sees only the apps they could open
        var apps = await VisibleApps(productId, who).OrderByDescending(a => a.UpdatedAt).Take(200).ToListAsync(ct);
        var types = (await _explorer.ExploreTypesAsync(productId.ToString())).ToDictionary(t => t.Id, t => t.Name);
        var versionIds = apps.Where(a => a.PublishedVersionId != null).Select(a => a.PublishedVersionId!.Value).ToList();
        var versions = await _db.AppVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        var mine = apps.Where(a => a.CreatedById == me || canEdit).Select(a => a.Id).ToList();
        var shares = await _db.AppShares.AsNoTracking().Where(s => mine.Contains(s.AppId)).ToListAsync(ct);
        var names = await _db.Users.AsNoTracking().Where(u => shares.Select(x => x.UserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var result = new List<AppInfo>();
        foreach (var a in apps)
        {
            // an app on an object type the viewer can't see is left out
            if (!types.TryGetValue(a.EntityId, out var entityName)) continue;
            versions.TryGetValue(a.PublishedVersionId ?? 0, out var v);
            result.Add(new AppInfo(a.Id, a.Name, a.EntityId, entityName, v == null ? "Draft" : "Published", v?.Number, v != null && v.LayoutJson != a.DraftJson,
                Route(productId, a.Id), a.CreatedById == me, canEdit, a.UpdatedAt,
                canEdit || a.CreatedById == me ? shares.Where(s => s.AppId == a.Id).Select(s => new AppPerson(s.UserId, names.GetValueOrDefault(s.UserId) ?? "")).ToList() : null));
        }
        return result;
    }

    public async Task<AppView> OpenAsync(long productId, long appId, bool preview, long? viewAs, AppCaller who, CancellationToken ct)
    {
        var (app, layout, version) = await AccessAsync(productId, appId, who, preview, ct);
        var canEdit = who.CanEdit;
        var target = await UseViewAsync(productId, viewAs, canEdit, ct);
        var pid = productId.ToString();
        var meta = await _explorer.ExploreMetaAsync(pid, app.EntityId);
        var notices = new List<string>();
        var clean = Clean(layout, meta, notices);
        var states = new List<AppActionState>();
        var runnable = who.CanRun && (target == null || await CanAsync(productId, target.Value.Id, target.Value.RoleId, "productQuery", ct));
        var available = await ActionsForAsync(productId, app.EntityId, meta, ct);
        foreach (var b in clean.Blocks.Where(b => b.Type == "action"))
        {
            var a = available.FirstOrDefault(x => x.Id == b.ActionId);
            // an action this viewer can't see is not named to them (its title could name a field they can't see)
            if (a == null) { b.Title = "Action"; b.Label = "Not available"; b.ActionId = null; }
            string? reason = a == null ? "This action isn't available to you." : !runnable ? (target == null ? "You don't have permission to run actions on this product." : $"{target.Value.Name} can't run actions on this product.") : null;
            states.Add(new AppActionState(b.Id, b.ActionId ?? "", a?.Name ?? b.Label ?? "Action", a?.RequiresApproval ?? false, reason == null, reason));
        }
        if (target != null)
            await AuditAsync(productId, "app.viewas", $"app \"{app.Name}\" previewed as user {target.Value.Id}; nothing was run", ct);
        return new AppView(app.Id, app.Name, version == null ? "Draft" : "Published", version?.Number, app.EntityId, meta.Name, clean,
            meta.Properties.Select(p => new AppProperty(p.Name, p.Kind)).ToList(), states, notices, preview, target == null ? null : new AppPerson(target.Value.Id, target.Value.Name), canEdit);
    }

    public async Task<AppView> DraftOfAsync(long productId, long appId, CancellationToken ct)
    {
        var app = await FindAsync(productId, appId, ct);
        var meta = await _explorer.ExploreMetaAsync(productId.ToString(), app.EntityId);
        var layout = Read(app.DraftJson);
        // the builder edits the layout as saved (a property they can't see stays out of the editor)
        return new AppView(app.Id, app.Name, app.PublishedVersionId == null ? "Draft" : "Published", null, app.EntityId, meta.Name, layout,
            meta.Properties.Select(p => new AppProperty(p.Name, p.Kind)).ToList(), new(), new(), false, null, true);
    }

    // ------------------------------------------------------------------ options, suggestions, describe

    public async Task<AppOptions> OptionsAsync(long productId, string entity, CancellationToken ct)
    {
        var pid = productId.ToString();
        var entityId = await _explorer.EntityIdAsync(pid, entity);
        var meta = await _explorer.ExploreMetaAsync(pid, entityId);
        var actions = await ActionsForAsync(productId, entityId, meta, ct);
        return new AppOptions(entityId, meta.Name, meta.Properties.Select(p => new AppProperty(p.Name, p.Kind)).ToList(),
            actions.Select(a => new AppActionOption(a.Id, a.Name, a.RequiresApproval)).ToList());
    }

    /// <summary>A starting layout for an object type: a table with filters, a detail panel, a count tile, a chart and a button for each action.</summary>
    public async Task<AppLayout> SuggestAsync(long productId, string entity, CancellationToken ct)
    {
        var opt = await OptionsAsync(productId, entity, ct);
        var props = opt.Properties.Select(p => p.Name).ToList();
        var layout = new AppLayout { Name = $"{opt.EntityName} queue", Entity = opt.EntityId };
        layout.Blocks.Add(new AppBlock { Id = "b1", Type = "tiles", Title = $"{opt.EntityName} at a glance", Tiles = new() { new AppTile { Label = $"All {opt.EntityName}" } } });
        layout.Blocks.Add(new AppBlock { Id = "b2", Type = "table", Title = opt.EntityName, Properties = props.Take(6).ToList(), FilterProps = props.Take(2).ToList() });
        layout.Blocks.Add(new AppBlock { Id = "b3", Type = "detail", Title = $"{opt.EntityName} detail", Properties = props.Take(12).ToList() });
        var firstText = opt.Properties.FirstOrDefault(p => p.Kind == "text" && props.IndexOf(p.Name) > 0) ?? opt.Properties.FirstOrDefault(p => p.Kind is "text" or "bool");
        if (firstText != null) layout.Blocks.Add(new AppBlock { Id = "b4", Type = "chart", Title = $"By {firstText.Name}", Property = firstText.Name });
        var n = 5;
        foreach (var a in opt.Actions.Take(3)) layout.Blocks.Add(new AppBlock { Id = $"b{n++}", Type = "action", Title = a.Name, ActionId = a.Id, Label = a.Name });
        return layout;
    }

    /// <summary>
    /// "Describe your app": proposes a layout from the words, using only the six block types and the properties and actions this person can
    /// see. It saves nothing; the person reviews the list and presses "Use this draft".
    /// </summary>
    public async Task<AppDraft> DescribeAsync(long productId, AppDescribeRequest req, CancellationToken ct)
    {
        var text = (req.Text ?? "").Trim();
        if (text.Length == 0) throw new ExploreException(400, "Describe what the app should do.");
        if (text.Length > 1000) throw new ExploreException(400, "Keep the description under 1,000 characters.");
        var pid = productId.ToString();
        var types = await _explorer.ExploreTypesAsync(pid);
        var lower = text.ToLowerInvariant();
        var chosen = (!string.IsNullOrWhiteSpace(req.Entity) ? types.FirstOrDefault(t => t.Id == req.Entity || t.ShortId == req.Entity) : null)
                     ?? types.Where(t => lower.Contains(t.Name.ToLowerInvariant())).OrderByDescending(t => t.Name.Length).FirstOrDefault()
                     ?? types.FirstOrDefault() ?? throw new ExploreException(404, "This product has no object types you can build on.");
        var opt = await OptionsAsync(productId, chosen.Id, ct);
        var notes = new List<string>();
        var layout = new AppLayout { Name = Truncate(char.ToUpper(text[0]) + text[1..], 60), Entity = opt.EntityId };
        var names = opt.Properties.Select(p => p.Name).ToList();
        var mentioned = names.Where(n => lower.Contains(n.ToLowerInvariant())).ToList();
        int i = 1;
        string Id() => $"b{i++}";
        bool Has(params string[] words) => words.Any(w => lower.Contains(w));
        if (Has("metric", "total", "count", "kpi", "number of", "how many", "tile"))
            layout.Blocks.Add(new AppBlock { Id = Id(), Type = "tiles", Title = $"{opt.EntityName} at a glance", Tiles = new() { new AppTile { Label = $"All {opt.EntityName}" } } });
        layout.Blocks.Add(new AppBlock { Id = Id(), Type = "table", Title = opt.EntityName, Properties = (mentioned.Count > 0 ? mentioned.Concat(names).Distinct() : names).Take(6).ToList(),
            FilterProps = (mentioned.Count > 0 ? mentioned : names).Take(2).ToList() });
        layout.Blocks.Add(new AppBlock { Id = Id(), Type = "detail", Title = $"{opt.EntityName} detail", Properties = names.Take(12).ToList() });
        if (Has("chart", "graph", "breakdown", "by "))
        {
            var p = mentioned.FirstOrDefault(n => opt.Properties.First(x => x.Name == n).Kind is "text" or "bool") ?? opt.Properties.FirstOrDefault(x => x.Kind is "text" or "bool")?.Name;
            if (p != null) layout.Blocks.Add(new AppBlock { Id = Id(), Type = "chart", Title = $"By {p}", Property = p });
            else notes.Add("No property to chart by, so no chart was proposed.");
        }
        var wantedActions = opt.Actions.Where(a => lower.Contains(a.Name.ToLowerInvariant())).ToList();
        if (wantedActions.Count == 0 && Has("button", "action", "approve", "assign", "update", "change", "close", "flag")) wantedActions = opt.Actions.Take(2).ToList();
        foreach (var a in wantedActions) layout.Blocks.Add(new AppBlock { Id = Id(), Type = "action", Title = a.Name, ActionId = a.Id, Label = a.Name });
        if (Has("note", "instruction", "help text", "explain"))
            layout.Blocks.Add(new AppBlock { Id = Id(), Type = "text", Title = "About this app", Text = "Describe how to use this app." });
        await ValidateAsync(productId, layout, ct);
        notes.Add("Drafted from your words with simple rules. Nothing is saved until you press Use this draft.");
        return new AppDraft(layout, "rules", notes);
    }

    // ------------------------------------------------------------------ create, edit, publish, restore

    public async Task<AppInfo> CreateAsync(long productId, AppSaveRequest req, CancellationToken ct)
    {
        var layout = req.Layout ?? new AppLayout();
        var name = CleanName(req.Name ?? layout.Name);
        layout.Name = name;
        var entityId = await _explorer.EntityIdAsync(productId.ToString(), layout.Entity);
        layout.Entity = entityId;
        await ValidateAsync(productId, layout, ct);
        var row = new AppDb { CompanyId = _user.CompanyId, ProductId = productId, EntityId = entityId, Name = name, DraftJson = Write(layout), CreatedById = _user.UserId };
        _db.Apps.Add(row);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(productId, "app.create", $"app \"{name}\" ({AppKey(row.Id)}) created", ct);
        return (await ListAsync(productId, AppCaller.Builder, ct)).First(a => a.Id == row.Id);
    }

    public async Task<AppInfo> UpdateAsync(long productId, long appId, AppSaveRequest req, CancellationToken ct)
    {
        var app = await FindAsync(productId, appId, ct);
        var layout = req.Layout ?? new AppLayout();
        var name = CleanName(req.Name ?? layout.Name);
        layout.Name = name;
        layout.Entity = app.EntityId; // the object type is fixed when the app is made
        await ValidateAsync(productId, layout, ct);
        app.Name = name; app.DraftJson = Write(layout); app.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (await ListAsync(productId, AppCaller.Builder, ct)).First(a => a.Id == app.Id);
    }

    public async Task DeleteAsync(long productId, long appId, CancellationToken ct)
    {
        var app = await FindAsync(productId, appId, ct);
        _db.Apps.Remove(app);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(productId, "app.delete", $"app \"{app.Name}\" ({AppKey(app.Id)}) deleted", ct);
    }

    public async Task<AppInfo> PublishAsync(long productId, long appId, CancellationToken ct)
    {
        var app = await FindAsync(productId, appId, ct);
        var layout = Read(app.DraftJson);
        if (layout.Blocks.Count == 0) throw new ExploreException(400, "Add at least one block before publishing.");
        var v = await AddVersionAsync(app, app.DraftJson, ct);
        await AuditAsync(productId, "app.publish", $"app \"{app.Name}\" ({AppKey(app.Id)}) published as version {v.Number}", ct);
        return (await ListAsync(productId, AppCaller.Builder, ct)).First(a => a.Id == app.Id);
    }

    public async Task<List<AppVersionInfo>> VersionsAsync(long productId, long appId, CancellationToken ct)
    {
        var app = await FindAsync(productId, appId, ct);
        var versions = await _db.AppVersions.AsNoTracking().Where(v => v.AppId == app.Id).OrderByDescending(v => v.Number).ToListAsync(ct);
        var names = await _db.Users.AsNoTracking().Where(u => versions.Select(v => v.PublishedById).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return versions.Select(v => new AppVersionInfo(v.Number, v.PublishedAt, names.GetValueOrDefault(v.PublishedById) ?? "", v.Id == app.PublishedVersionId, Read(v.LayoutJson).Blocks.Count)).ToList();
    }

    /// <summary>Makes an earlier published copy the published one again (as a new version, so the history only ever grows). The draft is left alone.</summary>
    public async Task<AppInfo> RestoreAsync(long productId, long appId, int number, CancellationToken ct)
    {
        var app = await FindAsync(productId, appId, ct);
        var old = await _db.AppVersions.AsNoTracking().FirstOrDefaultAsync(v => v.AppId == app.Id && v.Number == number, ct)
                  ?? throw new ExploreException(404, "This version wasn't found.");
        var v = await AddVersionAsync(app, old.LayoutJson, ct);
        await AuditAsync(productId, "app.restore", $"app \"{app.Name}\" ({AppKey(app.Id)}): version {number} published again as version {v.Number}", ct);
        return (await ListAsync(productId, AppCaller.Builder, ct)).First(a => a.Id == app.Id);
    }

    /// <summary>
    /// Adds the next version and makes it the published one, in one transaction. Two publishes at the same moment can pick the same
    /// number (one row per app and number): the loser tries again with the next number, and after a few tries gets a clean 409.
    /// </summary>
    private async Task<AppVersionDb> AddVersionAsync(AppDb app, string layoutJson, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return await AtomicAsync(() => AddVersionOnceAsync(app.Id, layoutJson, ct), ct); }
            catch (DbUpdateException ex) when (IsDuplicate(ex))
            {
                _db.ChangeTracker.Clear();
                if (attempt >= 3) throw new ExploreException(409, "Someone else published this app at the same time. Reload and try again.");
            }
        }
    }

    private async Task<AppVersionDb> AddVersionOnceAsync(long appId, string layoutJson, CancellationToken ct)
    {
        // loaded here, not passed in: the execution strategy may run this again after a transient error
        var app = await _db.Apps.FirstAsync(a => a.Id == appId, ct);
        var last = await _db.AppVersions.Where(v => v.AppId == app.Id).MaxAsync(v => (int?)v.Number, ct) ?? 0;
        var v = new AppVersionDb { AppId = app.Id, Number = last + 1, Name = app.Name, LayoutJson = layoutJson, PublishedById = _user.UserId };
        _db.AppVersions.Add(v);
        await _db.SaveChangesAsync(ct);
        app.PublishedVersionId = v.Id; app.UpdatedAt = DateTime.UtcNow;
        // only the last ten are kept
        var old = await _db.AppVersions.Where(x => x.AppId == app.Id && x.Number <= v.Number - MaxVersions).ToListAsync(ct);
        _db.AppVersions.RemoveRange(old);
        await _db.SaveChangesAsync(ct);
        return v;
    }

    /// <summary>Writes that need more than one save in one transaction, inside the app's retrying execution strategy.</summary>
    private async Task<T> AtomicAsync<T>(Func<Task<T>> write, CancellationToken ct)
    {
        if (!_db.Database.IsRelational()) return await write(); // the in-memory test database has no transactions
        return await _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            var result = await write();
            await tx.CommitAsync(ct);
            return result;
        });
    }

    /// <summary>A unique-index violation (Postgres 23505), such as two publishes taking the same version number.</summary>
    public static bool IsDuplicate(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is System.Data.Common.DbException db && db.SqlState == "23505") return true;
        return false;
    }

    // ------------------------------------------------------------------ sharing

    /// <summary>
    /// People this app could be shared with: only people in the caller's company who can read the product's ontology right now (the
    /// share list is a subset of product readers), not yet on the list. Needs builder rights on this app of this product.
    /// </summary>
    public async Task<List<AppPerson>> CandidatesAsync(long productId, long appId, AppCaller who, CancellationToken ct)
    {
        var app = await ManagedAppAsync(productId, appId, who, ct);
        var have = await _db.AppShares.AsNoTracking().Where(s => s.AppId == app.Id).Select(s => s.UserId).ToListAsync(ct);
        var people = await _db.Users.AsNoTracking().Where(u => u.CompanyId == _user.CompanyId && u.Id != _user.UserId && !have.Contains(u.Id)).OrderBy(u => u.Name).Take(1000)
            .Select(u => new { u.Id, u.Name, u.RoleId }).ToListAsync(ct);
        var result = new List<AppPerson>();
        foreach (var p in people)
        {
            if (result.Count >= 100) break;
            if (await CanAsync(productId, p.Id, p.RoleId, "productOntologyRead", ct)) result.Add(new AppPerson(p.Id, p.Name));
        }
        return result;
    }

    /// <summary>Shares the app; every recipient must be in the caller's company and able to read the product at share time, or nothing is shared.</summary>
    public async Task<List<AppPerson>> ShareAsync(long productId, long appId, AppShareRequest req, AppCaller who, CancellationToken ct)
    {
        var app = await ManagedAppAsync(productId, appId, who, ct);
        var ids = (req.UserIds ?? new()).Distinct().Where(i => i != _user.UserId).ToList();
        if (ids.Count == 0) throw new ExploreException(400, "Choose who to share the app with.");
        var people = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.CompanyId == _user.CompanyId).Select(u => new { u.Id, u.Name, u.RoleId }).ToListAsync(ct);
        if (people.Count != ids.Count) throw new ExploreException(400, "Someone on the list isn't in your organization.");
        foreach (var p in people)
            if (!await CanAsync(productId, p.Id, p.RoleId, "productOntologyRead", ct))
                throw new ExploreException(400, $"{p.Name} can't read this product, so the app can't be shared with them.");
        var have = await _db.AppShares.Where(x => x.AppId == app.Id).Select(x => x.UserId).ToListAsync(ct);
        foreach (var p in people.Where(p => !have.Contains(p.Id)))
            _db.AppShares.Add(new AppShareDb { AppId = app.Id, UserId = p.Id, SharedById = _user.UserId });
        await _db.SaveChangesAsync(ct);
        await AuditAsync(productId, "app.share", $"app \"{app.Name}\" ({AppKey(app.Id)}) shared with {string.Join(", ", ids)}", ct);
        return await ShareListAsync(app.Id, ct);
    }

    public async Task UnshareAsync(long productId, long appId, long userId, AppCaller who, CancellationToken ct)
    {
        var app = await ManagedAppAsync(productId, appId, who, ct);
        _db.AppShares.RemoveRange(await _db.AppShares.Where(x => x.AppId == app.Id && x.UserId == userId).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
        await AuditAsync(productId, "app.unshare", $"app \"{app.Name}\" ({AppKey(app.Id)}) no longer shared with {userId}", ct);
    }

    /// <summary>Who this app is shared with; needs builder rights on this app of this product.</summary>
    public async Task<List<AppPerson>> SharesAsync(long productId, long appId, AppCaller who, CancellationToken ct)
    {
        var app = await ManagedAppAsync(productId, appId, who, ct);
        return await ShareListAsync(app.Id, ct);
    }

    private async Task<List<AppPerson>> ShareListAsync(long appId, CancellationToken ct)
    {
        var all = await _db.AppShares.AsNoTracking().Where(x => x.AppId == appId).Select(x => x.UserId).ToListAsync(ct);
        var names = await _db.Users.AsNoTracking().Where(u => all.Contains(u.Id) && u.CompanyId == _user.CompanyId).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return all.Select(i => new AppPerson(i, names.GetValueOrDefault(i) ?? "")).ToList();
    }

    // ------------------------------------------------------------------ block reads (always as the viewer)

    public async Task<AppBlockData> BlockAsync(long productId, long appId, string blockId, AppBlockRequest req, AppCaller who, CancellationToken ct)
    {
        var (app, layout, _) = await AccessAsync(productId, appId, who, req.Preview, ct);
        await UseViewAsync(productId, req.ViewAs, who.CanEdit, ct);
        var b = layout.Blocks.FirstOrDefault(x => x.Id == blockId) ?? throw new ExploreException(404, "This block wasn't found.");
        var pid = productId.ToString();
        var meta = await _explorer.ExploreMetaAsync(pid, app.EntityId);
        var visible = meta.Properties.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var notices = new List<string>();
        var limit = Math.Clamp(req.Limit, 1, 100);
        ExploreQuery Query(IEnumerable<ExploreFilter> fixedFilters) => new()
        {
            // a layout condition on a field this viewer can't see is dropped (and counted), never applied
            Filters = fixedFilters.Where(f => visible.Contains(f.Property)).Concat(req.Filters ?? new()).ToList(), Search = req.Search,
            Sort = req.Sort, Desc = req.Desc, Skip = Math.Max(0, req.Skip), Limit = limit, Lenient = true,
        };
        switch (b.Type)
        {
            case "table":
            {
                var droppedFixed = b.Filters.Count(f => !visible.Contains(f.Property));
                if (droppedFixed > 0) notices.Add("A condition of this table uses a field you can't see and was left out.");
                var r = await _explorer.ExploreAsync(pid, app.EntityId, Query(b.Filters));
                var want = b.Properties.Count == 0 ? r.Columns : r.Columns.Where(c => b.Properties.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
                var idx = want.Select(c => r.Columns.IndexOf(c)).ToList();
                var rows = r.Rows.Select(x => new ExploreRow(x.Id, x.Name, idx.Select(i => x.Values[i]).ToList())).ToList();
                if (!string.IsNullOrEmpty(r.Notice)) notices.Add(r.Notice);
                return new AppBlockData(b.Id, b.Type, new ExploreResult(r.Total, r.Skip, r.Limit, want, rows, r.Dropped, r.Notice), null, null, null, notices);
            }
            case "detail":
            {
                if (string.IsNullOrWhiteSpace(req.Key)) return new AppBlockData(b.Id, b.Type, null, null, null, null, notices);
                var o = await _explorer.ObjectAsync(pid, app.EntityId, req.Key);
                var props = b.Properties.Count == 0 ? o.Properties : o.Properties.Where(p => b.Properties.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).ToList();
                return new AppBlockData(b.Id, b.Type, null, o with { Properties = props }, null, null, notices);
            }
            case "tiles":
            {
                var values = new List<AppTileValue>();
                foreach (var t in b.Tiles)
                {
                    if (t.Filter != null && !visible.Contains(t.Filter.Property)) { values.Add(new AppTileValue(t.Label, null, "Uses a field you can't see.")); continue; }
                    var q = Query(t.Filter == null ? new List<ExploreFilter>() : new() { t.Filter });
                    q.Filters = q.Filters.Take(t.Filter == null ? 0 : 1).ToList(); q.Skip = 0; q.Limit = 1; q.Search = null; q.Sort = null;
                    var r = await _explorer.ExploreAsync(pid, app.EntityId, q);
                    values.Add(new AppTileValue(t.Label, r.Total, null));
                }
                return new AppBlockData(b.Id, b.Type, null, null, values, null, notices);

            }
            case "chart":
            {
                if (string.IsNullOrWhiteSpace(b.Property) || !visible.Contains(b.Property))
                    throw new ExploreException(400, "This chart uses a field you can't see.");
                var q = Query(b.Filters); q.Skip = 0;
                var f = await _explorer.FacetAsync(pid, app.EntityId, b.Property, q);
                return new AppBlockData(b.Id, b.Type, null, null, null, f, notices);
            }
            default:
                return new AppBlockData(b.Id, b.Type, null, null, null, null, notices);
        }
    }

    // ------------------------------------------------------------------ run an action from the app

    public async Task<BulkRunResult> RunAsync(long productId, long appId, string blockId, AppActionRunRequest req, AppCaller who, CancellationToken ct)
    {
        // only a published app runs anything: a preview never does
        if (req.Preview) throw new ExploreException(400, "A preview doesn't run actions.");
        // app access first (read + shared, or builder), then the action's own permission: the same as running it anywhere else
        var (app, layout, _) = await AccessAsync(productId, appId, who, false, ct);
        if (!who.CanRun) throw new ExploreException(403, "You don't have permission to run actions on this product.");
        var b = layout.Blocks.FirstOrDefault(x => x.Id == blockId && x.Type == "action") ?? throw new ExploreException(404, "This button wasn't found.");
        // an action this viewer may not see (it touches a field they can't see) is refused outright, the same as its button being disabled
        var meta = await _explorer.ExploreMetaAsync(productId.ToString(), app.EntityId);
        if (!(await ActionsForAsync(productId, app.EntityId, meta, ct)).Any(a => a.Id == b.ActionId))
            throw new ExploreException(403, "You can't run this action.");
        var keys = (req.Keys ?? new()).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToList();
        if (keys.Count is 0 or > 25) throw new ExploreException(400, "Choose between 1 and 25 objects.");
        // the explorer's own run: visibility of the action's columns, one ordinary request per object (approval, audit and history unchanged)
        return await _sets.RunAsync(productId, app.EntityId, new BulkRunRequest { ActionId = b.ActionId ?? "", Keys = keys, Values = req.Values ?? new(), Reason = req.Reason }, ct, AppKey(app.Id), app.Name);
    }

    public async Task<List<AppRunItem>> HistoryAsync(long productId, long appId, AppCaller who, CancellationToken ct)
    {
        var (app, _, _) = await AccessAsync(productId, appId, who, false, ct); // same access as opening it
        var runs = await _actions.RunsFromAppAsync(productId, AppKey(app.Id), ct);
        // a person sees every run from the app (who, status, approver), never cell values
        return runs.Select(r => new AppRunItem(r.Key, r.ActionName, r.KeyValue, r.Status, r.RequestedBy, r.ActorKind ?? "person", r.RequestedAt, r.DecidedBy, r.DecidedAt)).ToList();
    }

    // ------------------------------------------------------------------ helpers

    private async Task<AppDb> FindAsync(long productId, long appId, CancellationToken ct)
    {
        var app = await _db.Apps.FirstOrDefaultAsync(a => a.Id == appId && a.ProductId == productId && a.CompanyId == _user.CompanyId, ct);
        if (app == null) throw new ExploreException(404, "This app wasn't found.");
        return app;
    }

    /// <summary>
    /// An app the caller may manage (sharing): builder rights on the product (product read AND product edit; by the spec every builder of
    /// the product manages all its apps) and the app scoped to this product and the caller's company. No builder rights is 403; an app
    /// of another product or company is 404, the same as no such app.
    /// </summary>
    private async Task<AppDb> ManagedAppAsync(long productId, long appId, AppCaller who, CancellationToken ct)
    {
        if (!who.CanRead || !who.CanEdit) throw new ExploreException(403, "You don't have permission to do this.");
        return await FindAsync(productId, appId, ct);
    }

    /// <summary>
    /// The one rule for who may see an app (list, open, block data, run, history): it needs read access to the product's ontology, and
    /// then a builder (product edit) sees every app of the product; anyone else only a published app they made or that was shared with
    /// them. Fails closed: no read, no apps.
    /// </summary>
    private IQueryable<AppDb> VisibleApps(long productId, AppCaller who)
    {
        var me = _user.UserId;
        var apps = _db.Apps.AsNoTracking().Where(a => a.CompanyId == _user.CompanyId && a.ProductId == productId);
        if (!who.CanRead) return apps.Where(a => false);
        if (who.CanEdit) return apps;
        var shared = _db.AppShares.AsNoTracking().Where(s => s.UserId == me).Select(s => s.AppId);
        return apps.Where(a => a.PublishedVersionId != null && (a.CreatedById == me || shared.Contains(a.Id)));
    }

    /// <summary>
    /// Access to one app and the layout this person opens: the draft in a preview (builders only), else the published copy. No product
    /// read is 403 (as the controller's own check); an app this person can't see is 404, the same answer as "not published" or "no such
    /// app", so nothing hints that it exists.
    /// </summary>
    public async Task<(AppDb App, AppLayout Layout, AppVersionDb? Version)> AccessAsync(long productId, long appId, AppCaller who, bool preview, CancellationToken ct)
    {
        if (!who.CanRead) throw new ExploreException(403, "You don't have permission to do this.");
        if (preview && !who.CanEdit) throw new ExploreException(403, "You don't have permission to preview this app.");
        var app = await VisibleApps(productId, who).FirstOrDefaultAsync(a => a.Id == appId, ct) ?? throw new ExploreException(404, "This app wasn't found.");
        var version = app.PublishedVersionId == null ? null : await _db.AppVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == app.PublishedVersionId, ct);
        if (preview) return (app, Read(app.DraftJson), version);
        if (version == null) throw new ExploreException(404, "This app wasn't found.");
        return (app, Read(version.LayoutJson), version);
    }

    private async Task<(long Id, long RoleId, string Name)?> UseViewAsync(long productId, long? viewAs, bool canEdit, CancellationToken ct)
    {
        _explorer.ViewAs(null);
        if (viewAs == null || viewAs == _user.UserId) return null;
        if (!canEdit) throw new ExploreException(403, "Only the people who build apps can view them as someone else.");
        var p = await _db.Users.AsNoTracking().Where(u => u.Id == viewAs && u.CompanyId == _user.CompanyId).Select(u => new { u.Id, u.RoleId, u.Name }).FirstOrDefaultAsync(ct)
                ?? throw new ExploreException(400, "That person isn't in your organization.");
        if (!await CanAsync(productId, p.Id, p.RoleId, "productOntologyRead", ct))
            throw new ExploreException(400, $"{p.Name} can't read this product, so there is nothing to view as them.");
        _explorer.ViewAs(p.Id);
        return (p.Id, p.RoleId, p.Name);
    }

    private async Task<bool> CanAsync(long productId, long userId, long roleId, string permission, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IExplorerReadCheck>().CanAsync(productId, userId, roleId, permission, ct);
    }

    /// <summary>The product's enabled actions on this object type that this viewer may see (same rule as the object page).</summary>
    private async Task<List<OntologyAction>> ActionsForAsync(long productId, string entityId, ExploreMeta meta, CancellationToken ct)
    {
        var pid = productId.ToString();
        var all = (await _arango.GetOntologyByProductIdAsync(pid))?.Content?.Actions ?? new();
        var result = new List<OntologyAction>();
        foreach (var a in all.Where(a => a.Enabled && a.EntityId == entityId))
            if (await _explorer.ActionVisibleAsync(pid, entityId, a.KeyColumn, a.Fields.Select(f => f.Column).ToList()))
                result.Add(a);
        return result;
    }

    /// <summary>Checks a layout as the person saving it: known block types, properties and actions they can see, sizes.</summary>
    public async Task ValidateAsync(long productId, AppLayout layout, CancellationToken ct)
    {
        if (layout.Blocks.Count > MaxBlocks) throw new ExploreException(400, $"An app can have up to {MaxBlocks} blocks.");
        var pid = productId.ToString();
        var meta = await _explorer.ExploreMetaAsync(pid, layout.Entity);
        var props = meta.Properties.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var actions = await ActionsForAsync(productId, meta.Id, meta, ct);
        var ids = new HashSet<string>();
        void NeedProps(IEnumerable<string> names, string where)
        {
            var list = names.ToList();
            if (list.Count > MaxProps) throw new ExploreException(400, $"{where}: too many fields.");
            foreach (var n in list) if (!props.Contains(n)) throw new ExploreException(400, $"“{n}” isn't a field you can use here.");
        }
        foreach (var b in layout.Blocks)
        {
            if (!BlockTypes.Contains(b.Type)) throw new ExploreException(400, $"“{b.Type}” isn't a block type.");
            if (string.IsNullOrWhiteSpace(b.Id) || b.Id.Length > 40 || !b.Id.All(c => char.IsLetterOrDigit(c) || c is '-' or '_') || !ids.Add(b.Id))
                throw new ExploreException(400, "Every block needs its own short id.");
            b.Title = (b.Title ?? "").Trim();
            if (b.Title.Length > 200) throw new ExploreException(400, "A block title is too long.");
            b.Properties ??= new(); b.FilterProps ??= new(); b.Filters ??= new(); b.Tiles ??= new();
            NeedProps(b.Properties, b.Title); NeedProps(b.FilterProps, b.Title);
            foreach (var f in b.Filters) NeedProps(new[] { f.Property }, b.Title);
            if (b.Tiles.Count > 6) throw new ExploreException(400, "A tiles block has up to 6 tiles.");
            foreach (var t in b.Tiles) { t.Label = (t.Label ?? "").Trim(); if (t.Label.Length > 100) throw new ExploreException(400, "A tile label is too long."); if (t.Filter != null) NeedProps(new[] { t.Filter.Property }, b.Title); }
            if (b.Type == "chart" && (string.IsNullOrWhiteSpace(b.Property) || !props.Contains(b.Property))) throw new ExploreException(400, "Choose a field to chart.");
            if (b.Type == "action")
            {
                // only an existing action of this object type that this person may see: a new action can't be made here
                if (!actions.Any(a => a.Id == b.ActionId)) throw new ExploreException(400, "Choose one of the product's existing actions.");
                b.Label = Truncate((b.Label ?? "").Trim(), 80);
            }
            if (b.Type == "text") { b.Text = (b.Text ?? "").Trim(); if (b.Text.Length > 2000) throw new ExploreException(400, "The text is too long."); }
            else b.Text = null;
            if (b.Type != "chart") b.Property = null;
            if (b.Type != "action") b.ActionId = null;
        }
    }

    /// <summary>The layout for this viewer: fields they can't see are dropped (a notice counts them, never names them).</summary>
    public static AppLayout Clean(AppLayout layout, ExploreMeta meta, List<string> notices)
    {
        var visible = meta.Properties.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dropped = 0;
        var blocks = new List<AppBlock>();
        foreach (var b0 in layout.Blocks)
        {
            var b = Clone(b0);
            var before = b.Properties.Count + b.FilterProps.Count + b.Filters.Count;
            b.Properties = b.Properties.Where(visible.Contains).ToList();
            b.FilterProps = b.FilterProps.Where(visible.Contains).ToList();
            b.Filters = b.Filters.Where(f => visible.Contains(f.Property)).ToList();
            dropped += before - (b.Properties.Count + b.FilterProps.Count + b.Filters.Count);
            var tilesBefore = b.Tiles.Count;
            b.Tiles = b.Tiles.Where(t => t.Filter == null || visible.Contains(t.Filter.Property)).ToList();
            dropped += tilesBefore - b.Tiles.Count;
            if (b.Type == "chart" && !string.IsNullOrWhiteSpace(b.Property) && !visible.Contains(b.Property)) { dropped++; continue; }
            blocks.Add(b);
        }
        if (dropped > 0) notices.Add(dropped == 1 ? "1 field in this app is not visible to you and was left out." : $"{dropped} fields in this app are not visible to you and were left out.");
        return new AppLayout { Name = layout.Name, Entity = layout.Entity, Blocks = blocks };
    }

    private static AppBlock Clone(AppBlock b) => JsonSerializer.Deserialize<AppBlock>(JsonSerializer.Serialize(b, Json), Json)!;
    private static AppLayout Read(string json) => JsonSerializer.Deserialize<AppLayout>(json, Json) ?? new AppLayout();
    private static string Write(AppLayout l) => JsonSerializer.Serialize(l, Json);
    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];

    private static string CleanName(string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) throw new ExploreException(400, "Give the app a name.");
        if (n.Length > 200) throw new ExploreException(400, "The name is too long.");
        return n;
    }

    private async Task AuditAsync(long productId, string action, string detail, CancellationToken ct)
    {
        if (_events == null) return;
        try { await _events.WriteAsync(_user.CompanyId, "product", productId.ToString(), _user.UserId, action, true, null, null, detail, false, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* auditing never changes the app */ }
    }
}
