using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.AiModels;

/// <summary>One line of the AI usage page. Cost is null when no request in the group has a known cost: that is "unknown", never 0.</summary>
public sealed record AiUsageLine(string Key, string Label, int Requests, long Tokens, decimal? Cost, int UnknownCost);

public sealed record AiUsageReport(DateTime From, DateTime To, AiUsageLine Total, Dictionary<string, List<AiUsageLine>> Breakdowns);

public sealed class AiUsageReportException(string message) : Exception(message);

/// <summary>
/// AI spend and tokens for a period, by model, feature, person and agent, from the existing usage records. A record's cost is
/// what was recorded, else the catalog price; with neither it is unknown and is counted, never added as 0.
/// Every breakdown adds up to the total: a record is always in exactly one line of each.
/// </summary>
public sealed class AiUsageReportService
{
    public static readonly string[] Groups = { "model", "feature", "person", "agent" };
    public const int MaxDays = 366;
    private const string Others = "(not by an agent)", NoOne = "(no signed-in user)", AgentsAsPeople = "(AI agents: see By agent)", PeopleAsAgents = "(people: see By person)";

    private readonly AppDbContext _db;
    private readonly AgentSpend _price;

    public AiUsageReportService(AppDbContext db, AgentSpend price) { _db = db; _price = price; }

    /// <summary>The default period: the last 30 days up to today (UTC), today included.</summary>
    public static (DateTime From, DateTime To) Default() => (DateTime.UtcNow.Date.AddDays(-29), DateTime.UtcNow.Date);

    /// <param name="from">first day (UTC)</param><param name="to">last day (UTC), included</param>
    public async Task<AiUsageReport> ReportAsync(long companyId, DateTime from, DateTime to, CancellationToken ct = default)
    {
        from = from.Date; to = to.Date;
        if (to < from) throw new AiUsageReportException("The end of the period is before its start.");
        if ((to - from).TotalDays >= MaxDays) throw new AiUsageReportException($"Choose a period of at most {MaxDays} days.");
        var start = DateTime.SpecifyKind(from, DateTimeKind.Utc);
        var end = DateTime.SpecifyKind(to.AddDays(1), DateTimeKind.Utc);
        var rows = await _db.AiUsageRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.CreatedAt >= start && r.CreatedAt < end)
            .Select(r => new { r.UserId, r.ModelId, r.ProviderId, r.ComponentId, r.ComponentName, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.TotalTokens, r.EstimatedTotalCost })
            .ToListAsync(ct);
        var ids = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

        var items = rows.Select(r =>
        {
            users.TryGetValue(r.UserId ?? -1, out var user);
            var isAgent = user != null && AgentRules.IsAgent(user);
            var tokens = r.TotalTokens > 0 ? r.TotalTokens : r.InputTokens + r.OutputTokens;
            return (Row: r, Tokens: (long)tokens, Cost: _price.PriceOrNull(r.ProviderId, r.ModelId, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.EstimatedTotalCost),
                User: user, IsAgent: isAgent);
        }).ToList();

        AiUsageLine Line(string key, string label, IEnumerable<(decimal? Cost, long Tokens)> g)
        {
            var list = g.ToList();
            var known = list.Where(x => x.Cost != null).ToList();
            return new AiUsageLine(key, label, list.Count, list.Sum(x => x.Tokens), known.Count == 0 && list.Count > 0 ? null : known.Sum(x => x.Cost!.Value), list.Count - known.Count);
        }
        var breakdowns = new Dictionary<string, List<AiUsageLine>>
        {
            ["model"] = items.GroupBy(i => string.IsNullOrWhiteSpace(i.Row.ModelId) ? "(unknown model)" : i.Row.ModelId)
                .Select(g => Line(g.Key, g.Key, g.Select(x => (x.Cost, x.Tokens)))).ToList(),
            ["feature"] = items.GroupBy(i => i.Row.ComponentName ?? i.Row.ComponentId ?? "(no feature)")
                .Select(g => Line(g.Key, g.Key, g.Select(x => (x.Cost, x.Tokens)))).ToList(),
            ["person"] = items.GroupBy(i => i.User == null ? K("none", NoOne) : i.IsAgent ? K("agents", AgentsAsPeople) : K(i.User.Id.ToString(), i.User.Name))
                .Select(g => Line(g.Key.Key, g.Key.Label, g.Select(x => (x.Cost, x.Tokens)))).ToList(),
            ["agent"] = items.GroupBy(i => i.IsAgent ? K(i.User!.Id.ToString(), AgentRules.Split(i.User.Name).ShortName) : K("people", i.User == null ? Others : PeopleAsAgents))
                .Select(g => Line(g.Key.Key, g.Key.Label, g.Select(x => (x.Cost, x.Tokens)))).ToList(),
        };
        foreach (var k in breakdowns.Keys.ToList())
            breakdowns[k] = breakdowns[k].OrderByDescending(l => l.Cost ?? 0).ThenByDescending(l => l.Tokens).ThenBy(l => l.Label, StringComparer.OrdinalIgnoreCase).ToList();
        return new AiUsageReport(start, DateTime.SpecifyKind(to, DateTimeKind.Utc), Line("total", "Total", items.Select(x => (x.Cost, x.Tokens))), breakdowns);
    }

    private static (string Key, string Label) K(string key, string label) => (key, label);

    private static string Csv(string s)
    {
        // a cell that starts with = + - @ would run as a formula in a spreadsheet
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        return s.Contains('"') || s.Contains(',') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    /// <summary>The rows of one breakdown for the period, as on screen. Unknown cost reads "unknown".</summary>
    public static string ToCsv(AiUsageReport report, string group)
    {
        var sb = new StringBuilder();
        sb.Append("Period,").Append(report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(" to ").Append(report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('\n');
        sb.Append(Csv(char.ToUpperInvariant(group[0]) + group[1..])).Append(",Requests,Tokens,Cost USD,Requests with unknown cost\n");
        void Row(AiUsageLine l) => sb.Append(Csv(l.Label)).Append(',').Append(l.Requests).Append(',').Append(l.Tokens).Append(',')
            .Append(l.Cost is decimal c ? c.ToString("0.0000", CultureInfo.InvariantCulture) : "unknown").Append(',').Append(l.UnknownCost).Append('\n');
        foreach (var l in report.Breakdowns[group]) Row(l);
        Row(report.Total);
        return sb.ToString();
    }
}
