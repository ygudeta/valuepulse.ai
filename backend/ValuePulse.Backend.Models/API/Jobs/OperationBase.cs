namespace ValuePulse.Backend.Models.API.Jobs
{
    public abstract class OperationBase
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Note { get; set; }
        public string Status { get; set; } // queued, started, failed, completed
        public DateTime Created { get; set; }
        public DateTime? Started { get; set; }
        public DateTime? Finished { get; set; }
        public long? Duration { get; set; } // In Milliseconds
    }
}