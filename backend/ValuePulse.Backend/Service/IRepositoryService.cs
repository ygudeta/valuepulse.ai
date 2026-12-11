using ValuePulse.Backend.Models.API.Base;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Query;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.API.Service;

/// <summary>Optional contract for repository/catalog operations (implementation: <see cref="RepositoryService"/>).</summary>
public interface IRepositoryService
{
    /// <param name="connectionIds">the caller's company connections: only their tables are listed</param>
    Task<CollectionApiResponse<RepositoryBase>> GetRepositoryCatalogAsync(Query? query, RepositoryFilter? filter, bool deep, IReadOnlyCollection<string> connectionIds);
    Task<IEnumerable<RepositoryBase>> GetRepositoryListAsync(string from, string entityId, int? deep, bool items, bool definitions);
    Task<RepositoryBase?> GetRepositoryDetailsAsync(string entityId);
    Task<RepositoryBase?> GetRepositoryLightAsync(string entityId);
    Task<RepositoryBase?> GenerateAiSuggestionsAsync(string tableId);
    Task<Lineage?> GetRepositoryLineageAsync(string entityId, string? filter = null);
    Task<Lineage> GetLineageByJobIdAsync(string jobId, string? filter = null);
    Task<Lineage> GetRepositoryDeepLineageAsync(string id, int depth);
    Task<RepositoryQueryResponse> ExecuteQueryAsync(string entityId, QueryRequestModel payload);
    Task<string> GenerateBusinessGlossaryAsync(string tableId);
    Task<string> GenerateProduct360GlossaryAsync(string productName, List<string> tableIds);
}
