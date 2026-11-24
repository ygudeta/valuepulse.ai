using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Agents.Sql
{

    public class SqlGenerationResult
    {
        [JsonPropertyName("sql")]
        public string Sql { get; set; }
        public string Explanation { get; set; }

        // ---- Explorer SQL assistant: a structured explanation for people, not a reasoning log ----
        /// <summary>What the query returns, in a few words ("Top 3 brands per region, 1997").</summary>
        public string? Headline { get; set; }
        /// <summary>One or two plain sentences: what question the result answers.</summary>
        public string? Summary { get; set; }
        /// <summary>How the query works, in order (filter, join, aggregate, rank…).</summary>
        public List<string>? Steps { get; set; }
        /// <summary>Tables used and why.</summary>
        public List<SqlTableUse>? Tables { get; set; }
        /// <summary>How ambiguous parts of the request were interpreted.</summary>
        public List<string>? Assumptions { get; set; }
        /// <summary>What was corrected, when the request was to fix or change existing SQL.</summary>
        public List<string>? Fixes { get; set; }
        /// <summary>Natural next questions.</summary>
        public List<string>? Followups { get; set; }
        /// <summary>Names of the KPIs and glossary terms from the business context that the SQL follows.</summary>
        public List<string>? BusinessTerms { get; set; }
        [JsonPropertyName("answer_basis")]
        public Valuepulse.Backend.Agents.Pipeline.AnswerBasis? AnswerBasis { get; set; }
        public string QueryCategory { get; set; }
        public string PromptUsed { get; set; }
        public QueryModel QueryResult { get; set; }
        public List<QueryModel> QueryResultList { get; set; }
        [JsonPropertyName("recommendedChartType")]
        public string RecommendedChartType { get; set; }
        [JsonPropertyName("suggestionTitle")]
        public string SuggestionTitle { get; set; }
    }





    public class SqlTableUse
    {
        public string? Name { get; set; }
        public string? Why { get; set; }
    }
}
