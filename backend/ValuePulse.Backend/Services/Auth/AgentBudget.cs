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
}

/// <summary>What an agent's AI requests cost, from the company's AI usage records, and whether it may make another.</summary>
public sealed class AgentSpend
{
    private readonly AppDbContext _db;
    private readonly IAgentProfileStore _profiles;
    private readonly AiLocalModelCatalog? _catalog;

    public AgentSpend(AppDbContext db, IAgentProfileStore profiles, AiLocalModelCatalog? catalog = null)
    {
        _db = db;
        _profiles = profiles;
        _catalog = catalog;
    }

    public sealed record Used(decimal Today, decimal Month);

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
            var costs = g.Select(r => (r.CreatedAt, Cost: Price(r.ProviderId, r.ModelId, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.EstimatedTotalCost))).ToList();
            return new Used(costs.Where(c => c.CreatedAt >= today).Sum(c => c.Cost), costs.Sum(c => c.Cost));
        });
    }

    /// <summary>The recorded cost, else the catalog's per-1M prices (as the AI Models page estimates it).</summary>
    private decimal Price(string providerId, string modelId, int input, int output, int cacheRead, decimal recorded)
    {
        if (recorded > 0) return recorded;
        var c = (_catalog?.TryGetModel(providerId, modelId) ?? _catalog?.TryGetModel(modelId))?.Costs;
        if (c == null) return 0;
        var fresh = Math.Max(0, input - cacheRead);
        return ((decimal)fresh * (decimal)c.Input + (decimal)cacheRead * (decimal)(c.Cache ?? c.Input) + (decimal)output * (decimal)c.Output) / 1_000_000m;
    }

    /// <summary>Throws when this account is an agent whose daily budget is used up. People are never affected.</summary>
    public async Task EnsureWithinBudgetAsync(long? userId)
    {
        if (userId is not long id) return;
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        if (user == null || !AgentRules.IsAgent(user)) return;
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
        await scope.ServiceProvider.GetRequiredService<AgentSpend>().EnsureWithinBudgetAsync(_caller.UserId ?? userId);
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
