using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Notifications;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Auth;

public sealed class AgentBudgetException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>One period of an agent's budget as the Budget panel shows it.</summary>
public sealed record BudgetPeriod(decimal? Limit, decimal Spent, int UnknownCost, string State);

/// <summary>What the Budget panel shows. State is none, ok, warning (from 80 %) or reached (100 %).</summary>
public sealed record BudgetView(BudgetPeriod Daily, BudgetPeriod Monthly, bool OwnRow, bool FromProfile, string State, int HeldEvents);

/// <summary>
/// An agent's daily and monthly AI budget: the limits (their own table, else the profile's old daily value), what has been
/// spent (from the AI usage records, only cost that is known counts towards a limit), the one-time 80 % warning to the
/// owner, and what happens at 100 %: new events wait ("Budget reached") and run again when the budget is raised or the period resets.
/// </summary>
public sealed class AgentBudgetService
{
    public const decimal MaxLimit = 100_000m;
    private static readonly Regex Raise = new(@"^agent-budget raise period=(daily|monthly) agent=(\d+) amount=([0-9.]+)", RegexOptions.CultureInvariant);

    private readonly AppDbContext _db;
    private readonly AgentSpend _spend;
    private readonly IAgentProfileStore _profiles;
    private readonly AccessEventLog _audit;
    private readonly NotificationEmitter? _notify;

    public AgentBudgetService(AppDbContext db, AgentSpend spend, IAgentProfileStore profiles, AccessEventLog audit, NotificationEmitter? notify = null)
    {
        _db = db; _spend = spend; _profiles = profiles; _audit = audit; _notify = notify;
    }

