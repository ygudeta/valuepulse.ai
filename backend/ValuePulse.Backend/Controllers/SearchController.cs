using Microsoft.AspNetCore.Mvc;
using System;
using System.Linq;
using System.Threading.Tasks;
using ValuePulse.Backend.API.Hubs.Mapper; // For Conversation, AgentResponseBuilder
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.API.Threads; // For Conversation model
using ValuePulse.Backend.Models.AI;

namespace ValuePulse.Backend.API.Controllers
{
    [ApiController]
    [Route("[controller]")]
    public class SearchController : ControllerBase
    {
        private readonly AiOrchestratorService _orchestrator;
        private readonly InternalSearchService _internalSearch;
        private readonly ExternalSearchService _externalSearch;
        private readonly SearchResultsHydrator _hydrator;
        private readonly ICurrentUserContext _currentUser;

        public SearchController(
            AiOrchestratorService orchestrator,
            InternalSearchService internalSearch,
            ExternalSearchService externalSearch,
            SearchResultsHydrator hydrator,
            ICurrentUserContext currentUser)
        {
            _orchestrator = orchestrator;
            _internalSearch = internalSearch;
            _externalSearch = externalSearch;
            _hydrator = hydrator;
            _currentUser = currentUser;
        }

        [HttpPost]
        [Route("")]
        public async Task<ActionResult<Conversation>> UniversalSearch([FromBody] SearchRequestPayload payload)
        {
            string q = payload?.Query;

            if (string.IsNullOrWhiteSpace(q))
            {
                return Ok(new Conversation
                {
                    Type = "response",
                    Chunks = new AgentResponseBuilder()
                        .WithHtml("Please enter a valid search query.")
                        .Build()
                });
            }

            try
            {
                long companyId = _currentUser.CompanyId;

                // 1. Route Intent
                var decision = await _orchestrator.RouteQueryAsync(q);

                // 2. Build Response
                var responseBuilder = new AgentResponseBuilder();

                switch (decision.Intent)
                {
                    case SearchIntent.WebSearch:
                        // A. Execute Web Search via Tavily + OpenAI Synthesis
                        // Note: You can pass a schema here if you have a specific product context
                        string optionalSchema = null;
                        var webDocs = await _externalSearch.ExecuteWebSearchAsync(decision.SearchQuery, optionalSchema);

                        if (!webDocs.Any())
                        {
                            responseBuilder.WithHtml("I searched the web but couldn't find relevant information.");
                        }
                        else
                        {
                            responseBuilder.WithHtml($"I found <b>{webDocs.Count}</b> external insights for <b>'{q}'</b>.");

                            // B. Hydrate (The Hydrator fallback will handle these Generic Docs, 
                            // or you can add specific logic for Type == 'WebInsight')
                            var chunks = await _hydrator.HydrateAndFormatAsync(webDocs);
                            responseBuilder.AddChunks(chunks);
                        }
                        break;
                    case SearchIntent.ContextualSearch:
                    case SearchIntent.DirectSearch:

                        // A. Execute raw search (Qdrant)
                        var rawDocs = await _internalSearch.ExecuteInternalSearchAsync(decision, companyId, _currentUser.UserId);

                        if (rawDocs == null || !rawDocs.Any())
                        {
                            responseBuilder.WithHtml($"I couldn't find any results matching <b>'{q}'</b>.");
                        }
                        else
                        {
                            // B. Summary Message
                            responseBuilder.WithHtml($"I found <b>{rawDocs.Count}</b> results for <b>'{q}'</b>.");

                            // C. Hydrate Results (Fetch full Objects + Maps Widgets to Charts)
                            // Now returns List<FormatCompoundBaseDto> to support mixed types
                            var chunks = await _hydrator.HydrateAndFormatAsync(rawDocs);

                            // D. Add all chunks (Records + Charts)
                            responseBuilder.AddChunks(chunks);
                        }
                        break;

                    case SearchIntent.ChitChat:
                        // Simple fallback for conversational queries
                        responseBuilder.WithHtml("I am your Data Assistant. Try searching for 'Revenue KPIs', 'Sales Tables', specific products, or dashboards.");
                        break;

                    default:
                        responseBuilder.WithHtml($"I understand you are looking for <b>'{q}'</b>, but I'm not sure how to route that specific request type yet.");
                        break;
                }

                return Ok(new Conversation
                {
                    Type = "response",
                    Chunks = responseBuilder.Build()
                });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return StatusCode(500, new Conversation
                {
                    Type = "error",
                    Chunks = new AgentResponseBuilder()
                        .WithHtml("An unexpected error occurred during search.")
                        .Build()
                });
            }
        }
    }

    // Simple DTO for the POST body
    public class SearchRequestPayload
    {
        public string Query { get; set; }
    }
}