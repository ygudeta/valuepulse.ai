using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.API.Hubs
{
    public enum IntelligenceAction
    {
        // General Chat & AI
        NaturalLanguageChat,

        // Search
        PerformSearch,

        // Dashboard
        Dashboard_GetSources,
        Dashboard_Generate,

        // Widgets
        Widget_Create,
        Widget_Regenerate,
        Widget_ExecuteRawSql,
        Widget_InitAnalysis,
        Widget_Chat
    }

    public class IntelligenceRequest
    {
        public string RequestId { get; set; } = Guid.NewGuid().ToString(); // Traceability
        public string SessionId { get; set; }
        public string ParentContextId { get; set; } // For branching

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public IntelligenceAction Action { get; set; }

        // The dynamic payload containing specific request data (e.g., BoardRequest, WidgetGenDto)
        public JsonElement Payload { get; set; }
    }

    public class IntelligenceResponse
    {
        public string RequestId { get; set; }
        public bool Success { get; set; }
        public object Data { get; set; } // Conversation, BoardFull, WidgetCommon, etc.
        public string ErrorMessage { get; set; }

        public static IntelligenceResponse Fail(string requestId, string message) =>
            new IntelligenceResponse { RequestId = requestId, Success = false, ErrorMessage = message };

        public static IntelligenceResponse Ok(string requestId, object data) =>
            new IntelligenceResponse { RequestId = requestId, Success = true, Data = data };
    }

    public class IntelligenceTelemetryEvent
    {
        [JsonPropertyName("type")]
        public string EventType { get; set; } // The UI will check if (data.type === 'LayoutPreview')

        [JsonPropertyName("reference")]
        public string RequestId { get; set; }

        [JsonPropertyName("status")]
        public string Status { get; set; }

        [JsonPropertyName("title")]
        public string Message { get; set; }

        [JsonPropertyName("data")]
        public object Data { get; set; }
    }
}
