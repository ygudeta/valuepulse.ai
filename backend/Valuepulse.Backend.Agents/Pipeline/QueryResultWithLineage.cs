using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Repository.DataQuality;

namespace Valuepulse.Backend.Agents.Pipeline
{
    public class QueryResultWithLineage
    {
        public RichAgentResult QueryResult { get; set; }
        public RepositoryBase Repository { get; set; }

        /// <summary>Per-table quality aggregate; only add a Data Quality tab in the mapper when this is non-null.</summary>
        public RepositoryQuality? QualityInsights { get; set; }

        /// <summary>How the answer was reached (product, assets used, ontology, definitions); adds the Context tab.</summary>
        public ValuePulse.Backend.API.Hubs.Mapper.AnswerContext? AnswerContext { get; set; }
    }

}

 
