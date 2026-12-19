using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.BoardDelivery;

/// <summary>
/// A data alert on a dashboard KPI (Tableau "data-driven alert" / Power BI "alert on a card"): on a schedule the KPI's
/// saved query runs again (no AI), its number is compared with a threshold, and the people to tell get an email when
/// the condition becomes true.
/// </summary>
public sealed class BoardAlertDoc : ArangoVertex
{
    [JsonPropertyName("boardId")] public string BoardId { get; set; } = "";
    [JsonPropertyName("boardName")] public string? BoardName { get; set; }
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("widgetId")] public string WidgetId { get; set; } = "";
    [JsonPropertyName("widgetName")] public string? WidgetName { get; set; }
    /// <summary>How the KPI shows its number (percent, percent100, currency…), so the alert reads the same.</summary>
    [JsonPropertyName("format")] public string? Format { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    /// <summary>&gt; &gt;= &lt; &lt;= = !=, against the number as stored (a percent KPI is 0-1 unless its format is percent100).</summary>
    [JsonPropertyName("op")] public string Op { get; set; } = "<";
    [JsonPropertyName("threshold")] public double Threshold { get; set; }
    [JsonPropertyName("everyMinutes")] public int EveryMinutes { get; set; } = 60;
    /// <summary>change: tell once when it becomes true (and again after it cleared); always: on every check while true.</summary>
    [JsonPropertyName("mode")] public string Mode { get; set; } = "change";
    /// <summary>User ids to email (the creator when empty). Only people who can open the dashboard are emailed.</summary>
    [JsonPropertyName("notify")] public List<long> Notify { get; set; } = new();
    /// <summary>Groups to email ("team:&lt;key&gt;" incl. its sub-teams, "role:&lt;id&gt;"), expanded to their members at send time.</summary>
    [JsonPropertyName("notifyGroups")] public List<string> NotifyGroups { get; set; } = new();
    /// <summary>The creator's saved view whose filters the check uses (none: the board's default state).</summary>
    [JsonPropertyName("viewId")] public string? ViewId { get; set; }
    [JsonPropertyName("createdById")] public long CreatedById { get; set; }
    [JsonPropertyName("createdBy")] public string? CreatedBy { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("lastRunAt")] public DateTime? LastRunAt { get; set; }
    [JsonPropertyName("lastValue")] public double? LastValue { get; set; }
    [JsonPropertyName("lastFiredAt")] public DateTime? LastFiredAt { get; set; }
    /// <summary>ok | firing | error</summary>
    [JsonPropertyName("state")] public string? State { get; set; }
    [JsonPropertyName("lastError")] public string? LastError { get; set; }
}

/// <summary>
/// A dashboard emailed on a schedule (Tableau / Power BI subscriptions): fresh numbers for every KPI, each page's
/// takeaways and chart findings, and a link to open it. Sent as the person who set it up, only to people who can open
/// the dashboard.
/// </summary>
public sealed class BoardSubscriptionDoc : ArangoVertex
{
    [JsonPropertyName("boardId")] public string BoardId { get; set; } = "";
    [JsonPropertyName("boardName")] public string? BoardName { get; set; }
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    /// <summary>daily | weekdays | weekly | monthly</summary>
    [JsonPropertyName("frequency")] public string Frequency { get; set; } = "weekly";
    /// <summary>Hour of the day (0-23) in <see cref="TimeZone"/>.</summary>
    [JsonPropertyName("hour")] public int Hour { get; set; } = 8;
    /// <summary>weekly: 0 = Sunday … 6 = Saturday</summary>
    [JsonPropertyName("weekday")] public int Weekday { get; set; } = 1;
    /// <summary>monthly: 1-28</summary>
    [JsonPropertyName("day")] public int Day { get; set; } = 1;
    /// <summary>IANA time zone of the person who set it up (e.g. America/New_York).</summary>
    [JsonPropertyName("timeZone")] public string TimeZone { get; set; } = "UTC";
    /// <summary>
    /// The shared schedule model (several schedules, each with its own paused flag). When set it replaces
    /// frequency/hour/weekday/day above, which older subscriptions still use.
    /// </summary>
    [JsonPropertyName("schedules")] public List<Schedule>? Schedules { get; set; }
    [JsonPropertyName("recipients")] public List<long> Recipients { get; set; } = new();
    /// <summary>Groups to email ("team:&lt;key&gt;" incl. its sub-teams, "role:&lt;id&gt;"), expanded to their members at send time.</summary>
    [JsonPropertyName("recipientGroups")] public List<string> RecipientGroups { get; set; } = new();
    [JsonPropertyName("message")] public string? Message { get; set; }
    /// <summary>The dashboard deck attached to the email: pdf (needs the renderer; else the .pptx is sent) | pptx | none</summary>
    [JsonPropertyName("attach")] public string Attach { get; set; } = "pdf";
    /// <summary>The creator's saved view whose filters the deck uses (none: the board's default state).</summary>
    [JsonPropertyName("viewId")] public string? ViewId { get; set; }
    [JsonPropertyName("createdById")] public long CreatedById { get; set; }
    [JsonPropertyName("createdBy")] public string? CreatedBy { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("nextAt")] public DateTime? NextAt { get; set; }
    [JsonPropertyName("lastSentAt")] public DateTime? LastSentAt { get; set; }
    [JsonPropertyName("lastError")] public string? LastError { get; set; }
}

