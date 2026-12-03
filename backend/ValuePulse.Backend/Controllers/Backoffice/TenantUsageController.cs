using System.Data.Common;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.API.Services.Backoffice;
using TenantUsage = ValuePulse.Backend.API.Services.Backoffice.TenantUsageService.TenantUsage;

namespace ValuePulse.Backend.API.Controllers.Backoffice;

/// <summary>
/// Provider view across every tenant (back-office administrators only): what each organisation has (people,
/// integrations, connections by platform, connected apps, data products, dashboards, saved queries, scenarios, files and
/// storage) and what it used in a period (active people, query runs and rows, chat questions, MCP and API calls, AI
/// requests, tokens and estimated cost). The CSV is one row per tenant for the period: the basis for chargeback.
/// AI cost is the recorded cost, or tokens × the model catalogue's list price when none was recorded.
/// </summary>
[ApiController]
[Route("bo/usage")]
[Authorize(Policy = "BackofficeAdmin")]
public sealed class TenantUsageController : ControllerBase
{
    private readonly TenantUsageService _usage;
    private readonly BillingService _billing;

    public TenantUsageController(TenantUsageService usage, BillingService billing)
    {
        _usage = usage;
        _billing = billing;
    }

    private (DateTime From, DateTime To) Period(DateTime? from, DateTime? to)
    {
        var now = DateTime.UtcNow;
        var f = from?.ToUniversalTime() ?? new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var t = to?.ToUniversalTime() ?? now;
        if (t <= f) t = f.AddDays(1);
        return (DateTime.SpecifyKind(f, DateTimeKind.Utc), DateTime.SpecifyKind(t, DateTimeKind.Utc));
    }

    /// <summary>Every tenant with its inventory and its usage in [from, to) (default: this month so far), plus totals.</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
    {
        var (f, t) = Period(from, to);
        var rows = await _usage.CollectAsync(f, t, ct);
        var total = new TenantUsage { Name = "All tenants" };
        foreach (var r in rows)
        {
            total.People += r.People; total.Integrations += r.Integrations; total.Connections += r.Connections; total.ConnectedApps += r.ConnectedApps;
            total.DataProducts += r.DataProducts; total.Products360 += r.Products360; total.Dashboards += r.Dashboards; total.SavedQueries += r.SavedQueries;
            total.Scenarios += r.Scenarios; total.Files += r.Files; total.StorageBytes += r.StorageBytes; total.ActivePeople += r.ActivePeople;
            total.QueryRuns += r.QueryRuns; total.RowsReturned += r.RowsReturned; total.ChatQuestions += r.ChatQuestions; total.McpCalls += r.McpCalls;
            total.ApiCalls += r.ApiCalls; total.AiRequests += r.AiRequests; total.AiTokens += r.AiTokens; total.AiCost += r.AiCost;
            foreach (var (k, v) in r.ConnectionsByPlatform) total.ConnectionsByPlatform[k] = total.ConnectionsByPlatform.GetValueOrDefault(k) + v;
            if (r.LastActive > total.LastActive || total.LastActive == null) total.LastActive = r.LastActive;
        }
        // charges for the period on each organisation's plan (an estimate: the month's statement is what's billed)
        var assigned = await _billing.AssignmentsAsync(ct);
        var charges = rows.ToDictionary(r => r.CompanyId.ToString(), r =>
        {
            var (plan, discount) = assigned.TryGetValue(r.CompanyId, out var a) ? a : (null, 0m);
            var c = BillingService.Price(r, plan, discount);
            return new { plan = c.PlanName, currency = c.Currency, total = c.Total };
        });
        return Ok(new { from = f, to = t, tenants = rows, total, charges });
    }

    /// <summary>One row per tenant for the period, for chargeback (UTF-8 with BOM so spreadsheets read it).</summary>
    [HttpGet("csv")]
    public async Task<IActionResult> Csv([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
    {
        var (f, t) = Period(from, to);
        var rows = await _usage.CollectAsync(f, t, ct);
        var inv = CultureInfo.InvariantCulture;
        static string Q(string? s) => s == null ? "" : s.Contains(',') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        var sb = new StringBuilder();
        sb.AppendLine("period_from,period_to,company_id,organisation,status,people,active_people,integrations,connections,connections_by_platform,connected_apps,data_products,products_360,dashboards,saved_queries,scenarios,files,storage_gb,query_runs,rows_returned,chat_questions,mcp_calls,api_calls,ai_requests,ai_tokens,ai_cost_usd");
        foreach (var r in rows)
            sb.AppendLine(string.Join(",",
                f.ToString("yyyy-MM-dd", inv), t.ToString("yyyy-MM-dd", inv), r.CompanyId.ToString(inv), Q(r.Name), Q(r.Status),
                r.People, r.ActivePeople, r.Integrations, r.Connections, Q(string.Join("; ", r.ConnectionsByPlatform.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value}"))),
                r.ConnectedApps, r.DataProducts, r.Products360, r.Dashboards, r.SavedQueries, r.Scenarios, r.Files,
                (r.StorageBytes / 1_073_741_824d).ToString("0.###", inv), r.QueryRuns, r.RowsReturned, r.ChatQuestions, r.McpCalls, r.ApiCalls,
                r.AiRequests, r.AiTokens, r.AiCost.ToString("0.00", inv)));
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"tenant-usage-{f:yyyy-MM-dd}-to-{t:yyyy-MM-dd}.csv");
    }
}

/// <summary>
/// The back office lists organisations from its own records; tenants created outside it (the first company, sign-up,
/// tests) had none and didn't appear. This links each real company to a back-office record (custodian = its first
/// superadmin, else its first person).
/// </summary>
public static class BackofficeLink
{
    public static async Task EnsureAsync(AppDbContext db, CancellationToken ct)
    {
        var linked = await db.BOCompanies.Where(b => b.RealCompanyId != null).Select(b => b.RealCompanyId!.Value).ToListAsync(ct);
        var missing = await db.Companies.Where(c => !linked.Contains(c.Id)).ToListAsync(ct);
        if (missing.Count == 0) return;
        foreach (var c in missing)
        {
            var people = await db.Users.AsNoTracking().Where(u => u.CompanyId == c.Id && u.Kind == "person" && u.Status != "deleted")
                .Select(u => new { u.Id, u.Name, u.Email, Role = db.Roles.Where(r => r.Id == u.RoleId).Select(r => r.Name).FirstOrDefault() })
                .OrderBy(u => u.Id).ToListAsync(ct);
            var custodian = people.FirstOrDefault(p => (p.Role ?? "").Equals("superadmin", StringComparison.OrdinalIgnoreCase)) ?? people.FirstOrDefault();
            db.BOCompanies.Add(new BOCompany
            {
                Id = Guid.NewGuid(),
                Name = c.Name,
                Email = c.Email ?? custodian?.Email ?? "",
                Phone = c.Phone ?? "",
                Status = string.Equals(c.Status, "disabled", StringComparison.OrdinalIgnoreCase) ? "disabled" : "active",
                Note = c.Note,
                CreatedDate = c.CreatedDate,
                RealCompanyId = c.Id,
                Custodian = new BOCustodian { Name = custodian?.Name ?? "", Email = custodian?.Email ?? "", Phone = "" },
            });
        }
        await db.SaveChangesAsync(ct);
    }
}
