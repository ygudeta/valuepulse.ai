using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using TenantUsage = ValuePulse.Backend.API.Services.Backoffice.TenantUsageService.TenantUsage;

namespace ValuePulse.Backend.API.Services.Backoffice;

/// <summary>
/// Chargeback: price plans (base fee + unit rates with included allowances), each organisation's plan and discount,
/// and monthly statements that freeze the usage, the plan and the charge lines so a past month never changes.
/// </summary>
public sealed class BillingService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly AppDbContext _db;
    private readonly TenantUsageService _usage;
    private readonly ILogger<BillingService> _log;

    public BillingService(AppDbContext db, TenantUsageService usage, ILogger<BillingService> log)
    {
        _db = db;
        _usage = usage;
        _log = log;
    }

    /// <summary>A billable metric: its key on <see cref="TenantUsage"/>, label and default unit size.</summary>
    public sealed record Metric(string Key, string Label, string Unit, decimal DefaultPer, Func<TenantUsage, decimal> Of);

    public static readonly IReadOnlyList<Metric> Metrics = new List<Metric>
    {
        new("people", "People (seats)", "person", 1, u => u.People),
        new("activePeople", "Active people", "active person", 1, u => u.ActivePeople),
        new("integrations", "Integrations", "integration", 1, u => u.Integrations),
        new("connections", "Connections", "connection", 1, u => u.Connections),
        new("connectedApps", "Connected apps", "app", 1, u => u.ConnectedApps),
        new("dataProducts", "Data products", "product", 1, u => u.DataProducts),
        new("products360", "360 products", "360 product", 1, u => u.Products360),
        new("dashboards", "Dashboards", "dashboard", 1, u => u.Dashboards),
        new("scenarios", "DecisionIQ scenarios", "scenario", 1, u => u.Scenarios),
        new("storageGb", "Storage", "GB", 1, u => Math.Round(u.StorageBytes / 1_073_741_824m, 3)),
        new("queryRuns", "Queries run", "queries", 1000, u => u.QueryRuns),
        new("apiCalls", "API calls", "calls", 1000, u => u.ApiCalls),
        new("mcpCalls", "MCP calls", "calls", 1000, u => u.McpCalls),
        new("aiTokens", "AI tokens", "tokens", 1_000_000, u => u.AiTokens),
        new("aiCost", "AI usage (pass-through)", "USD of AI cost", 1, u => u.AiCost),
    };

    public sealed class Rate
    {
        public string Metric { get; set; } = "";
        /// <summary>price per <see cref="Per"/> units (for aiCost: the multiplier, 1.2 = cost + 20%)</summary>
        public decimal Price { get; set; }
        public decimal Per { get; set; } = 1;
        /// <summary>units included in the base fee before charging</summary>
        public decimal Included { get; set; }
    }

    public sealed class Line
    {
        public string Metric { get; set; } = "";
        public string Label { get; set; } = "";
        public decimal Quantity { get; set; }
        public decimal Included { get; set; }
        public decimal Billable { get; set; }
        public decimal Price { get; set; }
        public decimal Per { get; set; } = 1;
        public string Unit { get; set; } = "";
        public decimal Amount { get; set; }
    }

    public sealed class Charges
    {
        public string? PlanName { get; set; }
        public string Currency { get; set; } = "USD";
        public List<Line> Lines { get; set; } = new();
        public decimal Subtotal { get; set; }
        public decimal DiscountPercent { get; set; }
        public decimal Discount { get; set; }
        public decimal Total { get; set; }
    }

    public static List<Rate> RatesOf(BillingPlanDb plan)
    {
        try { return JsonSerializer.Deserialize<List<Rate>>(plan.RatesJson, Json) ?? new(); }
        catch { return new(); }
    }

    /// <summary>What one organisation's usage costs on a plan: base fee, then each rate on what exceeds its allowance.</summary>
    public static Charges Price(TenantUsage u, BillingPlanDb? plan, decimal discountPercent)
    {
        var c = new Charges { PlanName = plan?.Name, Currency = plan?.Currency ?? "USD", DiscountPercent = discountPercent };
        if (plan == null) return c;
        if (plan.BaseFee > 0)
            c.Lines.Add(new Line { Metric = "base", Label = "Base fee", Quantity = 1, Billable = 1, Price = plan.BaseFee, Per = 1, Unit = "month", Amount = plan.BaseFee });
        foreach (var r in RatesOf(plan))
        {
            var m = Metrics.FirstOrDefault(x => x.Key == r.Metric);
            if (m == null || r.Price <= 0) continue;
            var per = r.Per <= 0 ? 1 : r.Per;
            var quantity = m.Of(u);
            var billable = Math.Max(0, quantity - Math.Max(0, r.Included));
            var amount = Math.Round(billable / per * r.Price, 2);
            c.Lines.Add(new Line { Metric = m.Key, Label = m.Label, Quantity = quantity, Included = r.Included, Billable = billable, Price = r.Price, Per = per, Unit = m.Unit, Amount = amount });
        }
        c.Subtotal = c.Lines.Sum(l => l.Amount);
        c.Discount = Math.Round(c.Subtotal * Math.Clamp(discountPercent, 0, 100) / 100m, 2);
        c.Total = c.Subtotal - c.Discount;
        return c;
    }

    /// <summary>Plan and discount per organisation (organisations without a row are unbilled).</summary>
    public async Task<Dictionary<long, (BillingPlanDb? Plan, decimal Discount)>> AssignmentsAsync(CancellationToken ct)
    {
        var plans = await _db.BillingPlans.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        return (await _db.TenantBilling.AsNoTracking().ToListAsync(ct))
            .ToDictionary(t => t.CompanyId, t => (t.PlanId != null && plans.TryGetValue(t.PlanId.Value, out var p) ? p : null, t.DiscountPercent));
    }

    public static DateTime MonthStart(int year, int month) => new(year, month, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Freeze a month for every organisation: usage, plan and charges as they are now. A month that already has a
    /// statement for an organisation is left alone unless <paramref name="replace"/> (re-close by hand).
    /// </summary>
    public async Task<int> CloseMonthAsync(int year, int month, string? by, bool replace, CancellationToken ct)
    {
        var from = MonthStart(year, month);
        var to = from.AddMonths(1);
        if (to > DateTime.UtcNow) return 0; // only months that have ended
        var usage = await _usage.CollectAsync(from, to, ct);
        var assigned = await AssignmentsAsync(ct);
        var existing = await _db.UsageStatements.Where(s => s.PeriodStart == from).ToListAsync(ct);
        var written = 0;
        foreach (var u in usage)
        {
            var have = existing.FirstOrDefault(s => s.CompanyId == u.CompanyId);
            if (have != null && !replace) continue;
            if (have != null) _db.UsageStatements.Remove(have);
            var (plan, discount) = assigned.TryGetValue(u.CompanyId, out var a) ? a : (null, 0m);
            var charges = Price(u, plan, discount);
            _db.UsageStatements.Add(new UsageStatementDb
            {
                Id = Guid.NewGuid(),
                CompanyId = u.CompanyId,
                PeriodStart = from,
                PeriodEnd = to,
                CompanyName = u.Name,
                PlanName = plan?.Name,
                Currency = charges.Currency,
                UsageJson = JsonSerializer.Serialize(u, Json),
                PlanJson = plan == null ? "{}" : JsonSerializer.Serialize(new { plan.Id, plan.Name, plan.Currency, plan.BaseFee, Rates = RatesOf(plan), DiscountPercent = discount }, Json),
                LinesJson = JsonSerializer.Serialize(charges.Lines, Json),
                Subtotal = charges.Subtotal,
                Discount = charges.Discount,
                Total = charges.Total,
                Status = "final",
                CreatedBy = by,
            });
            written++;
        }
        await _db.SaveChangesAsync(ct);
        _log.LogInformation("Billing: closed {Month:yyyy-MM} for {Count} organisation(s)", from, written);
        return written;
    }
}

/// <summary>Hangfire entry point: on the 1st, freeze last month (organisations already closed by hand are kept).</summary>
public static class BillingJobs
{
    public static IServiceProvider? Services { get; set; }

    public static async Task CloseLastMonthAsync()
    {
        if (Services == null) return;
        using var scope = Services.CreateScope();
        var last = DateTime.UtcNow.AddMonths(-1);
        await scope.ServiceProvider.GetRequiredService<BillingService>().CloseMonthAsync(last.Year, last.Month, "monthly job", replace: false, CancellationToken.None);
    }
}