/// <summary>One check of an alert or one send of a subscription (the history people see under each).</summary>
public sealed class BoardDeliveryRunDoc : ArangoVertex
{
    [JsonPropertyName("boardId")] public string BoardId { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    /// <summary>alert | subscription</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "alert";
    [JsonPropertyName("itemId")] public string ItemId { get; set; } = "";
    [JsonPropertyName("at")] public DateTime At { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("trigger")] public string Trigger { get; set; } = "schedule";
    [JsonPropertyName("value")] public double? Value { get; set; }
    [JsonPropertyName("met")] public bool Met { get; set; }
    [JsonPropertyName("fired")] public bool Fired { get; set; }
    [JsonPropertyName("sent")] public List<string> Sent { get; set; } = new();
    /// <summary>People skipped because they can't open the dashboard.</summary>
    [JsonPropertyName("skipped")] public List<string> Skipped { get; set; } = new();
    /// <summary>What was attached: "PDF · 14 slides", "PowerPoint · 14 slides (no PDF renderer)"</summary>
    [JsonPropertyName("attached")] public string? Attached { get; set; }
    [JsonPropertyName("durationMs")] public long DurationMs { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

public sealed class BoardAlertInput
{
    [JsonPropertyName("widgetId")] public string? WidgetId { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("op")] public string? Op { get; set; }
    [JsonPropertyName("threshold")] public double Threshold { get; set; }
    [JsonPropertyName("everyMinutes")] public int EveryMinutes { get; set; } = 60;
    [JsonPropertyName("mode")] public string? Mode { get; set; }
    [JsonPropertyName("notify")] public List<long>? Notify { get; set; }
    [JsonPropertyName("notifyGroups")] public List<string>? NotifyGroups { get; set; }
    [JsonPropertyName("viewId")] public string? ViewId { get; set; }
}

public sealed class BoardSubscriptionInput
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("frequency")] public string? Frequency { get; set; }
    [JsonPropertyName("hour")] public int Hour { get; set; } = 8;
    [JsonPropertyName("weekday")] public int Weekday { get; set; } = 1;
    [JsonPropertyName("day")] public int Day { get; set; } = 1;
    [JsonPropertyName("timeZone")] public string? TimeZone { get; set; }
    [JsonPropertyName("schedules")] public List<Schedule>? Schedules { get; set; }
    [JsonPropertyName("recipients")] public List<long>? Recipients { get; set; }
    [JsonPropertyName("recipientGroups")] public List<string>? RecipientGroups { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("attach")] public string? Attach { get; set; }
    [JsonPropertyName("viewId")] public string? ViewId { get; set; }
}

public sealed class DeliveryException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed partial class BoardDeliveryService
{
    public const string AlertCollection = "BoardAlert";
    public const string SubscriptionCollection = "BoardSubscription";
    public const string RunCollection = "BoardDeliveryRun";
    private static readonly HashSet<string> Ops = new() { ">", ">=", "<", "<=", "=", "!=" };
    private static readonly int[] Intervals = { 15, 30, 60, 180, 360, 720, 1440 };
    private static readonly HashSet<string> Frequencies = new() { "daily", "weekdays", "weekly", "monthly" };
    private static bool _ready;

    private readonly ArangoGraphService _arango;
    private readonly AppDbContext _db;
    private readonly BoardFilteringService _boards;
    private readonly ICurrentUserContext _user;
    private readonly IResourceAccessEvaluator _access;
    private readonly CollabMailService _mail;
    private readonly IServiceScopeFactory _scopes;
    private readonly IHttpContextAccessor _http;
    private readonly IConfiguration _cfg;
    private readonly ILogger<BoardDeliveryService> _log;
    private readonly AccessTeamService _teams;
    private readonly UserPermissionExtrasService _extras;
    private readonly DeckRenderer _renderer;
    public const int MaxGroupMembers = 500;

    public BoardDeliveryService(ArangoGraphService arango, AppDbContext db, BoardFilteringService boards, ICurrentUserContext user,
        IResourceAccessEvaluator access, CollabMailService mail, IServiceScopeFactory scopes, IHttpContextAccessor http,
        IConfiguration cfg, ILogger<BoardDeliveryService> log, AccessTeamService teams, UserPermissionExtrasService extras, DeckRenderer renderer)
    {
        _renderer = renderer;
        _arango = arango; _db = db; _boards = boards; _user = user; _access = access; _mail = mail; _scopes = scopes; _http = http; _cfg = cfg; _log = log;
        _teams = teams; _extras = extras;
    }

    // ---------------------------------------------------------------- groups

    /// <summary>The company's teams and roles a person can pick as recipients, with how many people each reaches now.</summary>
    public async Task<object> GroupsAsync(CancellationToken ct)
    {
        var co = _user.CompanyId;
        var active = await _db.Users.AsNoTracking().Where(u => u.CompanyId == co && u.Kind != "service" && u.Status != "inactive").Select(u => new { u.Id, u.RoleId }).ToListAsync(ct);
        var teams = await _teams.ListAsync(co);
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == co && r.Status != "inactive").Select(r => new { r.Id, r.Name }).ToListAsync(ct);
        var teamList = new List<object>();
        foreach (var t in teams.OrderBy(t => t.Everyone ? 0 : 1).ThenBy(t => t.Name))
            teamList.Add(new { id = $"team:{t.Key}", name = t.Name, kind = "team", everyone = t.Everyone, members = (await ExpandAsync(co, new() { $"team:{t.Key}" }, teams)).Count });
        var roleList = new List<object>();
        foreach (var r in roles.OrderBy(r => r.Name))
            roleList.Add(new { id = $"role:{r.Id}", name = r.Name, kind = "role", members = (await ExpandAsync(co, new() { $"role:{r.Id}" }, teams)).Count });
        return new { teams = teamList, roles = roleList, people = active.Count };
    }

    /// <summary>
    /// The people in these groups right now (active members of the company): a team with its sub-teams (the Everyone team
    /// is the whole company), a role as someone's main or additional role.
    /// </summary>
    private async Task<List<long>> ExpandAsync(long companyId, List<string> groups, List<AccessTeamDoc>? teams = null)
    {
        var ids = new HashSet<long>();
        if (groups.Count == 0) return new();
        var active = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && u.Kind != "service" && u.Status != "inactive").Select(u => new { u.Id, u.RoleId }).ToListAsync();
        teams ??= groups.Any(g => g.StartsWith("team:")) ? await _teams.ListAsync(companyId) : new();
        foreach (var g in groups)
        {
            if (g.StartsWith("team:"))
            {
                var t = teams.FirstOrDefault(x => x.Key == g[5..]);
                if (t == null) continue;
                if (t.Everyone) { foreach (var u in active) ids.Add(u.Id); continue; }
                foreach (var team in new[] { t }.Concat(AccessTeamService.Descendants(t.Key, teams)))
                    foreach (var mbr in team.Members) ids.Add(mbr.UserId);
            }
            else if (g.StartsWith("role:") && long.TryParse(g[5..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var roleId))
            {
                foreach (var u in active.Where(u => u.RoleId == roleId)) ids.Add(u.Id);
                foreach (var u in await _extras.HoldersOfRoleAsync(companyId, roleId)) ids.Add(u);
            }
        }
        var live = active.Select(u => u.Id).ToHashSet();
        return ids.Where(live.Contains).ToList();
    }

