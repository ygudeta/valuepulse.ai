using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.BI;

namespace Valuepulse.Backend.Agents.Session
{
    public interface ISessionManager
    {
        Task<OrchestrationContext> GetActiveContextForRequestAsync(UserMessageRequest request, string connectionId); 
        Task FinalizeRequestAsync(OrchestrationContext context, OrchestrationResult result, UserMessageRequest request);
        Task InitializeSessionFromExistingBoardAsync(string sessionId, BoardFull board);
        Task<OrchestrationContext> InitializeRepoContextAsync(string sessionId,string repoId,string? currentSql, string connectionId,SourceRequest source);
        Task UpdateBoardInSessionAsync(string sessionId, BoardFull board);
        Task CacheInitialKpisAsync(string connectionId, IEnumerable<CachedKpi> kpis);
        Task<CachedKpi?> GetCachedKpiAsync(string connectionId, string title);
    }
}