    private static string Usd(decimal v) => string.Create(CultureInfo.InvariantCulture, $"${v:0.00}");
    private static DateTime Today => DateTime.UtcNow.Date;
    private static DateTime MonthStart => new(Today.Year, Today.Month, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The worse of two states: reached, warning, ok, none.</summary>
    private static string Worst(string a, string b)
    {
        var order = new[] { "none", "ok", "warning", "reached" };
        return Array.IndexOf(order, a) >= Array.IndexOf(order, b) ? a : b;
    }

    private async Task<(decimal? Daily, decimal? Monthly, AgentBudgetDb? Row, bool FromProfile)> LimitsAsync(long companyId, long agentId)
    {
        var row = await _db.AgentBudgets.AsNoTracking().FirstOrDefaultAsync(b => b.CompanyId == companyId && b.AgentUserId == agentId);
        if (row != null) return (row.DailyUsd, row.MonthlyUsd, row, false);
        // until a row exists, the profile's daily budget is the daily limit
        var legacy = (await _profiles.ForCompanyAsync(companyId)).GetValueOrDefault(agentId)?.DailyBudgetUsd;
        return (legacy, null, null, legacy != null);
    }

    public async Task<BudgetView> GetAsync(long companyId, long agentId)
    {
        var (daily, monthly, row, fromProfile) = await LimitsAsync(companyId, agentId);
        var used = (await _spend.ForAsync(companyId, new[] { agentId })).GetValueOrDefault(agentId) ?? new AgentSpend.Used(0, 0);
        var d = new BudgetPeriod(daily, used.Today, used.UnknownToday, AgentSpend.State(daily, used.Today));
        var mo = new BudgetPeriod(monthly, used.Month, used.UnknownMonth, AgentSpend.State(monthly, used.Month));
        var state = Worst(d.State, mo.State);
        var held = state == "reached" ? await _db.AgentEvents.CountAsync(e => e.CompanyId == companyId && e.AgentId == agentId && e.State == "pending") : 0;
        return new BudgetView(d, mo, row != null, fromProfile, state, held);
    }

    /// <summary>Which of these agents are at 100 % of a limit right now (their new events wait).</summary>
    public async Task<HashSet<long>> ReachedAsync(long companyId, IReadOnlyCollection<long> agentIds)
    {
        var reached = new HashSet<long>();
        if (agentIds.Count == 0) return reached;
        var profiles = await _profiles.ForCompanyAsync(companyId);
        var rows = await _db.AgentBudgets.AsNoTracking().Where(b => b.CompanyId == companyId && agentIds.Contains(b.AgentUserId)).ToDictionaryAsync(b => b.AgentUserId);
        var limited = agentIds.Where(id => rows.ContainsKey(id) ? rows[id].DailyUsd != null || rows[id].MonthlyUsd != null : profiles.GetValueOrDefault(id)?.DailyBudgetUsd != null).ToList();
        if (limited.Count == 0) return reached;
        var spent = await _spend.ForAsync(companyId, limited);
        foreach (var id in limited)
        {
            var used = spent.GetValueOrDefault(id) ?? new AgentSpend.Used(0, 0);
            var daily = rows.TryGetValue(id, out var r) ? r.DailyUsd : profiles.GetValueOrDefault(id)?.DailyBudgetUsd;
            var monthly = r?.MonthlyUsd;
            if (AgentSpend.State(daily, used.Today) == "reached" || AgentSpend.State(monthly, used.Month) == "reached") reached.Add(id);
        }
        return reached;
    }

    public async Task<bool> IsReachedAsync(long companyId, long agentId) => (await ReachedAsync(companyId, new[] { agentId })).Contains(agentId);

    /// <summary>The agent's own limits, or null when it has no row yet.</summary>
    public Task<AgentBudgetDb?> RowAsync(long companyId, long agentId) =>
        _db.AgentBudgets.AsNoTracking().FirstOrDefaultAsync(b => b.CompanyId == companyId && b.AgentUserId == agentId);

    public static string? Problem(decimal? daily, decimal? monthly)
    {
        foreach (var v in new[] { daily, monthly })
            if (v is decimal x && (x < 0 || x > MaxLimit)) return "Enter a limit between 0 and 100,000 USD, or leave it empty for no limit.";
        return null;
    }

    public async Task SetAsync(long companyId, long agentId, decimal? daily, decimal? monthly, long by)
    {
        if (Problem(daily, monthly) is { } p) throw new AgentBudgetException(400, p);
        var before = await GetAsync(companyId, agentId);
        var row = await _db.AgentBudgets.FirstOrDefaultAsync(b => b.CompanyId == companyId && b.AgentUserId == agentId);
        if (row == null) _db.AgentBudgets.Add(row = new AgentBudgetDb { CompanyId = companyId, AgentUserId = agentId });
        // a changed limit gets its own warning again
        if (row.DailyUsd != daily) row.WarnedDay = null;
        if (row.MonthlyUsd != monthly) row.WarnedMonth = null;
        row.DailyUsd = daily; row.MonthlyUsd = monthly; row.UpdatedAt = DateTime.UtcNow; row.UpdatedBy = by;
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(companyId, "ServicePrincipal", agentId.ToString(), by, "agent.budget", true, "service",
            detail: $"daily {Show(before.Daily.Limit)} → {Show(daily)}, monthly {Show(before.Monthly.Limit)} → {Show(monthly)}", collapse: false);
    }

    private static string Show(decimal? v) => v is decimal x ? Usd(x) : "no limit";

    // ---- the warning ----

    private async Task<(string Name, List<long> Owners)> OwnersAsync(long companyId, long agentId)
    {
        var name = await _db.Users.AsNoTracking().Where(u => u.Id == agentId && u.CompanyId == companyId).Select(u => u.Name).FirstOrDefaultAsync() ?? "An agent";
        var sp = await _db.ServicePrincipals.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == agentId && p.CompanyId == companyId);
        var manager = (await _profiles.ForCompanyAsync(companyId)).GetValueOrDefault(agentId)?.ManagerId;
        var owners = new[] { manager ?? sp?.OwnerUserId, sp?.SupervisorUserId }.Where(i => i is > 0).Select(i => i!.Value).Distinct().ToList();
        return (AgentRules.Split(name).Item1, owners);
    }