    /// <summary>Chosen groups must be the company's own (and not too large to email).</summary>
    private async Task<List<string>> CheckGroupsAsync(List<string>? groups)
    {
        var list = (groups ?? new()).Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).Distinct().Take(20).ToList();
        if (list.Count == 0) return list;
        var co = _user.CompanyId;
        var teams = await _teams.ListAsync(co);
        foreach (var g in list)
        {
            var known = g.StartsWith("team:") ? teams.Any(t => t.Key == g[5..])
                : g.StartsWith("role:") && long.TryParse(g[5..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rid) && await _db.Roles.AnyAsync(r => r.Id == rid && r.CompanyId == co);
            if (!known) throw new DeliveryException(400, "A chosen group isn't in your organization.");
        }
        if ((await ExpandAsync(co, list, teams)).Count > MaxGroupMembers)
            throw new DeliveryException(400, $"The chosen groups reach more than {MaxGroupMembers} people; pick smaller groups.");
        return list;
    }

    // ---------------------------------------------------------------- read / write

    /// <summary>The board's alerts and subscriptions with their recent history. Everyone who can open the board sees them.</summary>
    public async Task<object> ListAsync(string boardId, CancellationToken ct)
    {
        await EnsureAsync();
        var b = Key(boardId);
        var vars = new Dictionary<string, object> { { "b", b }, { "co", _user.CompanyId } };
        var alerts = await _arango.QueryAsync<BoardAlertDoc>("FOR a IN @@c FILTER a.boardId == @b AND a.companyId == @co SORT a.widgetName RETURN a",
            new Dictionary<string, object>(vars) { { "@c", AlertCollection } });
        var subs = await _arango.QueryAsync<BoardSubscriptionDoc>("FOR s IN @@c FILTER s.boardId == @b AND s.companyId == @co SORT s.updatedAt DESC RETURN s",
            new Dictionary<string, object>(vars) { { "@c", SubscriptionCollection } });
        var runs = await _arango.QueryAsync<BoardDeliveryRunDoc>("FOR r IN @@c FILTER r.boardId == @b AND r.companyId == @co SORT r.at DESC LIMIT 60 RETURN r",
            new Dictionary<string, object>(vars) { { "@c", RunCollection } });
        return new { alerts, subscriptions = subs, runs, me = _user.UserId };
    }

    public async Task<BoardAlertDoc> SaveAlertAsync(string boardId, string? key, BoardAlertInput input, CancellationToken ct)
    {
        await EnsureAsync();
        var board = await BoardAsync(boardId);
        var doc = key == null
            ? new BoardAlertDoc
            {
                Key = NewKey(), BoardId = Key(boardId), CompanyId = _user.CompanyId, CreatedById = _user.UserId, CreatedBy = await NameAsync(_user.UserId, ct),
            }
            : await MineAsync<BoardAlertDoc>(AlertCollection, boardId, key);
        var kpi = (board.Widgets ?? new()).OfType<WidgetKpi>().FirstOrDefault(w => w.Id == input.WidgetId)
                  ?? throw new DeliveryException(400, "Choose a KPI on this dashboard to watch.");
        doc.WidgetId = kpi.Id!;
        doc.WidgetName = string.IsNullOrWhiteSpace(kpi.Name) ? "KPI" : kpi.Name;
        doc.Format = kpi.Option?.Format;
        doc.BoardName = board.Name;
        doc.Enabled = input.Enabled;
        doc.Op = (input.Op ?? "<").Trim();
        if (!Ops.Contains(doc.Op)) throw new DeliveryException(400, $"Comparison \"{doc.Op}\" isn't supported.");
        if (double.IsNaN(input.Threshold) || double.IsInfinity(input.Threshold)) throw new DeliveryException(400, "Enter the threshold as a number.");
        doc.Threshold = input.Threshold;
        doc.EveryMinutes = Intervals.Contains(input.EveryMinutes) ? input.EveryMinutes : 60;
        doc.Mode = input.Mode == "always" ? "always" : "change";
        doc.Notify = (input.Notify ?? new()).Distinct().Take(20).ToList();
        await CheckPeopleAsync(doc.Notify, ct);
        doc.NotifyGroups = await CheckGroupsAsync(input.NotifyGroups);
        doc.ViewId = await CheckViewAsync(boardId, input.ViewId);
        doc.UpdatedAt = DateTime.UtcNow;
        if (key == null || doc.State == "error") doc.State = null;
        await _arango.UpsertVertexAsync(AlertCollection, doc.Key, doc);
        return doc;
    }

    public async Task<BoardSubscriptionDoc> SaveSubscriptionAsync(string boardId, string? key, BoardSubscriptionInput input, CancellationToken ct)
    {
        await EnsureAsync();
        var board = await BoardAsync(boardId);
        var doc = key == null
            ? new BoardSubscriptionDoc
            {
                Key = NewKey(), BoardId = Key(boardId), CompanyId = _user.CompanyId, CreatedById = _user.UserId, CreatedBy = await NameAsync(_user.UserId, ct),
            }
            : await MineAsync<BoardSubscriptionDoc>(SubscriptionCollection, boardId, key);
        doc.BoardName = board.Name;
        doc.Enabled = input.Enabled;
        doc.Frequency = Frequencies.Contains(input.Frequency ?? "") ? input.Frequency! : "weekly";
        doc.Hour = Math.Clamp(input.Hour, 0, 23);
        doc.Weekday = Math.Clamp(input.Weekday, 0, 6);
        doc.Day = Math.Clamp(input.Day, 1, 28);
        doc.TimeZone = Zone(input.TimeZone).Id;
        if (input.Schedules != null)
        {
            // the shared schedules: paused ones (or none) send nothing on their own; Send now still works
            var schedules = ScheduleRules.ReadList(null, input.Schedules);
            if (ScheduleRules.Problem(schedules) is { } problem) throw new DeliveryException(400, problem);
            doc.Schedules = schedules;
        }
        doc.Recipients = (input.Recipients ?? new()).Distinct().Take(50).ToList();
        doc.RecipientGroups = await CheckGroupsAsync(input.RecipientGroups);
        if (doc.Recipients.Count == 0 && doc.RecipientGroups.Count == 0) doc.Recipients.Add(_user.UserId);
        await CheckPeopleAsync(doc.Recipients, ct);
        doc.Message = string.IsNullOrWhiteSpace(input.Message) ? null : input.Message.Trim()[..Math.Min(input.Message.Trim().Length, 1000)];
        doc.Attach = input.Attach is "pptx" or "none" ? input.Attach : "pdf";
        doc.ViewId = await CheckViewAsync(boardId, input.ViewId);
        doc.UpdatedAt = DateTime.UtcNow;
        doc.NextAt = NextSend(doc, DateTime.UtcNow);
        doc.LastError = null;
        await _arango.UpsertVertexAsync(SubscriptionCollection, doc.Key, doc);
        return doc;
    }

