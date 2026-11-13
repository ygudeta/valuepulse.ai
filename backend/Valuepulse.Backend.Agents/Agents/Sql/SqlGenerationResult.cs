using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Agents.Sql
{

    public class SqlGenerationResult
    {
        [JsonPropertyName("sql")]
        public string Sql { get; set; }
        public string Explanation { get; set; }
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




}
