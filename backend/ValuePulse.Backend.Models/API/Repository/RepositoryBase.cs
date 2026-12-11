using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Resources;
using IdType = System.String;


namespace ValuePulse.Backend.Models.API.Repository
{
    /// <summary>
    /// This is the abstract base class for all repository types. 
    /// It corresponds to TypeData.RepositoryBase and represents TypeData.RepositoryCompound.
    /// The JsonDerivedType attributes are crucial for polymorphic deserialization.
    /// </summary>
    [JsonConverter(typeof(RepositoryBaseConverter))]
    public abstract class RepositoryBase : DataCommon
    {


        [JsonPropertyName("type")]
        public RepositoryType Type { get; set; }

        [JsonPropertyName("path")]
        public string? Path { get; set; }

        [JsonPropertyName("figure")]
        public Figure? Figure { get; set; }

        [JsonPropertyName("platform")]
        public PlatformProfile? Platform { get; set; }

        [JsonPropertyName("items")]
        public List<RepositoryBase>? Items { get; set; }

        [JsonPropertyName("definitions")]
        public List<Definition>? Definitions { get; set; }

        [JsonExtensionData]
        public Dictionary<string, object>? AdditionalData { get; set; }

        [JsonPropertyName("permissions")]
        public List<GovernancePermissionItemDto> Permissions { get; set; } = new();

        [JsonPropertyName("grants")]
        public List<ResourceGrantDto> Grants { get; set; } = new();
    }

    // Ensure your RepositoryType enum has these values, or use a fallback
    public class RepositoryNotebook : RepositoryBase
    {
        public string Url { get; set; }
        public string NotebookId { get; set; }

        public RepositoryNotebook()
        {
            
        }
    }

    public class RepositoryJob : RepositoryBase
    {
        public string Url { get; set; }
        public string JobId { get; set; }
    }

    public class RepositoryPipeline : RepositoryBase
    {
        public string PipelineId { get; set; }
    }

    public class RepositoryDashboard : RepositoryBase
    {
        public string Url { get; set; }
        public string DashboardId { get; set; }
    }

    public class RepositoryQuery : RepositoryBase
    {
        public string QueryId { get; set; }
        public string QueryText { get; set; }
    }
}
