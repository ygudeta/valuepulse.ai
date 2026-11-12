using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic; // Added for HashSet
using System.Linq;
using System.Text.Json;

namespace ValuePulse.Backend.Connectors.Search
{
    public class OpenSearchQueryBuilder
    {
        private readonly ILogger<OpenSearchQueryBuilder> _logger;

        // --- CHANGE START ---
        // Define a set of fields that are mapped directly as "keyword" and should not have a .keyword suffix appended for exact matches.
        private static readonly HashSet<string> DedicatedKeywordFields = new HashSet<string>
        {
            "assetType",
            "companyId"
            // Add other fields here that are of type "keyword" in your mapping
        };
        // --- CHANGE END ---

        public OpenSearchQueryBuilder(ILogger<OpenSearchQueryBuilder> logger)
        {
            _logger = logger;
        }

        public string BuildQuery(StructuredNlpResponse nlpResponse)
        {
            if (nlpResponse == null || string.IsNullOrWhiteSpace(nlpResponse.TargetAsset))
            {
                _logger.LogWarning("Cannot build query from null or empty NLP response.");
                return "{ \"query\": { \"match_none\": {} } }";
            }

            var boolQuery = new JObject();
            var mustClauses = new JArray();
            var filterClauses = new JArray();

            // 1. Set the primary asset type filter using the correct camelCase field name.
            // This will now be handled correctly by the updated BuildClause method.
            filterClauses.Add(BuildClause("assetType", "eq", JsonDocument.Parse($"\"{nlpResponse.TargetAsset}\"").RootElement));

            // 2. Process filters that apply directly to the target asset
            foreach (var filter in nlpResponse.TargetFilters)
            {
                mustClauses.Add(BuildClause(filter.Field, filter.Operator, filter.Value));
            }

            // 3. Process filters on related entities using a NESTED query
            foreach (var relatedCondition in nlpResponse.RelatedConditions)
            {
                string path = relatedCondition.EntityType; // e.g., "table"
                var nestedBoolClauses = new JArray();

                foreach (var filter in relatedCondition.Filters)
                {
                    string fieldNameInNestedQuery = $"{path}.{filter.Field}";
                    nestedBoolClauses.Add(BuildClause(fieldNameInNestedQuery, filter.Operator, filter.Value));
                }

                if (nestedBoolClauses.Any())
                {
                    var nestedQuery = new JObject(
                        new JProperty("nested", new JObject(
                            new JProperty("path", path),
                            new JProperty("query", new JObject(
                                new JProperty("bool", new JObject(
                                    new JProperty("must", nestedBoolClauses)
                                ))
                            ))
                        ))
                    );
                    mustClauses.Add(nestedQuery);
                }
            }

            if (mustClauses.Any())
            {
                boolQuery["must"] = mustClauses;
            }

            if (filterClauses.Any())
            {
                boolQuery["filter"] = filterClauses;
            }

            if (!boolQuery.HasValues)
            {
                return JsonConvert.SerializeObject(new JObject(
                    new JProperty("query", new JObject(new JProperty("match_all", new JObject())))));
            }

            var query = new JObject(
                new JProperty("query", new JObject(
                    new JProperty("bool", boolQuery)
                ))
            );

            return JsonConvert.SerializeObject(query, Formatting.None);
        }

        // --- METHOD ADJUSTED ---
        private JObject BuildClause(string field, string op, JsonElement value)
        {
            string exactMatchField;

            // Determine the correct field for exact matching ('term' or 'terms' query).
            // If the field is in our list of dedicated keywords, use its name directly.
            if (DedicatedKeywordFields.Contains(field))
            {
                exactMatchField = field;
            }
            else // Otherwise, assume it's a text field and append the .keyword sub-field.
            {
                exactMatchField = $"{field}.keyword";
            }

            switch (op.ToLowerInvariant())
            {
                case "eq":
                    return new JObject(new JProperty("term", new JObject(new JProperty(exactMatchField, GetJsonValue(value)))));
                case "in":
                    return new JObject(new JProperty("terms", new JObject(new JProperty(exactMatchField, GetJsonValue(value)))));
                case "like":
                case "contains":
                    // "match" queries for full-text search should always use the base field (e.g., "fullName"), not the keyword sub-field.
                    return new JObject(new JProperty("match", new JObject(new JProperty(field, GetJsonValue(value)))));
                case "gt":
                case "gte":
                case "lt":
                case "lte":
                    // Range queries also typically use the base field.
                    return new JObject(new JProperty("range", new JObject(
                        new JProperty(field, new JObject(new JProperty(op, GetJsonValue(value))))))); // Corrected $"${op}" to just op
                default:
                    _logger.LogWarning("Unsupported operator '{Operator}'. Defaulting to 'term' query.", op);
                    return new JObject(new JProperty("term", new JObject(new JProperty(exactMatchField, GetJsonValue(value)))));
            }
        }
        // --- END OF ADJUSTMENT ---

        private JToken GetJsonValue(JsonElement element)
        {
            return JToken.Parse(element.GetRawText());
        }
    }
}