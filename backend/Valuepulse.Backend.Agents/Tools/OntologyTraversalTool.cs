using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;

namespace Valuepulse.Backend.Agents.Tools
{
    public class OntologyTraversalTool : ITool
    {
        public string Name => "ontology_traversal_tool";
        public string Description => "Traverses the ontology graph from resolved concepts to find related concepts and their mapped tables within N hops.";
        public string GetParametersSchema() => "{ \"concept_ids\": [\"ontology concept document IDs\"], \"max_hops\": 3 }";

        private readonly ArangoGraphService _arangoGraphService;

        public OntologyTraversalTool(ArangoGraphService arangoGraphService)
        {
            _arangoGraphService = arangoGraphService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var conceptIds = new List<string>();

            if (parameters.TryGetValue("concept_ids", out var idsObj) && idsObj is IEnumerable<object> ids)
            {
                conceptIds = ids.Select(x => x?.ToString()).Where(x => !string.IsNullOrEmpty(x)).ToList();
            }
            else if (parameters.TryGetValue("concepts", out var conceptsObj) && conceptsObj is List<OntologyConceptVertex> concepts)
            {
                conceptIds = concepts.Select(c => c.Id).Where(id => !string.IsNullOrEmpty(id)).ToList();
            }

            if (!conceptIds.Any())
                return new List<OntologyTraversalResult>();

            var maxHops = 3;
            if (parameters.TryGetValue("max_hops", out var hopsObj) && hopsObj != null)
            {
                int.TryParse(hopsObj.ToString(), out maxHops);
            }

            var results = await _arangoGraphService.TraverseOntologyAsync(conceptIds, minHops: 1, maxHops: maxHops);
            return results;
        }
    }
}