    public async Task DeleteAsync(string kind, string boardId, string key, CancellationToken ct)
    {
        await EnsureAsync();
        var c = kind == "alert" ? AlertCollection : SubscriptionCollection;
        var doc = kind == "alert" ? (ArangoVertex)await MineAsync<BoardAlertDoc>(c, boardId, key) : await MineAsync<BoardSubscriptionDoc>(c, boardId, key);
        await _arango.QueryAsync<object>("REMOVE @k IN @@c", new Dictionary<string, object> { { "@c", c }, { "k", doc.Key } });
    }

    /// <summary>The KPI's number right now (the editor shows it beside the threshold).</summary>
    public async Task<object> CurrentValueAsync(string boardId, string widgetId, CancellationToken ct)
    {
        var (value, format, _) = await KpiValueAsync(Key(boardId), widgetId);
        return new { value, format, shown = Fmt(value, format) };
    }

    /// <summary>Checks the alert now and emails if it's met (whatever its mode).</summary>
    public async Task<BoardDeliveryRunDoc> RunAlertNowAsync(string boardId, string key, CancellationToken ct)
    {
        var doc = await MineAsync<BoardAlertDoc>(AlertCollection, boardId, key);
        return await CheckAlertAsync(doc, "manual", ct);
    }

    /// <summary>Sends the subscription now (its schedule is unchanged).</summary>
    public async Task<BoardDeliveryRunDoc> SendNowAsync(string boardId, string key, CancellationToken ct)
    {
        var doc = await MineAsync<BoardSubscriptionDoc>(SubscriptionCollection, boardId, key);
        return await SendAsync(doc, "manual", ct);
    }

    // ---------------------------------------------------------------- schedule

    /// <summary>Hangfire, every 5 minutes: alerts and subscriptions that are due, each run as the person who set it up.</summary>
    public async Task RunDueAsync()
    {
        await EnsureAsync();
        var now = DateTime.UtcNow;
        var alerts = await _arango.QueryAsync<BoardAlertDoc>("FOR a IN @@c FILTER a.enabled == true RETURN a",
            new Dictionary<string, object> { { "@c", AlertCollection } });
        foreach (var a in alerts.Where(a => a.LastRunAt == null || a.LastRunAt.Value.AddMinutes(a.EveryMinutes) <= now.AddSeconds(30)))
            await AsCreatorAsync(a.CreatedById, a.CompanyId, a.BoardId, AlertCollection, a, (svc) => svc.CheckAlertAsync(a, "schedule", default));
        var subs = await _arango.QueryAsync<BoardSubscriptionDoc>("FOR s IN @@c FILTER s.enabled == true AND s.nextAt != null AND s.nextAt <= @now RETURN s",
            new Dictionary<string, object> { { "@c", SubscriptionCollection }, { "now", now.AddSeconds(30) } });
        foreach (var s in subs)
            await AsCreatorAsync(s.CreatedById, s.CompanyId, s.BoardId, SubscriptionCollection, s, (svc) => svc.SendAsync(s, "schedule", default));
    }

    private async Task AsCreatorAsync(long userId, long companyId, string boardId, string collection, ArangoVertex doc, Func<BoardDeliveryService, Task> run)
    {
        try
        {
            var user = await _db.Users.AsNoTracking().Where(u => u.Id == userId && u.CompanyId == companyId)
                .Select(u => new { u.Id, u.CompanyId, u.RoleId }).FirstOrDefaultAsync();
            using var scope = _scopes.CreateScope();
            if (user == null)
            {
                await PauseAsync(collection, doc, "The person who set this up no longer has an account; it was paused.");
                return;
            }
            var principal = Principal(user.Id, user.CompanyId, user.RoleId, "board-delivery");
            scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
                new DefaultHttpContext { User = principal, RequestServices = scope.ServiceProvider };
            var svc = scope.ServiceProvider.GetRequiredService<BoardDeliveryService>();
            // still allowed to open the dashboard? (it may have been unshared or deleted)
            if (!await svc._access.HasBiBoardPermissionAsync(boardId, "biBoardDetailsRead", principal))
            {
                await PauseAsync(collection, doc, "The person who set this up can no longer open the dashboard; it was paused.");
                return;
            }
            await run(svc);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Board delivery {Collection}/{Key} failed to run", collection, doc.Key);
        }
    }

    private async Task PauseAsync(string collection, ArangoVertex doc, string why)
    {
        if (doc is BoardAlertDoc a) { a.Enabled = false; a.State = "error"; a.LastError = why; }
        if (doc is BoardSubscriptionDoc s) { s.Enabled = false; s.LastError = why; }
        await _arango.UpsertVertexAsync(collection, doc.Key, doc);
    }

    // ---------------------------------------------------------------- alert

