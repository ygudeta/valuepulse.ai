using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Semantic;

namespace ValuePulse.Backend.API.Service
{
    public interface IOntologyGraphExplorerService
    {
        Task<OntologyGraphResponseDto> GetFullGraphAsync(string productId);
        Task<GraphTraverseResponseDto> TraverseAsync(string productId, GraphTraverseRequest request);
        Task<GraphQueryResponseDto> QueryAsync(string productId, string query, int limit = 50);
        Task<ConceptDetailDto> GetConceptDetailAsync(string productId, string conceptKey);
        Task<InvestigationResult> InvestigateAsync(string productId, InvestigationRequest request, CancellationToken ct = default);
        Task<ConceptDataResult> GetInvestigationStepRowsAsync(string productId, string investigationId, int step, int skip = 0, int limit = 50);
        Task<ConceptDataResult> GetConceptDataAsync(string productId, string key, string linkedConcept = null, string item = null, int skip = 0, int limit = 50);
        Task<OntologyItemsGraph> GetConceptGraphAsync(string productId, string key, string query = null, int limitRoot = 10, int limitBranch = 10, bool includeScope = true);
    }
}
