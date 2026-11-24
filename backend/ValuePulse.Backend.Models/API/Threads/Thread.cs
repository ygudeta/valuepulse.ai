using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.API.Hubs.Mapper;

namespace ValuePulse.Backend.Models.API.Threads
{
    public class Thread
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public string Note { get; set; }
        public DateTime Created { get; set; }
        public UserLight Owner { get; set; }
        public CompanyLight Company { get; set; }
        public Counts Counts { get; set; }
        public List<Conversation> Conversations { get; set; }
        /// <summary>the signed-in user owns it (others see a shared, read-only copy until they ask further)</summary>
        public bool Mine { get; set; }
        public bool LinkShared { get; set; }
        public int SharedCount { get; set; }
    }

    public class Counts
    {
        public int Conversations { get; set; }
        public int Prompts { get; set; }
        public int Answers { get; set; }
    }

    public class Conversation
    {
        public Conversation()
        {
            Modalities = new List<Modality>();
            Chunks = new List<FormatCompoundBaseDto>();
        }

        [JsonPropertyName("id")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Id { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("html")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Html { get; set; }

        [JsonPropertyName("shadow")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Shadow { get; set; }

        [JsonPropertyName("hidden")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Hidden { get; set; }

        [JsonPropertyName("owner")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public UserLight Owner { get; set; }

        [JsonPropertyName("created")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DateTime? Created { get; set; }

        [JsonPropertyName("modalities")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<Modality> Modalities { get; set; }

        [JsonPropertyName("chunks")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<FormatCompoundBaseDto> Chunks { get; set; }

        /// <summary>where PulseIQ's supervisor sent the question (Auto mode): the agents asked and why</summary>
        [JsonPropertyName("route")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ConversationRoute Route { get; set; }

        /// <summary>the saved thread this answer belongs to (so the client can list it and continue it)</summary>
        [JsonPropertyName("thread")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string ThreadId { get; set; }
    }

    public class ConversationRoute
    {
        /// <summary>product | enterprise | web; more than one = broadcast</summary>
        [JsonPropertyName("targets")]
        public List<string> Targets { get; set; } = new();

        [JsonPropertyName("product")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public RouteProduct Product { get; set; }

        [JsonPropertyName("reason")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Reason { get; set; }
    }

    public class RouteProduct
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }
        [JsonPropertyName("name")]
        public string Name { get; set; }
    }

    public class Modality
    {
        public string MessageId { get; set; }
        public string ResultId { get; set; }
        public string Type { get; set; }
        public string Title { get; set; }

        [JsonPropertyName("data")]
        public object Data { get; set; }

        public string Style { get; set; }
        public string Class { get; set; }
    }

    public class ButtonData
    {
        public string Html { get; set; }
        public string Type { get; set; }
    }

    public class TableData
    {
        public List<string> Columns { get; set; }
        public List<List<string>> Rows { get; set; }
    }

    public class DiskData
    {
        public string Letter { get; set; }
        public string Name { get; set; }
        public Usage Capacity { get; set; }
        public Usage Used { get; set; }
    }

    public class Usage
    {
        public int Value { get; set; }
        public string Text { get; set; }
    }

    public class ListData
    {
        public string Html { get; set; }
        public string Type { get; set; }
        public List<ListData> Children { get; set; }
    }

    public class ChartData
    {
        public string Preset { get; set; }
        public List<Series> Series { get; set; }
        public List<string> Categories { get; set; }
    }

    public class Series
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public List<double> Data { get; set; }
    }
}