using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace Valuepulse.Backend.Agents.Tools
{
    public class ResolvedConcept
    {
        public OntologyConceptVertex Concept { get; set; }
        public double Confidence { get; set; }
        public string MatchedTerm { get; set; }
    }

    public class ConceptResolutionDetail
    {
        public List<ResolvedConcept> ResolvedConcepts { get; set; } = new();
        public bool OutOfDomain { get; set; }
        public bool Ambiguous { get; set; }
        public string Reasoning { get; set; } = "";

        public List<OntologyConceptVertex> ToConceptList() =>
            ResolvedConcepts?.Select(c => c.Concept).ToList() ?? new List<OntologyConceptVertex>();
    }

    // --- LLM Response DTO ---
    public class ConceptResolutionResponse
    {
        [JsonPropertyName("resolved_concepts")]
        public List<ConceptResolutionItem> ResolvedConcepts { get; set; } = new();

        [JsonPropertyName("out_of_domain")]
        public bool OutOfDomain { get; set; }

        [JsonPropertyName("ambiguous")]
        public bool Ambiguous { get; set; }

        [JsonPropertyName("reasoning")]
        public string Reasoning { get; set; } = "";
    }

    public class ConceptResolutionItem
    {
        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("confidence")]
        public double Confidence { get; set; }

        [JsonPropertyName("matched_term")]
        public string MatchedTerm { get; set; }
    }

    public class ConceptResolutionTool : ITool
    {
        public string Name => "concept_resolution_tool";
        public string Description => "Maps natural language terms from the user's query to ontology concepts using LLM semantic understanding. Always returns the closest matches with confidence; flags out-of-domain and ambiguous queries. Falls back to fuzzy matching if LLM fails or no ontology is available.";
        public string GetParametersSchema() => "{ \"user_request\": \"The user's original message.\" }";

        private readonly OpenAIService _openAIService;
        private readonly ILogger<ConceptResolutionTool> _logger;

        public ConceptResolutionTool(OpenAIService openAIService, ILogger<ConceptResolutionTool> logger)
        {
            _openAIService = openAIService;
            _logger = logger;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userRequest = parameters["user_request"].ToString();
            var detail = await ResolveDetailedAsync(userRequest, context.OntologyConcepts);
            return detail.ToConceptList();
        }

        public async Task<List<OntologyConceptVertex>> ResolveAsync(string userMessage, List<OntologyConceptVertex> ontologyConcepts)
        {
            var detail = await ResolveDetailedAsync(userMessage, ontologyConcepts);
            return detail.ToConceptList();
        }

        public async Task<ConceptResolutionDetail> ResolveDetailedAsync(string userMessage, List<OntologyConceptVertex> ontologyConcepts)
        {
            if (string.IsNullOrWhiteSpace(userMessage) || ontologyConcepts == null || !ontologyConcepts.Any())
                return new ConceptResolutionDetail { OutOfDomain = true, Reasoning = "No ontology available." };

            try
            {
                var llmResult = await ResolveViaLlmAsync(userMessage, ontologyConcepts);
                if (llmResult != null)
                {
                    _logger.LogInformation(
                        "LLM concept resolution matched {Count} concepts (out_of_domain={OutOfDomain}, ambiguous={Ambiguous}): {Labels}",
                        llmResult.ResolvedConcepts.Count,
                        llmResult.OutOfDomain,
                        llmResult.Ambiguous,
                        string.Join(", ", llmResult.ResolvedConcepts.Select(c => c.Concept.Label)));
                    return llmResult;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "LLM concept resolution failed, falling back to fuzzy matching");
            }

            var fuzzyResult = ResolveViaFuzzyDetailed(userMessage, ontologyConcepts);
            if (fuzzyResult.ResolvedConcepts.Any())
            {
                _logger.LogInformation("Fuzzy concept resolution matched {Count} concepts: {Labels}",
                    fuzzyResult.ResolvedConcepts.Count,
                    string.Join(", ", fuzzyResult.ResolvedConcepts.Select(c => c.Concept.Label)));
            }
            return fuzzyResult;
        }

        private async Task<ConceptResolutionDetail> ResolveViaLlmAsync(string userMessage, List<OntologyConceptVertex> ontologyConcepts)
        {
            var conceptsList = string.Join("\n", ontologyConcepts.Select(c =>
            {
                var synonyms = (c.Synonyms != null && c.Synonyms.Any())
                    ? $" (also known as: {string.Join(", ", c.Synonyms)})"
                    : "";
                return $"- {c.Label}{synonyms}: {c.Description}";
            }));

            var prompt = $@"You are an ontology concept resolver for a business intelligence system.

Your task: Analyze the user's query and identify which ontology concepts are relevant.
You MUST respond with valid JSON only — no markdown, no explanations outside the JSON.

# Available Ontology Concepts
{conceptsList}

# User Query
""{userMessage}""

# Instructions
1. Read the user query carefully.
2. Identify which business concepts from the ontology are mentioned or implied.
3. Use semantic understanding — synonyms and related terms count (e.g., 'vendor' → 'Supplier', 'client' → 'Customer', 'churn' → 'Attrition').
4. ALWAYS return the closest matches even if the match is loose. Returning a weak match is better than returning nothing — the downstream system needs at least one concept to scope the query.
5. For each match, provide:
   - label: the concept label EXACTLY as listed above
   - confidence: 0.0 to 1.0 (1.0 = perfect match, 0.3 = weak/loose match)
   - matched_term: the word/phrase in the user query that matched
6. Set ""out_of_domain"": true ONLY when the query is genuinely unrelated to any business data (e.g., 'what is the weather', 'tell me a joke'). When in doubt, prefer false and return closest matches.
7. Set ""ambiguous"": true when the query could map to multiple distinct concept sets and disambiguation would help (e.g., 'show performance' could mean sales performance, employee performance, etc.).
8. Do NOT invent concepts that are not in the list above.

# Examples
User query: ""show me total revenue by region""
Output: {{ ""resolved_concepts"": [{{""label"": ""Sales"", ""confidence"": 0.95, ""matched_term"": ""revenue""}}, {{""label"": ""Region"", ""confidence"": 0.9, ""matched_term"": ""region""}}], ""out_of_domain"": false, ""ambiguous"": false, ""reasoning"": ""Revenue maps to Sales, region is a direct dimension match."" }}

User query: ""who are our top vendors by defect count""
Output: {{ ""resolved_concepts"": [{{""label"": ""Supplier"", ""confidence"": 0.9, ""matched_term"": ""vendors""}}, {{""label"": ""Defect"", ""confidence"": 0.95, ""matched_term"": ""defect""}}], ""out_of_domain"": false, ""ambiguous"": false, ""reasoning"": ""'vendors' is a synonym for Supplier."" }}

User query: ""what's the weather like""
Output: {{ ""resolved_concepts"": [], ""out_of_domain"": true, ""ambiguous"": false, ""reasoning"": ""Query is about weather, which is not part of the business ontology."" }}

# Output Format (JSON only)
{{
  ""resolved_concepts"": [{{""label"": ""ConceptLabel"", ""confidence"": 0.9, ""matched_term"": ""user word""}}],
  ""out_of_domain"": false,
  ""ambiguous"": false,
  ""reasoning"": ""Brief explanation""
}}";

            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "concept-resolution-tool", ComponentName = "Concept Resolution Tool", TierKey = "tier2" });

            if (string.IsNullOrWhiteSpace(rawResponse))
                return new ConceptResolutionDetail { OutOfDomain = false, Reasoning = "Empty LLM response." };

            var jsonBlock = ExtractJsonBlock(rawResponse);
            if (string.IsNullOrWhiteSpace(jsonBlock))
                return new ConceptResolutionDetail { OutOfDomain = false, Reasoning = "No JSON in LLM response." };

            ConceptResolutionResponse resolution;
            try
            {
                resolution = JsonSerializer.Deserialize<ConceptResolutionResponse>(jsonBlock, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
            }
            catch
            {
                return new ConceptResolutionDetail { OutOfDomain = false, Reasoning = "JSON parse failed." };
            }

            if (resolution == null)
                return new ConceptResolutionDetail { OutOfDomain = false, Reasoning = "Null deserialization." };

            var labelToConcept = ontologyConcepts.ToDictionary(
                c => c.Label,
                c => c,
                StringComparer.OrdinalIgnoreCase);

            var detail = new ConceptResolutionDetail
            {
                OutOfDomain = resolution.OutOfDomain,
                Ambiguous = resolution.Ambiguous,
                Reasoning = resolution.Reasoning ?? ""
            };

            if (resolution.ResolvedConcepts != null)
            {
                foreach (var item in resolution.ResolvedConcepts)
                {
                    if (item?.Label == null) continue;
                    if (labelToConcept.TryGetValue(item.Label, out var concept))
                    {
                        detail.ResolvedConcepts.Add(new ResolvedConcept
                        {
                            Concept = concept,
                            Confidence = Math.Clamp(item.Confidence, 0.0, 1.0),
                            MatchedTerm = item.MatchedTerm ?? ""
                        });
                    }
                }
            }

            detail.ResolvedConcepts = detail.ResolvedConcepts
                .OrderByDescending(c => c.Confidence)
                .Take(8)
                .ToList();

            return detail;
        }

        private static string ExtractJsonBlock(string rawResponse)
        {
            if (rawResponse.StartsWith("{"))
                return rawResponse;

            var startIdx = rawResponse.IndexOf("{");
            var endIdx = rawResponse.LastIndexOf("}");
            if (startIdx >= 0 && endIdx > startIdx)
            {
                return rawResponse.Substring(startIdx, endIdx - startIdx + 1);
            }

            return rawResponse;
        }

        private static ConceptResolutionDetail ResolveViaFuzzyDetailed(string userMessage, List<OntologyConceptVertex> ontologyConcepts)
        {
            var normalizedMessage = NormalizeForMatching(userMessage);
            var words = normalizedMessage.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

            var matches = new List<(OntologyConceptVertex Concept, int Score)>();

            foreach (var concept in ontologyConcepts)
            {
                var normalizedLabel = NormalizeForMatching(concept.Label);
                var score = CalculateMatchScore(normalizedMessage, words, normalizedLabel);

                if (score > 0)
                {
                    matches.Add((concept, score));
                }
            }

            var detail = new ConceptResolutionDetail();

            if (matches.Any())
            {
                detail.ResolvedConcepts = matches
                    .OrderByDescending(m => m.Score)
                    .Select(m => new ResolvedConcept
                    {
                        Concept = m.Concept,
                        Confidence = Math.Min(m.Score / 100.0, 1.0),
                        MatchedTerm = ""
                    })
                    .Take(8)
                    .ToList();
            }
            else
            {
                detail.OutOfDomain = true;
                detail.Reasoning = "Fuzzy matcher found no concept overlap.";
            }

            return detail;
        }

        private static string NormalizeForMatching(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            return Regex.Replace(input.ToLowerInvariant(), @"[^a-z0-9\s]", " ").Trim();
        }

        private static int CalculateMatchScore(string message, List<string> words, string label)
        {
            var labelWords = label.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (message.Contains(label))
                return 100;

            if (words.Any(w => w == label))
                return 90;

            int score = 0;

            foreach (var labelWord in labelWords)
            {
                if (labelWord.Length < 3) continue;

                if (words.Any(w => w == labelWord))
                    score += 20;
                else if (words.Any(w => w.Contains(labelWord) || labelWord.Contains(w)))
                    score += 10;
            }

            return score;
        }
    }
}
