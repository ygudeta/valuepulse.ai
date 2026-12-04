namespace ValuePulse.Backend.Models.API.Jobs
{
    public class JobRunPayload
    {
        public string? Name { get; set; }
        public string? Note { get; set; }
        public Schedule? Schedule { get; set; }
        public System.Collections.Generic.List<Schedule>? Schedules { get; set; }
    }
}