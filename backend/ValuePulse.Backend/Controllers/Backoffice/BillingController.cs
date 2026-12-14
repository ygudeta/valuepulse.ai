using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Backoffice;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers.Backoffice;

/// <summary>
/// Back office → Billing (provider only): price plans, which plan each organisation is on, and monthly statements
/// (frozen usage + charges) with a CSV of every charge line for invoicing or a finance system.
/// </summary>
[ApiController]
[Route("bo/billing")]
[Authorize(Policy = "BackofficeAdmin")]
[AuditChanges("Billing")]
public sealed class BillingController : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly AppDbContext _db;
    private readonly BillingService _billing;
    private readonly TenantUsageService _usage;

    private readonly Services.Auth.IAgentHiringStore? _agentLimits;
    private readonly Services.Auth.AgentSpend? _agentSpend;

    public BillingController(AppDbContext db, BillingService billing, TenantUsageService usage,
        Services.Auth.IAgentHiringStore? agentLimits = null, Services.Auth.AgentSpend? agentSpend = null)
    {
        _agentLimits = agentLimits;
        _agentSpend = agentSpend;
        _db = db;
        _billing = billing;
        _usage = usage;
    }

    private string Actor => User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value ?? User.Identity?.Name ?? "back office";

    [HttpGet("metrics")]
    public IActionResult Metrics() =>
        Ok(BillingService.Metrics.Select(m => new { key = m.Key, label = m.Label, unit = m.Unit, per = m.DefaultPer }));

    // ---- plans ----

    public sealed class PlanInput
    {
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string Currency { get; set; } = "USD";
        public decimal BaseFee { get; set; }
        public List<BillingService.Rate> Rates { get; set; } = new();
    }

    private static object PlanDto(BillingPlanDb p, int organisations) => new
    {
        id = p.Id, name = p.Name, description = p.Description, currency = p.Currency, baseFee = p.BaseFee,
        rates = BillingService.RatesOf(p), archived = p.Archived, organisations, updated = p.UpdatedDate,
    };

    private string? Invalid(PlanInput p)
    {
        if (string.IsNullOrWhiteSpace(p.Name)) return "A plan needs a name.";
        if (p.BaseFee < 0) return "The base fee can't be negative.";
        if ((p.Currency ?? "").Trim().Length != 3) return "Currency is a 3-letter code, e.g. USD.";
        foreach (var r in p.Rates)
        {
            if (BillingService.Metrics.All(m => m.Key != r.Metric)) return $"Unknown metric '{r.Metric}'.";
            if (r.Price < 0 || r.Included < 0 || r.Per <= 0) return "Prices and allowances can't be negative, and units must be above zero.";
        }
        if (p.Rates.GroupBy(r => r.Metric).Any(g => g.Count() > 1)) return "Each metric can have one rate.";
        return null;
    }

    [HttpGet("plans")]
    public async Task<IActionResult> Plans(CancellationToken ct)
    {
        var counts = await _db.TenantBilling.AsNoTracking().Where(t => t.PlanId != null).GroupBy(t => t.PlanId!.Value).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var plans = await _db.BillingPlans.AsNoTracking().OrderBy(p => p.Archived).ThenBy(p => p.BaseFee).ThenBy(p => p.Name).ToListAsync(ct);
        return Ok(plans.Select(p => PlanDto(p, counts.GetValueOrDefault(p.Id))));
    }

    [HttpPost("plans")]
    public async Task<IActionResult> CreatePlan([FromBody] PlanInput p, CancellationToken ct)
    {
        if (Invalid(p) is { } why) return BadRequest(new { message = why });
        var plan = new BillingPlanDb { Id = Guid.NewGuid(), Name = p.Name.Trim(), Description = p.Description, Currency = p.Currency.Trim().ToUpperInvariant(), BaseFee = p.BaseFee, RatesJson = JsonSerializer.Serialize(p.Rates, Json) };
        _db.BillingPlans.Add(plan);
        await _db.SaveChangesAsync(ct);
        return Ok(PlanDto(plan, 0));
    }

    [HttpPut("plans/{id:guid}")]
    public async Task<IActionResult> UpdatePlan(Guid id, [FromBody] PlanInput p, CancellationToken ct)
    {
        if (Invalid(p) is { } why) return BadRequest(new { message = why });
        var plan = await _db.BillingPlans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (plan == null) return NotFound();
        plan.Name = p.Name.Trim(); plan.Description = p.Description; plan.Currency = p.Currency.Trim().ToUpperInvariant();
        plan.BaseFee = p.BaseFee; plan.RatesJson = JsonSerializer.Serialize(p.Rates, Json); plan.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(PlanDto(plan, await _db.TenantBilling.CountAsync(t => t.PlanId == id, ct)));
    }

    /// <summary>Delete a plan nobody is on; a plan in use is archived (kept for its organisations, not offered for new ones).</summary>
    [HttpDelete("plans/{id:guid}")]
    public async Task<IActionResult> DeletePlan(Guid id, CancellationToken ct)
    {
        var plan = await _db.BillingPlans.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (plan == null) return NotFound();
        if (await _db.TenantBilling.AnyAsync(t => t.PlanId == id, ct)) { plan.Archived = true; plan.UpdatedDate = DateTime.UtcNow; }
        else _db.BillingPlans.Remove(plan);
        await _db.SaveChangesAsync(ct);
        return Ok(new { archived = plan.Archived });
    }

    // ---- organisations ----

    /// <summary>Every organisation with its plan, discount and this month's charges so far (an estimate until the month is closed).</summary>
    [HttpGet("organisations")]
    public async Task<IActionResult> Organisations(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var from = BillingService.MonthStart(now.Year, now.Month);
        var usage = await _usage.CollectAsync(from, now, ct);
        var assigned = await _billing.AssignmentsAsync(ct);
        var notes = await _db.TenantBilling.AsNoTracking().ToDictionaryAsync(t => t.CompanyId, t => t.Note, ct);
        var limits = new Dictionary<long, Services.Auth.CompanyAgentLimits>();
        if (_agentLimits != null)
            foreach (var u in usage) limits[u.CompanyId] = await _agentLimits.LimitsAsync(u.CompanyId);
        return Ok(new
        {
            from, to = now,
            organisations = usage.Select(u =>
            {
                var (plan, discount) = assigned.TryGetValue(u.CompanyId, out var a) ? a : (null, 0m);
                var c = BillingService.Price(u, plan, discount);
                var limit = limits.GetValueOrDefault(u.CompanyId) ?? Services.Auth.CompanyAgentLimits.None;
                return new { companyId = u.CompanyId, name = u.Name, status = u.Status, planId = plan?.Id, planName = plan?.Name, discountPercent = discount, note = notes.GetValueOrDefault(u.CompanyId), estimate = c,
                    agentLimit = limit.AgentLimit, monthlyAgentSpendUsd = limit.MonthlySpendUsd };
            }),
        });
    }

    /// <summary>How many agents a company may have and what they may spend a month (empty = no limit).</summary>
    [HttpPut("organisations/{id:long}/agent-limits")]
    public async Task<IActionResult> AgentLimits(long id, [FromBody] Services.Auth.CompanyAgentLimits p, CancellationToken ct)
    {
        if (!await _db.Companies.AnyAsync(c => c.Id == id, ct)) return NotFound();
        if (p.AgentLimit is < 0 || p.MonthlySpendUsd is < 0) return BadRequest(new { message = "Limits can't be negative." });
        if (_agentLimits == null) return StatusCode(503);
        await _agentLimits.SaveLimitsAsync(id, p);
        return Ok(p);
    }

    public sealed class AssignInput
    {
        public Guid? PlanId { get; set; }
        public decimal DiscountPercent { get; set; }
        public string? Note { get; set; }
    }

    [HttpPut("organisations/{id:long}")]
    public async Task<IActionResult> Assign(long id, [FromBody] AssignInput p, CancellationToken ct)
    {
        if (!await _db.Companies.AnyAsync(c => c.Id == id, ct)) return NotFound();
        if (p.DiscountPercent < 0 || p.DiscountPercent > 100) return BadRequest(new { message = "Discount is 0–100%." });
        if (p.PlanId != null && !await _db.BillingPlans.AnyAsync(x => x.Id == p.PlanId && !x.Archived, ct)) return BadRequest(new { message = "Pick an active plan." });
        var row = await _db.TenantBilling.FirstOrDefaultAsync(t => t.CompanyId == id, ct);
        if (row == null) _db.TenantBilling.Add(row = new TenantBillingDb { CompanyId = id });
        row.PlanId = p.PlanId; row.DiscountPercent = p.DiscountPercent; row.Note = p.Note; row.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(new { companyId = id, planId = row.PlanId, discountPercent = row.DiscountPercent });
    }

    // ---- statements ----

    private static bool ParseMonth(string? month, out DateTime start)
    {
        start = default;
        if (string.IsNullOrWhiteSpace(month) || !DateTime.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)) return false;
        start = BillingService.MonthStart(d.Year, d.Month);
        return true;
    }

    /// <summary>The months that have statements, and the statements of one month (default: the latest).</summary>
    [HttpGet("statements")]
    public async Task<IActionResult> Statements([FromQuery] string? month, CancellationToken ct)
    {
        var months = await _db.UsageStatements.AsNoTracking().Select(s => s.PeriodStart).Distinct().OrderByDescending(x => x).ToListAsync(ct);
        DateTime start;
        if (!ParseMonth(month, out start)) start = months.FirstOrDefault();
        var rows = start == default ? new List<UsageStatementDb>() : await _db.UsageStatements.AsNoTracking().Where(s => s.PeriodStart == start).OrderByDescending(s => s.Total).ToListAsync(ct);
        var agents = new Dictionary<long, List<Services.Auth.AgentSpend.StatementRow>>();
        if (_agentSpend != null)
            foreach (var r in rows) agents[r.CompanyId] = await _agentSpend.StatementAsync(r.CompanyId, start);
        return Ok(new
        {
            months = months.Select(m => m.ToString("yyyy-MM")),
            month = start == default ? null : start.ToString("yyyy-MM"),
            total = rows.Sum(r => r.Total),
            statements = rows.Select(r => new
            {
                id = r.Id, companyId = r.CompanyId, name = r.CompanyName, plan = r.PlanName, currency = r.Currency,
                subtotal = r.Subtotal, discount = r.Discount, total = r.Total, closedAt = r.CreatedAt, closedBy = r.CreatedBy,
                lines = JsonSerializer.Deserialize<List<BillingService.Line>>(r.LinesJson, Json),
                agents = agents.GetValueOrDefault(r.CompanyId),
            }),
        });
    }

    /// <summary>Freeze a month now (by default only organisations without a statement; replace = recalculate them all).</summary>
    [HttpPost("statements/close")]
    public async Task<IActionResult> Close([FromQuery] string month, [FromQuery] bool replace, CancellationToken ct)
    {
        if (!ParseMonth(month, out var start)) return BadRequest(new { message = "Month is YYYY-MM." });
        // a month is closed once it has ended (a partial statement would stop the monthly job billing the rest of it)
        if (start.AddMonths(1) > DateTime.UtcNow) return BadRequest(new { message = "A month can be closed once it has ended; until then its charges are an estimate." });
        var n = await _billing.CloseMonthAsync(start.Year, start.Month, Actor, replace, ct);
        return Ok(new { month, statements = n });
    }

    /// <summary>Every charge line of a month: organisation, plan, metric, quantity, allowance, rate and amount.</summary>
    [HttpGet("statements/csv")]
    public async Task<IActionResult> Csv([FromQuery] string month, CancellationToken ct)
    {
        if (!ParseMonth(month, out var start)) return BadRequest(new { message = "Month is YYYY-MM." });
        var rows = await _db.UsageStatements.AsNoTracking().Where(s => s.PeriodStart == start).OrderBy(s => s.CompanyName).ToListAsync(ct);
        var inv = CultureInfo.InvariantCulture;
        static string Q(string? s) => s == null ? "" : s.Contains(',') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        var sb = new StringBuilder("month,company_id,organisation,plan,currency,item,quantity,included,billable,price,per,unit,amount,statement_subtotal,statement_discount,statement_total\n");
        foreach (var r in rows)
        {
            var lines = JsonSerializer.Deserialize<List<BillingService.Line>>(r.LinesJson, Json) ?? new();
            if (lines.Count == 0) lines.Add(new BillingService.Line { Label = "No plan", Metric = "none" });
            foreach (var l in lines)
                sb.AppendLine(string.Join(",", start.ToString("yyyy-MM", inv), r.CompanyId.ToString(inv), Q(r.CompanyName), Q(r.PlanName), r.Currency, Q(l.Label),
                    l.Quantity.ToString("0.###", inv), l.Included.ToString("0.###", inv), l.Billable.ToString("0.###", inv), l.Price.ToString("0.####", inv),
                    l.Per.ToString("0.###", inv), Q(l.Unit), l.Amount.ToString("0.00", inv), r.Subtotal.ToString("0.00", inv), r.Discount.ToString("0.00", inv), r.Total.ToString("0.00", inv)));
            if (_agentSpend == null) continue;
            // AI agents: quantity is the recorded AI cost in USD, amount 0 because it is already charged above
            foreach (var a in await _agentSpend.StatementAsync(r.CompanyId, start))
            {
                // a name is user text: never let a spreadsheet read it as a formula
                var name = a.Name.Length > 0 && "=+-@".Contains(a.Name[0]) ? "'" + a.Name : a.Name;
                sb.AppendLine(string.Join(",", start.ToString("yyyy-MM", inv), r.CompanyId.ToString(inv), Q(r.CompanyName), Q(r.PlanName), r.Currency, Q("AI agents: " + name),
                    a.CostUsd.ToString("0.####", inv), "0", "0", "0", "1", "USD of AI cost", "0.00", r.Subtotal.ToString("0.00", inv), r.Discount.ToString("0.00", inv), r.Total.ToString("0.00", inv)));
            }
        }
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"statements-{start:yyyy-MM}.csv");
    }
}
