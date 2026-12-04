using System.Linq;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Jobs
{
    public class JobCompound : OperationBase
    {
        private Schedule? _schedule;
        /// <summary>The single schedule older readers use: set, or the first active (else first) of <see cref="Schedules"/></summary>
        public Schedule? Schedule
        {
            get => _schedule ?? Schedules?.FirstOrDefault(s => s.Paused != true && !string.IsNullOrWhiteSpace(s.Cron)) ?? Schedules?.FirstOrDefault();
            set => _schedule = value;
        }
        /// <summary>Every schedule (each with its own paused flag)</summary>
        public System.Collections.Generic.List<Schedule>? Schedules { get; set; }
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