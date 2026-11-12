using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;

namespace Valuepulse.Backend.Agents.Agents.Metadata
{
    public class MetadataGroundingResult
    {
        public List<string> MatchedTables { get; set; } = new();
        public List<string> MatchedColumns { get; set; } = new();
    }

    public class MetadataGroundingResultNew
    {
        public List<TableEmbeddingDto> RelevantTables { get; set; } = new();
        public List<ColumnVertex> RelevantColumns { get; set; } = new();
        public string SummaryContext { get; set; } = string.Empty;

        public string? NextAgent { get; set; }
    }



}
