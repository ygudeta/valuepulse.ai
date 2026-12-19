using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>The agent has used its daily budget: no further AI request until 00:00 UTC or a higher budget.</summary>
public sealed class AiBudgetExceededException : Exception
{
    public AiBudgetExceededException(decimal budget)
        : base(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"Daily budget reached: this agent's AI budget is ${budget:0.00} a day. It resets at 00:00 UTC, or an administrator can raise it under Access management → Agents.")) { }

    private AiBudgetExceededException(string message) : base(message) { }

    public static AiBudgetExceededException Monthly(decimal budget) => new(string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"Budget reached: this agent's AI budget is ${budget:0.00} a month. It resets next month, or its owner can ask for more on the agent's page."));

    public static AiBudgetExceededException Company(decimal limit) => new(string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"Monthly agent spend limit reached: this company's agents may use ${limit:0.00} of AI a month. It resets next month, or your provider can raise it."));
}

/// <summary>What an agent's AI requests cost, from the company's AI usage records, and whether it may make another.</summary>
public sealed class AgentSpend
{
    private readonly AppDbContext _db;
    private readonly IAgentProfileStore _profiles;
    private readonly AiLocalModelCatalog? _catalog;

    private readonly IAgentHiringStore? _hiring;

    public AgentSpend(AppDbContext db, IAgentProfileStore profiles, AiLocalModelCatalog? catalog = null, IAgentHiringStore? hiring = null)
    {
        _hiring = hiring;
        _db = db;
        _profiles = profiles;
        _catalog = catalog;
    }

    /// <param name="UnknownToday">requests with neither a recorded cost nor a catalog price: they add 0 here, but are counted</param>
    public sealed record Used(decimal Today, decimal Month, int UnknownToday = 0, int UnknownMonth = 0);

    /// <summary>"none" (no budget), "ok", "warning" from 80 %, "reached" at 100 % (a $0 budget is always reached).</summary>
    public static string State(decimal? budget, decimal today) =>
        budget is not decimal b ? "none" : today >= b ? "reached" : today >= b * 0.8m ? "warning" : "ok";

    /// <summary>Spend per account, today and this calendar month (UTC).</summary>
    public async Task<Dictionary<long, Used>> ForAsync(long companyId, IReadOnlyCollection<long> userIds)
    {
        var today = DateTime.UtcNow.Date;
        var month = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var rows = await _db.AiUsageRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.UserId != null && userIds.Contains(r.UserId.Value) && r.CreatedAt >= month)
            .Select(r => new { UserId = r.UserId!.Value, r.ProviderId, r.ModelId, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.EstimatedTotalCost, r.CreatedAt })
            .ToListAsync();
        return rows.GroupBy(r => r.UserId).ToDictionary(g => g.Key, g =>
        {
            var costs = g.Select(r => (r.CreatedAt, Cost: PriceOrNull(r.ProviderId, r.ModelId, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.EstimatedTotalCost))).ToList();
            return new Used(costs.Where(c => c.CreatedAt >= today).Sum(c => c.Cost ?? 0), costs.Sum(c => c.Cost ?? 0),
                costs.Count(c => c.CreatedAt >= today && c.Cost == null), costs.Count(c => c.Cost == null));
        });
    }

    /// <summary>Tokens and cost the server logged for this account between two moments (what one call used); null when nothing was logged.</summary>
    public async Task<(int Input, int Output, decimal? Cost)?> UsageBetweenAsync(long companyId, long userId, DateTime from, DateTime to)
    {
        var rows = await _db.AiUsageRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.UserId == userId && r.CreatedAt >= from && r.CreatedAt <= to)
            .Select(r => new { r.ProviderId, r.ModelId, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.EstimatedTotalCost })
            .ToListAsync();
        if (rows.Count == 0) return null;
        var cost = rows.Sum(r => Price(r.ProviderId, r.ModelId, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.EstimatedTotalCost));
        return (rows.Sum(r => r.InputTokens), rows.Sum(r => r.OutputTokens), cost > 0 ? cost : null);
    }

    public sealed record StatementRow(string Name, int Requests, decimal CostUsd);

    /// <summary>One row per agent for a statement month: a breakdown of usage already charged, never a new charge.</summary>
    public async Task<List<StatementRow>> StatementAsync(long companyId, DateTime from)
    {
        var agents = await AgentRules.Agents(_db, companyId).AsNoTracking().Select(u => new { u.Id, u.Name, u.CreatedDate }).ToListAsync();
        var ids = agents.Select(a => a.Id).ToList();
        var to = from.AddMonths(1);
        var rows = await _db.AiUsageRecords.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.UserId != null && ids.Contains(r.UserId.Value) && r.CreatedAt >= from && r.CreatedAt < to)
            .Select(r => new { UserId = r.UserId!.Value, r.ProviderId, r.ModelId, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.EstimatedTotalCost })
            .ToListAsync();
        return agents.Where(a => a.CreatedDate < to || rows.Any(r => r.UserId == a.Id)).OrderBy(a => a.Name)
            .Select(a =>
            {
                var mine = rows.Where(r => r.UserId == a.Id).ToList();
                return new StatementRow(a.Name, mine.Count, mine.Sum(r => Price(r.ProviderId, r.ModelId, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.EstimatedTotalCost)));
            }).ToList();
    }

    /// <summary>This month's AI cost of all the company's agents, retired ones included.</summary>
    public async Task<decimal> CompanyMonthAsync(long companyId)
    {
        var ids = await AgentRules.Agents(_db, companyId).Select(u => u.Id).ToListAsync();
        return (await ForAsync(companyId, ids)).Values.Sum(u => u.Month);
    }

    /// <summary>The recorded cost, else the catalog's per-1M prices (as the AI Models page estimates it).</summary>
    private decimal Price(string providerId, string modelId, int input, int output, int cacheRead, decimal recorded) =>
        PriceOrNull(providerId, modelId, input, output, cacheRead, recorded) ?? 0;

    /// <summary>As <see cref="Price"/>, but null when the cost cannot be worked out (no recorded cost, no catalog price, and tokens were used).
    /// A request that used no tokens costs a known 0.</summary>
    public decimal? PriceOrNull(string providerId, string modelId, int input, int output, int cacheRead, decimal recorded)
    {
        if (recorded > 0) return recorded;
        var c = (_catalog?.TryGetModel(providerId, modelId) ?? _catalog?.TryGetModel(modelId))?.Costs;
        if (c == null) return input + output + cacheRead == 0 ? 0 : null;
        var fresh = Math.Max(0, input - cacheRead);
        return ((decimal)fresh * (decimal)c.Input + (decimal)cacheRead * (decimal)(c.Cache ?? c.Input) + (decimal)output * (decimal)c.Output) / 1_000_000m;
    }

    /// <summary>Throws when this account is an agent whose daily budget is used up. People are never affected.</summary>
    public async Task EnsureWithinBudgetAsync(long? userId)
    {
        if (userId is not long id) return;
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        if (user == null || !AgentRules.IsAgent(user)) return;
        // the company's monthly limit covers all its agents together, with or without their own daily budget
        if (_hiring != null && (await _hiring.LimitsAsync(user.CompanyId)).MonthlySpendUsd is decimal limit
            && await CompanyMonthAsync(user.CompanyId) >= limit)
            throw AiBudgetExceededException.Company(limit);
        // the agent's own budget (daily and monthly) wins; until it has one, the profile's daily value is the limit
        var own = await _db.AgentBudgets.AsNoTracking().FirstOrDefaultAsync(b => b.CompanyId == user.CompanyId && b.AgentUserId == id);
        if (own != null)
        {
            if (own.DailyUsd == null && own.MonthlyUsd == null) return;
            var spent = (await ForAsync(user.CompanyId, new[] { id })).GetValueOrDefault(id) ?? new Used(0, 0);
            if (own.DailyUsd is decimal d && State(d, spent.Today) == "reached") throw new AiBudgetExceededException(d);
            if (own.MonthlyUsd is decimal mo && State(mo, spent.Month) == "reached") throw AiBudgetExceededException.Monthly(mo);
            return;
        }
        if ((await _profiles.ForCompanyAsync(user.CompanyId)).GetValueOrDefault(id)?.DailyBudgetUsd is not decimal budget) return;
        var used = (await ForAsync(user.CompanyId, new[] { id })).GetValueOrDefault(id)?.Today ?? 0;
        if (State(budget, used) == "reached") throw new AiBudgetExceededException(budget);
    }
}

