using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;
using Valuepulse.Backend.Agents.Tools.Helpers;

namespace ValuePulse.Backend.API.Service
{
    public interface IOntologyGenerationService
    {
        Task GenerateAndPersistOntologyAsync(string productId, List<string> repositoryIds);
    }

    public class OntologyGenerationService : IOntologyGenerationService
    {
        private readonly IOntologyAgent _ontologyAgent;
        private readonly OntologyPersistService _persistService;
        private readonly ValuePulse.Backend.Repository.Graph.ArangoGraphService _arango;
        private readonly ILogger<OntologyGenerationService> _logger;

        public OntologyGenerationService(
            IOntologyAgent ontologyAgent,
            OntologyPersistService persistService,
            ValuePulse.Backend.Repository.Graph.ArangoGraphService arango,
            ILogger<OntologyGenerationService> logger)
        {
            _arango = arango;
            _ontologyAgent = ontologyAgent;
            _persistService = persistService;
            _logger = logger;
        }

        public async Task GenerateAndPersistOntologyAsync(string productId, List<string> repositoryIds)
        {
            _logger.LogInformation("Building Ontology for Product {ProductId}...", productId);

            // Never overwrite human work: once people have edited, reviewed or certified the ontology,
            // re-running discovery keeps it (proposing changes instead is a later phase).
            var existing = await _arango.GetOntologyByProductIdAsync(productId);
            if (existing != null && (existing.Version > 1 || existing.Certification?.Status == "certified"))
            {
                _logger.LogWarning(
                    "Ontology for Product {ProductId} has human edits/reviews (version {Version}, {Status}); keeping it and skipping the AI regeneration.",
                    productId, existing.Version, existing.Certification?.Status ?? "draft");
                return;
            }

            var result = await _ontologyAgent.ExecuteAsync(productId, repositoryIds);

            if (result.Concepts == null || result.Concepts.Count < 2)
            {
                _logger.LogWarning("Ontology for Product {ProductId} has fewer than 2 entities. Skipping persist.", productId);
                return;
            }

            if (!result.Relationships.Any())
            {
                _logger.LogWarning("Ontology for Product {ProductId} has no relationships. Skipping persist.", productId);
                return;
            }

            // the AI run takes minutes: re-check that nobody imported, edited or certified an ontology meanwhile
            var now = await _arango.GetOntologyByProductIdAsync(productId);
            if (now != null && (now.Version > 1 || now.Certification?.Status == "certified"))
            {
                _logger.LogWarning("Ontology for Product {ProductId} was built or edited by a person while the AI ran (version {Version}); keeping it.",
                    productId, now.Version);
                return;
            }

            await _persistService.PersistLegacyBlobAsync(productId, result);
            await _persistService.PersistGraphNodesAsync(productId, result);

            _logger.LogInformation(
                "Ontology persisted for Product {ProductId}. Entities: {EntityCount} | Types: {TypeCount} | Relations: {RelCount}",
                productId, result.Concepts.Count, result.TypeColors.Count, result.Relationships.Count);
        }
    }
}