    private async Task<BoardDeliveryRunDoc> CheckAlertAsync(BoardAlertDoc a, string trigger, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var now = DateTime.UtcNow;
        var run = new BoardDeliveryRunDoc { Key = NewKey(), BoardId = a.BoardId, CompanyId = a.CompanyId, Kind = "alert", ItemId = a.Key, At = now, Trigger = trigger };
        var wasFiring = a.State == "firing";
        try
        {
            var (value, format, board) = await KpiValueAsync(a.BoardId, a.WidgetId, await ViewFiltersAsync(a.ViewId, a.CreatedById, a.BoardId));
            if (value == null) throw new DeliveryException(400, $"\"{a.WidgetName}\" returned no number.");
            a.Format = format ?? a.Format;
            run.Value = value;
            run.Met = Compare(value.Value, a.Op, a.Threshold);
            run.Fired = run.Met && (a.Mode == "always" || !wasFiring || trigger == "manual");
            a.State = run.Met ? "firing" : "ok";
            a.LastError = null;
            a.BoardName = board.Name ?? a.BoardName;
            if (run.Fired)
            {
                a.LastFiredAt = now;
                var people = a.Notify.Concat(await ExpandAsync(a.CompanyId, a.NotifyGroups ?? new())).Distinct().ToList();
                if (people.Count == 0) people.Add(a.CreatedById);
                var subject = $"Alert: {a.WidgetName} is {Fmt(value, a.Format)} ({a.Op} {Fmt(a.Threshold, a.Format)}) · {a.BoardName}";
                (run.Sent, run.Skipped) = await MailAsync(a.CompanyId, a.CreatedById, a.BoardId, people, subject, AlertHtml(a, value.Value), ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run.Error = Short(ex);
            a.State = "error"; a.LastError = run.Error;
            _log.LogWarning(ex, "Board alert {Key} on {Board} failed", a.Key, a.BoardId);
        }
        run.DurationMs = sw.ElapsedMilliseconds;
        a.LastRunAt = now; a.LastValue = run.Value ?? a.LastValue;
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
        await _arango.UpsertVertexAsync(AlertCollection, a.Key, a);
        return run;
    }

    /// <summary>A KPI widget's number from its saved query, run again now (no filters, no AI).</summary>
    private async Task<(double? Value, string? Format, BoardVertex Board)> KpiValueAsync(string boardId, string widgetId, Dictionary<string, List<string>>? filters = null)
    {
        BoardVertex board;
        try { board = await _boards.ApplyFiltersAndGetBoardAsync(boardId, filters ?? new(), widgetId); }
        catch (KeyNotFoundException) { throw new DeliveryException(404, "The dashboard no longer exists."); }
        var kpi = (board.Widgets ?? new()).OfType<WidgetKpi>().FirstOrDefault(w => w.Id == widgetId)
                  ?? throw new DeliveryException(404, "The KPI is no longer on the dashboard.");
        return (Num(kpi.Option?.Value), kpi.Option?.Format, board);
    }

    // ---------------------------------------------------------------- subscription

    private async Task<BoardDeliveryRunDoc> SendAsync(BoardSubscriptionDoc s, string trigger, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var now = DateTime.UtcNow;
        var run = new BoardDeliveryRunDoc { Key = NewKey(), BoardId = s.BoardId, CompanyId = s.CompanyId, Kind = "subscription", ItemId = s.Key, At = now, Trigger = trigger };
        try
        {
            BoardVertex board;
            // every widget's saved query run again, so the email has today's numbers
            try { board = await _boards.ApplyFiltersAndGetBoardAsync(s.BoardId, await ViewFiltersAsync(s.ViewId, s.CreatedById, s.BoardId) ?? new()); }
            catch (KeyNotFoundException) { throw new DeliveryException(404, "The dashboard no longer exists."); }
            s.BoardName = board.Name ?? s.BoardName;
            var subject = $"{s.BoardName} · {Cadence(s)}";
            var people = s.Recipients.Concat(await ExpandAsync(s.CompanyId, s.RecipientGroups ?? new())).Distinct().ToList();
            // the same deck as the board's PowerPoint / PDF export, built from the numbers just queried
            var (files, attached) = await AttachmentsAsync(s, board, ct);
            run.Attached = attached;
            (run.Sent, run.Skipped) = await MailAsync(s.CompanyId, s.CreatedById, s.BoardId, people, subject, DigestHtml(s, board, attached), ct, files);
            run.Fired = run.Sent.Count > 0;
            s.LastSentAt = now;
            s.LastError = run.Sent.Count == 0 && run.Skipped.Count > 0 ? "Nobody on the list can open the dashboard." : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run.Error = Short(ex);
            s.LastError = run.Error;
            _log.LogWarning(ex, "Board subscription {Key} on {Board} failed", s.Key, s.BoardId);
        }
        run.DurationMs = sw.ElapsedMilliseconds;
        // a manual send keeps the schedule; a scheduled one moves to the next time (also after a failure, no retry storm)
        if (trigger == "schedule" || s.NextAt == null) s.NextAt = NextSend(s, now);
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
        await _arango.UpsertVertexAsync(SubscriptionCollection, s.Key, s);
        return run;
    }

    /// <summary>The next send time after <paramref name="afterUtc"/>, at the chosen hour in the subscriber's time zone.</summary>
    public static DateTime? NextSend(BoardSubscriptionDoc s, DateTime afterUtc)
    {
        // the shared schedules: the soonest active one; none active (all paused or deleted): no scheduled send
        if (s.Schedules != null)
            return ScheduleRules.NextOccurrence(s.Schedules, new DateTimeOffset(DateTime.SpecifyKind(afterUtc, DateTimeKind.Utc)).AddMinutes(1))?.UtcDateTime;
        var tz = Zone(s.TimeZone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(afterUtc, tz);
        for (var d = 0; d < 400; d++)
        {
            var day = local.Date.AddDays(d);
            var ok = s.Frequency switch
            {
                "daily" => true,
                "weekdays" => day.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday,
                "weekly" => (int)day.DayOfWeek == s.Weekday,
                "monthly" => day.Day == s.Day,
                _ => (int)day.DayOfWeek == s.Weekday,
            };
            if (!ok) continue;
            var at = DateTime.SpecifyKind(day.AddHours(s.Hour), DateTimeKind.Unspecified);
            if (tz.IsInvalidTime(at)) at = at.AddHours(1);
            var utc = TimeZoneInfo.ConvertTimeToUtc(at, tz);
            if (utc > afterUtc.AddMinutes(1)) return utc;
        }
        return afterUtc.AddDays(7);
    }

    // ---------------------------------------------------------------- mail

    /// <summary>
    /// Emails the people who can open the dashboard (checked as each of them, so a KPI never reaches someone the board
    /// isn't shared with); returns who got it and who was skipped.
    /// </summary>
    /// <summary>
    /// The board's deck for the email: a PDF when the renderer is there (Render:GotenbergUrl), else — or when it fails —
    /// the native PowerPoint, so the charts always arrive.
    /// </summary>
    private async Task<(List<CollabAttachmentInput>? Files, string? Note)> AttachmentsAsync(BoardSubscriptionDoc s, BoardVertex board, CancellationToken ct)
    {
        if (s.Attach == "none") return (null, null);
        var deck = BoardDeck.Build(board);
        var pptx = WorkFiles.Pptx(deck);
        var name = WorkFiles.FileName(deck, "pptx");
        var slides = $"{deck.Slides.Count} slides";
        if (s.Attach != "pptx")
        {
            var pdf = await _renderer.PdfAsync(pptx, name, ct);
            if (pdf != null)
                return (new() { new CollabAttachmentInput { Name = Path.ChangeExtension(name, ".pdf"), ContentType = "application/pdf", Data = Convert.ToBase64String(pdf) } },
                    $"PDF · {slides}");
        }
        return (new() { new CollabAttachmentInput { Name = name, ContentType = "application/vnd.openxmlformats-officedocument.presentationml.presentation", Data = Convert.ToBase64String(pptx) } },
            s.Attach == "pptx" ? $"PowerPoint · {slides}" : $"PowerPoint · {slides} (PDF renderer not available)");
    }

    private async Task<(List<string> Sent, List<string> Skipped)> MailAsync(long companyId, long fromId, string boardId, List<long> people,
        string subject, string html, CancellationToken ct, List<CollabAttachmentInput>? attachments = null)
    {
        var sent = new List<string>();
        var skipped = new List<string>();
        var from = await BoxAsync(companyId, fromId, ct);
        if (from == null) throw new DeliveryException(400, "The sender has no mailbox.");
        foreach (var id in people.Distinct())
        {
            var name = await NameAsync(id, ct) ?? $"user {id}";
            try
            {
                var u = await _db.Users.AsNoTracking().Where(x => x.Id == id && x.CompanyId == companyId)
                    .Select(x => new { x.Id, x.CompanyId, x.RoleId }).FirstOrDefaultAsync(ct);
                if (u == null || !await CanOpenAsync(boardId, u.Id, u.CompanyId, u.RoleId))
                {
                    skipped.Add(name);
                    continue;
                }
                var addr = await BoxAsync(companyId, id, ct);
                if (addr == null) { skipped.Add(name); continue; }
                await _mail.SendAsync(companyId, fromId, new CollabSendInput { Automated = true,To = new() { addr }, Subject = subject, Html = html, Attachments = attachments }, ct);
                sent.Add(name);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not DeliveryException)
            {
                _log.LogWarning("Board delivery: email to {User} not sent: {Message}", id, ex.Message);
                skipped.Add(name);
            }
        }
        return (sent, skipped);
    }

    /// <summary>Can this person open the dashboard? Checked as them, in a scope of their own.</summary>
    private async Task<bool> CanOpenAsync(string boardId, long userId, long companyId, long roleId)
    {
        using var scope = _scopes.CreateScope();
        var principal = Principal(userId, companyId, roleId, "board-delivery-recipient");
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
            new DefaultHttpContext { User = principal, RequestServices = scope.ServiceProvider };
        return await scope.ServiceProvider.GetRequiredService<IResourceAccessEvaluator>().HasBiBoardPermissionAsync(boardId, "biBoardDetailsRead", principal);
    }

    private async Task<string?> BoxAsync(long companyId, long id, CancellationToken ct)
    {
        var addr = await _mail.AddressAsync(companyId, id, ct);
        if (addr != null) return addr;
        await _mail.MailboxAsync(companyId, id, true, null, ct);
        return await _mail.AddressAsync(companyId, id, ct);
    }

    private string AlertHtml(BoardAlertDoc a, double value)
    {
        var body = new StringBuilder();
        body.Append(Frame(a.BoardName ?? "Dashboard"));
        body.Append($"<p style=\"font-size:14px;line-height:21px;margin:0 0 16px\"><b>{E(a.WidgetName)}</b> is now <b style=\"font-size:18px\">{E(Fmt(value, a.Format))}</b>, which is {E(OpWords(a.Op))} your threshold of <b>{E(Fmt(a.Threshold, a.Format))}</b>.</p>");
        body.Append(Button(BoardUrl(a.BoardId), "Open dashboard"));
        body.Append($"<p style=\"color:#5f6368;font-size:12px;margin:22px 0 0\">Checked every {E(Every(a.EveryMinutes))} from the dashboard's saved query; set up by {E(a.CreatedBy)}.</p></div>");
        return body.ToString();
    }

    /// <summary>The dashboard as an email: fresh KPI tiles and each page's takeaways and chart findings, then a link.</summary>
    private string DigestHtml(BoardSubscriptionDoc s, BoardVertex board, string? attached = null)
    {
        var widgets = board.Widgets ?? new();
        var pages = board.Pages is { Count: > 0 } ? board.Pages.Select(p => (p.Id, p.Name)).ToList() : new() { ((string?)null, (string?)null) };
        var first = pages[0].Id;
        bool OnPage(WidgetCommon w, string? page) => page == null || w.Page == page || (string.IsNullOrEmpty(w.Page) || !pages.Any(p => p.Id == w.Page)) && page == first;
        var html = new StringBuilder(Frame(board.Name ?? "Dashboard"));
        html.Append($"<p style=\"color:#5f6368;font-size:13px;margin:-4px 0 18px\">{E(Cadence(s))} · {E(DateTime.UtcNow.ToString("MMM d, yyyy", CultureInfo.InvariantCulture))}</p>");
        if (!string.IsNullOrWhiteSpace(s.Message))
            html.Append($"<p style=\"font-size:14px;line-height:21px;margin:0 0 18px;padding:10px 14px;background:#f1f3f4;border-radius:6px\">{E(s.Message)}</p>");
        var headline = Headline(board.Analysis);
        if (headline != null)
            html.Append($"<p style=\"font-size:14px;line-height:21px;margin:0 0 18px\">{E(headline)}</p>");
        foreach (var (pageId, pageName) in pages)
        {
            var onPage = widgets.Where(w => OnPage(w, pageId)).OrderBy(w => w.Grid?.Y ?? 0).ThenBy(w => w.Grid?.X ?? 0).ToList();
            var kpis = onPage.OfType<WidgetKpi>().Where(k => Num(k.Option?.Value) != null).Take(8).ToList();
            // a finding, not the chart's question or build instruction ("Which routes…? … (limit to 5 rows)")
            var findings = onPage.Where(w => w is not WidgetKpi && !string.IsNullOrWhiteSpace(w.Insight) && !w.Insight.Contains('?') && !w.Insight.Contains("limit to", StringComparison.OrdinalIgnoreCase)).Take(6).ToList();
            if (kpis.Count == 0 && findings.Count == 0) continue;
            if (!string.IsNullOrWhiteSpace(pageName))
                html.Append($"<h3 style=\"font-size:15px;font-weight:600;margin:20px 0 10px\">{E(pageName)}</h3>");
            if (kpis.Count > 0)
            {
                html.Append("<table role=\"presentation\" style=\"border-collapse:separate;border-spacing:0 0;width:100%;margin:0 0 12px\"><tr>");
                for (var i = 0; i < kpis.Count; i++)
                {
                    if (i > 0 && i % 3 == 0) html.Append("</tr><tr>");
                    html.Append(Tile(kpis[i]));
                }
                html.Append("</tr></table>");
            }
            if (findings.Count > 0)
            {
                html.Append("<ul style=\"padding-left:18px;margin:0 0 8px;font-size:13px;line-height:20px\">");
                foreach (var w in findings)
                    html.Append($"<li style=\"margin:0 0 6px\"><b>{E(w.Name)}</b>: {E(w.Insight)}</li>");
                html.Append("</ul>");
            }
        }
        if (attached != null)
            html.Append($"<p style=\"font-size:13px;margin:16px 0 0;padding:10px 14px;background:#eef2ff;border-radius:6px\">📎 The full dashboard deck is attached ({E(attached)}): every chart, with what it shows and what it is based on.</p>");
        html.Append("<div style=\"margin:18px 0 0\">").Append(Button(BoardUrl(s.BoardId), "Open dashboard")).Append("</div>");
        html.Append($"<p style=\"color:#5f6368;font-size:12px;margin:22px 0 0\">Numbers from the dashboard's saved queries, run when this email was sent. Set up by {E(s.CreatedBy)}; you get it because you, or a team or role you're in, were added to this subscription.</p></div>");
        return html.ToString();
    }

    private static string Tile(WidgetKpi k)
    {
        var h = new StringBuilder("<td style=\"width:33%;padding:0 8px 8px 0;vertical-align:top\"><div style=\"border:1px solid #e3e6ea;border-radius:8px;padding:10px 12px\">");
        h.Append($"<div style=\"font-size:11px;letter-spacing:.04em;text-transform:uppercase;color:#5f6368\">{E(k.Name)}</div>");
        h.Append($"<div style=\"font-size:22px;font-weight:600;margin:4px 0 2px\">{E(Fmt(Num(k.Option?.Value), k.Option?.Format))}</div>");
        var change = Change(k);
        if (change != null)
        {
            var up = change.Value.Change >= 0;
            var good = change.Value.Better == null ? (bool?)null : (change.Value.Better.StartsWith("low", StringComparison.OrdinalIgnoreCase) ? !up : up);
            var color = good == null ? "#5f6368" : good.Value ? "#137333" : "#c5221f";
            h.Append($"<div style=\"font-size:12px;color:{color}\">{(up ? "▲" : "▼")} {Math.Abs(change.Value.Change * 100).ToString("0.0", CultureInfo.InvariantCulture)}% vs previous {change.Value.Days ?? 30} days</div>");
        }
        return h.Append("</div></td>").ToString();
    }

    /// <summary>"▲ 5.3% vs previous 30 days" (null when the KPI has no comparison).</summary>
    public static string? ChangeText(WidgetKpi k)
    {
        var c = Change(k);
        if (c == null) return null;
        return $"{(c.Value.Change >= 0 ? "▲" : "▼")} {Math.Abs(c.Value.Change * 100).ToString("0.0", CultureInfo.InvariantCulture)}% vs previous {c.Value.Days ?? 30} days";
    }

    /// <summary>The board as a WorkIQ deck, its queries run now with the filters the reader has on.</summary>
    public async Task<WorkDoc> DeckAsync(string boardId, Dictionary<string, List<string>>? filters, string? filterNote)
    {
        BoardVertex board;
        try { board = await _boards.ApplyFiltersAndGetBoardAsync(Key(boardId), filters ?? new()); }
        catch (KeyNotFoundException) { throw new DeliveryException(404, "Dashboard not found."); }
        if (board.CompanyId != _user.CompanyId) throw new DeliveryException(404, "Dashboard not found.");
        return BoardDeck.Build(board, string.IsNullOrWhiteSpace(filterNote) ? null : filterNote.Trim());
    }

    private static (double Change, int? Days, string? Better)? Change(WidgetKpi k)
    {
        if (k.Option?.Compare == null) return null;
        var c = JsonSerializer.SerializeToElement(k.Option.Compare);
        if (c.ValueKind != JsonValueKind.Object) return null;
        double? F(string n) => (c.TryGetProperty(n, out var v) || c.TryGetProperty(char.ToLowerInvariant(n[0]) + n[1..], out v)) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        var cur = F("Current"); var prev = F("Previous");
        if (cur == null || prev is not { } p || p == 0) return null;
        var better = (c.TryGetProperty("BetterWhen", out var bw) || c.TryGetProperty("betterWhen", out bw)) && bw.ValueKind == JsonValueKind.String ? bw.GetString() : null;
        return ((cur.Value - p) / Math.Abs(p), (int?)F("Days"), better);
    }

    private static string? Headline(object? analysis)
    {
        if (analysis == null) return null;
        try
        {
            var a = analysis is JsonElement je ? je : JsonSerializer.SerializeToElement(analysis);
            return a.ValueKind == JsonValueKind.Object && a.TryGetProperty("headline", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() : null;
        }
        catch { return null; }
    }

    private static string Frame(string title) =>
        "<div style=\"font-family:Arial,Helvetica,sans-serif;color:#202124;max-width:640px;margin:0 auto;border:1px solid #dadce0;border-radius:8px;padding:28px 32px\">"
        + $"<h2 style=\"font-weight:500;font-size:21px;margin:0 0 10px\">{E(title)}</h2>";

    private static string Button(string href, string text) =>
        $"<a href=\"{E(href)}\" style=\"display:inline-block;background:#1a73e8;color:#fff;text-decoration:none;padding:9px 24px;border-radius:4px;font-size:14px;font-weight:500\">{E(text)}</a>";

    // ---------------------------------------------------------------- helpers

    private async Task<BoardVertex> BoardAsync(string boardId)
    {
        var board = await _arango.GetBoardByIdAsync($"Board/{Key(boardId)}") ?? throw new DeliveryException(404, "Dashboard not found.");
        if (board.CompanyId != _user.CompanyId) throw new DeliveryException(404, "Dashboard not found.");
        return board;
    }

    /// <summary>An alert or subscription of this board that the signed-in user set up (only they change or run it).</summary>
    private async Task<T> MineAsync<T>(string collection, string boardId, string key) where T : ArangoVertex
    {
        await EnsureAsync();
        var doc = (await _arango.QueryAsync<T>("FOR d IN @@c FILTER d._key == @k AND d.boardId == @b AND d.companyId == @co RETURN d",
                      new Dictionary<string, object> { { "@c", collection }, { "k", key }, { "b", Key(boardId) }, { "co", _user.CompanyId } })).FirstOrDefault()
                  ?? throw new DeliveryException(404, "Not found.");
        var owner = doc switch { BoardAlertDoc a => a.CreatedById, BoardSubscriptionDoc s => s.CreatedById, _ => 0 };
        if (owner != _user.UserId) throw new DeliveryException(403, "Only the person who set this up can change it.");
        return doc;
    }

    /// <summary>The people chosen must be in the company (whether they can open the board is checked at send time).</summary>
    private async Task CheckPeopleAsync(List<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return;
        var known = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.CompanyId == _user.CompanyId).Select(u => u.Id).ToListAsync(ct);
        if (known.Count != ids.Count) throw new DeliveryException(400, "Someone on the list isn't in your organization.");
    }

    private async Task<string?> NameAsync(long id, CancellationToken ct) =>
        await _db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.Name).FirstOrDefaultAsync(ct);

    private static ClaimsPrincipal Principal(long userId, long companyId, long roleId, string auth) =>
        new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString(CultureInfo.InvariantCulture)),
            new Claim("company_id", companyId.ToString(CultureInfo.InvariantCulture)),
            new Claim("role_id", roleId.ToString(CultureInfo.InvariantCulture)),
        }, auth));

    private async Task EnsureAsync()
    {
        if (_ready) return;
        foreach (var c in new[] { AlertCollection, SubscriptionCollection, RunCollection, ViewCollection })
        {
            try { await _arango.CreateCollectionAsync(c); }
            catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
        }
        _ready = true;
    }

    private static string Key(string boardId) => boardId.Contains('/') ? boardId[(boardId.IndexOf('/') + 1)..] : boardId;
    private static string NewKey() => Guid.NewGuid().ToString("N")[..16];
    private string AppUrl => (_cfg["Collab:AppUrl"] ?? "https://localhost:7771").TrimEnd('/');
    private string BoardUrl(string boardId) => $"{AppUrl}/bi/{Key(boardId)}";
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static string Short(Exception ex)
    {
        var m = ex is DeliveryException ? ex.Message : "The check could not run: " + ex.Message;
        return m.Length > 400 ? m[..400] : m;
    }

    private static TimeZoneInfo Zone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Utc;
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch { return TimeZoneInfo.Utc; }
    }

    public static double? Num(object? o) =>
        o == null ? null
        : double.TryParse(o is JsonElement je ? je.ToString() : Convert.ToString(o, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    public static bool Compare(double v, string op, double t) => op switch
    {
        ">" => v > t,
        ">=" => v >= t,
        "<" => v < t,
        "<=" => v <= t,
        "=" => Math.Abs(v - t) < 1e-9,
        "!=" => Math.Abs(v - t) >= 1e-9,
        _ => false,
    };

    /// <summary>A number as the KPI card shows it (percent stored 0-1, percent100 stored 0-100, currency, plain).</summary>
    public static string Fmt(double? v, string? format)
    {
        if (v == null) return "—";
        var f = (format ?? "").ToLowerInvariant();
        string Compact(double x, string prefix = "")
        {
            var a = Math.Abs(x);
            var s = a >= 1e9 ? (x / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + "B"
                : a >= 1e6 ? (x / 1e6).ToString("0.#", CultureInfo.InvariantCulture) + "M"
                : a >= 1e4 ? (x / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "K"
                : x.ToString(a >= 100 ? "#,0" : "#,0.##", CultureInfo.InvariantCulture);
            return x < 0 && prefix != "" ? "-" + prefix + s.TrimStart('-') : prefix + s;
        }
        return f switch
        {
            "percent" => (v.Value * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%",
            "percent100" => v.Value.ToString("0.#", CultureInfo.InvariantCulture) + "%",
            "currency" => Compact(v.Value, "$"),
            _ => Compact(v.Value),
        };
    }

    private static string OpWords(string op) => op switch
    {
        ">" => "above", ">=" => "at or above", "<" => "below", "<=" => "at or below", "=" => "equal to", "!=" => "not equal to", _ => op,
    };

    private static string Every(int m) => m < 60 ? $"{m} minutes" : m == 60 ? "hour" : m < 1440 ? $"{m / 60} hours" : "day";

    public static string Cadence(BoardSubscriptionDoc s)
    {
        if (s.Schedules != null)
        {
            var active = s.Schedules.Where(x => !ScheduleRules.IsInactive(x)).ToList();
            return active.Count switch
            {
                0 => "Sent on request",
                1 => ScheduleRules.Describe(active[0]),
                _ => $"{active.Count} schedules",
            };
        }
        var at = DateTime.Today.AddHours(s.Hour).ToString("h tt", CultureInfo.InvariantCulture);
        return s.Frequency switch
        {
            "daily" => $"Daily at {at}",
            "weekdays" => $"Weekdays at {at}",
            "monthly" => $"Monthly on day {s.Day} at {at}",
            _ => $"Every {CultureInfo.InvariantCulture.DateTimeFormat.GetDayName((DayOfWeek)s.Weekday)} at {at}",
        };
    }
}
