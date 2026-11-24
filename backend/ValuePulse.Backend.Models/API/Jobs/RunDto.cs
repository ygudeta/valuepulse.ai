namespace ValuePulse.Backend.Models.API.Jobs
{
    public class RunDto : OperationBase
    {
        public string Job { get; set; }
        public Schedule Schedule { get; set; }
        public string Launch { get; set; } = "manual";
        public List<TaskDto> Tasks { get; set; } = new();
    }
}