/// <summary>Checked before every AI request. Its own scope: model calls run in parallel, a DbContext can't.</summary>
public sealed class AgentAiGate
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IAiCallerContext _caller;

    public AgentAiGate(IServiceScopeFactory scopes, IAiCallerContext caller)
    {
        _scopes = scopes;
        _caller = caller;
    }

    /// <param name="userId">who the call says it is for; the signed-in account wins, so an agent can't spend as someone else</param>
    public async Task CheckAsync(long? userId)
    {
        using var scope = _scopes.CreateScope();
        var who = _caller.UserId ?? userId;
        await scope.ServiceProvider.GetRequiredService<AgentSpend>().EnsureWithinBudgetAsync(who);
        // from 80 % the agent's owner is told once (a warning must never make the AI request itself fail)
        if (who is long id && scope.ServiceProvider.GetService<AgentBudgetService>() is { } budgets)
        {
            try
            {
                var company = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking()
                    .Where(u => u.Id == id && u.Kind == "service").Select(u => (long?)u.CompanyId).FirstOrDefaultAsync();
                if (company is long co) await budgets.WarnIfDueAsync(co, id);
            }
            catch (Exception) { /* the warning is best effort */ }
        }
    }
}

/// <summary>The AI runtime with the agent budget in front of every request. Embeddings are refused at the budget too,
/// though their cost is not recorded, so they don't add to the spend.</summary>
public sealed class BudgetedAiRuntime : IAiRuntimeServiceFactory
{
    private readonly IAiRuntimeServiceFactory _inner;
    private readonly AgentAiGate _gate;

    public BudgetedAiRuntime(IAiRuntimeServiceFactory inner, AgentAiGate gate)
    {
        _inner = inner;
        _gate = gate;
    }

    public async Task<AiChatCompletionResult> CompleteChatAsync(AiChatCompletionRequest request, AiModelRequestContext context, CancellationToken cancellationToken = default)
    {
        await _gate.CheckAsync(context.UserId);
        return await _inner.CompleteChatAsync(request, context, cancellationToken);
    }

    public async Task<IList<float>> GenerateEmbeddingAsync(string text, AiModelRequestContext context, CancellationToken cancellationToken = default)
    {
        await _gate.CheckAsync(context.UserId);
        return await _inner.GenerateEmbeddingAsync(text, context, cancellationToken);
    }
}
