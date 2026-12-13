using System.Text.Json.Serialization;

namespace ValuePulse.Backend.API.Hubs.Mapper
{
    /// <summary>A governance question answered from the standards graph: results, their chains and the rules used.</summary>
    public class GovernanceAnswer
    {
        /// <summary>impact | kpi | unavailable</summary>
        [JsonPropertyName("kind")] public string Kind { get; set; } = "";
        [JsonPropertyName("headline")] public string Headline { get; set; } = "";
        [JsonPropertyName("whatIf")] public bool WhatIf { get; set; }
        [JsonPropertyName("results")] public List<GovernanceResult> Results { get; set; } = new();
        [JsonPropertyName("rules")] public List<GovernanceRuleText> Rules { get; set; } = new();
        [JsonPropertyName("syncedAt")] public DateTime? SyncedAt { get; set; }
        [JsonPropertyName("reasoner")] public string? Reasoner { get; set; }
        [JsonPropertyName("skipped")] public List<string> Skipped { get; set; } = new();
        [JsonPropertyName("accessLine")] public string? AccessLine { get; set; }
    }

    public class GovernanceResult
    {
        /// <summary>dashboard | report | kpi</summary>
        [JsonPropertyName("kind")] public string Kind { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("url")] public string? Url { get; set; }
        [JsonPropertyName("owner")] public string? Owner { get; set; }
        [JsonPropertyName("chains")] public List<List<GovernanceLink>> Chains { get; set; } = new();
    }

    public class GovernanceLink
    {
        [JsonPropertyName("from")] public string From { get; set; } = "";
        [JsonPropertyName("relation")] public string Relation { get; set; } = "";
        [JsonPropertyName("to")] public string To { get; set; } = "";
        [JsonPropertyName("inferred")] public bool Inferred { get; set; }
        [JsonPropertyName("rule")] public string? Rule { get; set; }
    }

    public class GovernanceRuleText
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("sentence")] public string Sentence { get; set; } = "";
    }

    public class FormatGovernanceDto : FormatCompoundBaseDto
    {
        [JsonPropertyName("data")] public GovernanceAnswer Data { get; set; } = new();
    }
}
