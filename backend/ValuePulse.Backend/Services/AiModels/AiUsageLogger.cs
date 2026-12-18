using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.AiModels;

public sealed class AiUsageLogger : IAiUsageLogger
{
    // Own scope per write: usage is logged from parallel LLM calls, and SaveChanges on the request's context
    // would also flush whatever else that request had pending.
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<AiUsageLogger> _logger;

    private readonly IAiCallerContext? _caller;

    public AiUsageLogger(IServiceScopeFactory scopes, ILogger<AiUsageLogger> logger, IAiCallerContext? caller = null)
    {
        _caller = caller;
        _scopes = scopes;
        _logger = logger;
    }

    public async Task LogAsync(AiUsageLogEntry entry, CancellationToken cancellationToken = default)
    {
        if (entry.Context.CompanyId is not > 0)
            return;

        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AiUsageRecords.Add(new AiUsageRecordDb
            {
                CompanyId = entry.Context.CompanyId.Value,
                // a call that doesn't say who it is for still counts against the signed-in account (agent budgets)
                UserId = entry.Context.UserId ?? await AgentCallerAsync(db, _caller?.UserId),
                SessionId = entry.Context.SessionId,
                ThreadId = entry.Context.ThreadId,
                ComponentId = entry.Context.ComponentId,
                ComponentName = entry.Context.ComponentName,
                TierKey = entry.Context.TierKey,
                ProviderId = entry.Context.ProviderId ?? "",
                ModelId = entry.Context.ModelId ?? "",
                InputTokens = entry.Usage.InputTokens,
                OutputTokens = entry.Usage.OutputTokens,
                ReasoningTokens = entry.Usage.ReasoningTokens,
                CacheReadTokens = entry.Usage.CacheReadTokens,
                CacheWriteTokens = entry.Usage.CacheWriteTokens,
                TotalTokens = entry.Usage.TotalTokens,
                LatencyMs = entry.LatencyMs,
                Succeeded = entry.Succeeded,
                ErrorCode = entry.ErrorCode,
                IsEstimated = entry.Usage.IsEstimated,
                CreatedAt = DateTime.UtcNow
            });

            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist AI usage record.");
        }
    }

    /// <summary>A call that names nobody counts against the signed-in agent (its budget), never against a person.</summary>
    private static async Task<long?> AgentCallerAsync(AppDbContext db, long? userId)
    {
        if (userId is not long id) return null;
        var user = await db.Users.FindAsync(id);
        return user != null && Services.Auth.AgentRules.IsAgent(user) ? id : null;
    }
}
