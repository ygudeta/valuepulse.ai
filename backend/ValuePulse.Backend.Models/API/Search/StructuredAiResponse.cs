using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Search
{
 
    public class StructuredAiResponse
    {
        [JsonPropertyName("answer")]
        public string Answer { get; set; } = string.Empty;

        [JsonPropertyName("sections")]
        public List<ContentSection> Sections { get; set; } = new();

        [JsonPropertyName("sources")]
        public List<SourceReference> Sources { get; set; } = new();

        [JsonPropertyName("suggestedFollowUp")]
        public List<string> SuggestedFollowUp { get; set; } = new();
    }
}
