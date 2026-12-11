namespace ValuePulse.Backend.API.ControllerModels
{
    public class TriggerJobRequest
    {
        public string connectionId { get; set; }
    }

    public class TriggerConnectionRequest
    {
        public long connectionId { get; set; }
    }

    // Add request models for other job types:
    // public class DataValidityCheckRequest : BaseJobRequest { ... }
    // public class OtherJobTypeRequest : BaseJobRequest { ... }

}
