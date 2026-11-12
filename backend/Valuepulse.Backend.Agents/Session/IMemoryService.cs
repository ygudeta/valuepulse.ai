using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Agents.Sql;

namespace Valuepulse.Backend.Agents.Session
{

    public interface IMemoryService
    {
        Task<UserSessionState> GetStateAsync(string sessionId);
        Task SaveStateAsync(string sessionId, UserSessionState state);
        Task RemoveStateAsync(string sessionId);
        Task CacheInitialKpisAsync(string connectionId, IEnumerable<CachedKpi> kpis);
        Task<CachedKpi?> GetCachedKpiAsync(string connectionId, string title);
    }
     

}
