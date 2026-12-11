namespace ValuePulse.Backend.Models.API.Jobs
{
    public class JobUpdatePayload
    {
        public Schedule? Schedule { get; set; }
        public System.Collections.Generic.List<Schedule>? Schedules { get; set; }
    }
}