    /// <summary>
    /// Called when the agent uses AI: from 80 % of a limit the owner gets one notification per period (and one more at 100 %).
    /// The notification centre keeps one item per event key, so two calls at once still send once.
    /// </summary>
    public async Task WarnIfDueAsync(long companyId, long agentId)
    {
        if (_notify == null) return;
        var (daily, monthly, row, _) = await LimitsAsync(companyId, agentId);
        if (daily == null && monthly == null) return;
        var used = (await _spend.ForAsync(companyId, new[] { agentId })).GetValueOrDefault(agentId) ?? new AgentSpend.Used(0, 0);
        var tracked = row == null ? null : await _db.AgentBudgets.FirstOrDefaultAsync(b => b.Id == row.Id);
        var sent = false;
        foreach (var (period, limit, spent, warned, key) in new[]
        {
            ("daily", daily, used.Today, tracked?.WarnedDay, Today),
            ("monthly", monthly, used.Month, tracked?.WarnedMonth, MonthStart),
        })
        {
            var state = AgentSpend.State(limit, spent);
            if (state is not ("warning" or "reached") || limit == null) continue;
            var reached = state == "reached";
            // the warned day only remembers the 80 % step; the 100 % step has its own event key
            if (!reached && warned == key) continue;
            var (name, owners) = await OwnersAsync(companyId, agentId);
            var title = reached ? $"{name} has reached its {period} budget" : $"{name} has used 80% of its {period} budget";
            await _notify.EmitAsync(new NotifyEvent(companyId, "agent_budget", "agent_budget", agentId.ToString(),
                $"{period}-{(reached ? "reached" : "warn")}-{key:yyyy-MM-dd}", agentId, title, $"{Usd(spent)} of {Usd(limit.Value)}", owners));
            if (tracked != null)
            {
                if (period == "daily") tracked.WarnedDay = key; else tracked.WarnedMonth = key;
                sent = true;
            }
        }
        if (sent) await _db.SaveChangesAsync();
    }

    // ---- asking for more ----

    public static string RaiseAction(string period, long agentId, decimal amount, decimal? current, decimal spent) =>
        string.Create(CultureInfo.InvariantCulture, $"agent-budget raise period={period} agent={agentId} amount={amount:0.00} current={(current is decimal c ? c.ToString("0.00", CultureInfo.InvariantCulture) : "none")} spent={spent:0.00}");

    /// <summary>The agent's own pending Spend request, if one is waiting.</summary>
    public Task<long?> PendingRequestAsync(long companyId, long agentId)
    {
        var prefix = $"agent-budget raise period=";
        var tag = $" agent={agentId} ";
        return _db.ApprovalRequests.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.Kind == "spend" && r.Status == "pending" && r.ExpiresAt > DateTime.UtcNow && r.Action.StartsWith(prefix) && r.Action.Contains(tag))
            .OrderByDescending(r => r.Id).Select(r => (long?)r.Id).FirstOrDefaultAsync();
    }

    /// <summary>
    /// Called after an approver decided a Spend request. An approval raises the named limit by the approved amount (so held
    /// events run); either way the person who asked is told.
    /// </summary>
    public async Task OnSpendDecidedAsync(ApprovalRequestDb r, bool approved)
    {
        if (Raise.Match(r.Action) is not { Success: true } m) return;
        var period = m.Groups[1].Value;
        var agentId = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        if (!decimal.TryParse(m.Groups[3].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)) return;
        // the agent must belong to the request's company: a request never raises another company's agent
        if (!await _db.Users.AnyAsync(u => u.Id == agentId && u.CompanyId == r.CompanyId)) return;
        var (name, ownerIds) = await OwnersAsync(r.CompanyId, agentId);
        // only the agent's own owner can have asked: a request from anyone else (or from an agent) never changes a limit
        if (!ownerIds.Contains(r.RequesterUserId)) return;
        string detail;
        if (approved)
        {
            var (daily, monthly, _, _) = await LimitsAsync(r.CompanyId, agentId);
            var newDaily = period == "daily" && daily != null ? Math.Min(MaxLimit, daily.Value + amount) : daily;
            var newMonthly = period == "monthly" && monthly != null ? Math.Min(MaxLimit, monthly.Value + amount) : monthly;
            await SetAsync(r.CompanyId, agentId, newDaily, newMonthly, r.DecidedBy ?? r.RequesterUserId);
            detail = $"The {period} limit is now {Show(period == "daily" ? newDaily : newMonthly)}.";
        }
        else detail = "Waiting events stay held until the budget is raised or the period resets.";
        if (_notify != null)
            await _notify.EmitAsync(new NotifyEvent(r.CompanyId, "agent_budget", "agent_budget", agentId.ToString(), $"spend-{r.Id}-{(approved ? "approved" : "declined")}",
                r.DecidedBy, approved ? $"Spend request for {name} approved" : $"Spend request for {name} declined", detail, new[] { r.RequesterUserId }));
    }
}
