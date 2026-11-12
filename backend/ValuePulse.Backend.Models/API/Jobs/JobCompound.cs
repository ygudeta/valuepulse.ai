using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Jobs
{
    public class JobCompound : OperationBase
    {
        public Schedule Schedule { get; set; }
        public string Launch { get; set; } = "manual";
        public JobSource Source { get; set; }
        public List<RunDto> Runs { get; set; } = new();
        public UserLight Owner { get; set; }

        [JsonPropertyName("permissions")]
        public List<GovernancePermissionItemDto> Permissions { get; set; } = new();

        [JsonPropertyName("grants")]
        public List<ResourceGrantDto> Grants { get; set; } = new();
    }

    public class JobSource
    {
        public string From { get; set; } // connection, repository, product
        public object Entity { get; set; } // ConnectionLight, RepositoryBase, etc.
    }
}