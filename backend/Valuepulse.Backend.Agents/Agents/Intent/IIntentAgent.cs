using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Valuepulse.Backend.Agents.Agents.Intent
{
    public interface IIntentAgent
    {
        Task<IntentDetectionResult> DetectIntentAsync(string userMessage, string? currentTable = null);
    }

    public class IntentDetectionResult
    {
        [JsonPropertyName("intent")]
        public string Intent { get; set; } = "unknown";
        [JsonPropertyName("confidence")]
        public float Confidence { get; set; } = 0.0f;
        [JsonPropertyName("nextAgent")]
        public string NextAgent { get; set; } = "none";
    }


}
