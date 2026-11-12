using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.ControllerModels
{
    // 1. Interfaces for Job Logic

    // Base interface for all job logic implementations
    public interface IJobLogic<TRequest>
    {
        // Execute the job logic asynchronously
        // TRequest is the specific request model for this job type
        Task ExecuteAsync(TRequest request);
    }

    // Specific interface for Metadata Extraction Job Logic
    public interface IMetadataExtractionLogic : IJobLogic<MetadataExtractionRequest> { }

    // Specific interface for Efficiency Check Job Logic
    public interface IEfficiencyCheckLogic : IJobLogic<EfficiencyCheckRequest> { }

    // Add interfaces for other job types as needed:
    // public interface IDataValidityCheckLogic : IJobLogic<DataValidityCheckRequest> { }
    // public interface IOtherJobTypeLogic : IJobLogic<OtherJobTypeRequest> { }


    // 2. Request Models for Job Parameters

    // Base request model (optional, but can be useful for common fields)
    public abstract class BaseJobRequest
    {
        // Optional: Add common fields like a unique ID from the caller (e.g., Airflow DAG Run ID)
        public string? CallerJobId { get; set; }
    }

    // Request model for Metadata Extraction Job
    public class MetadataExtractionRequest : BaseJobRequest
    {
        public long ConnectionId { get; set; }
        public string Platform { get; set; }
    }

    public class ConnectionCheckRequest : BaseJobRequest
    {

        public ConnectionPost Connection { get; set; }
        public string Platform { get; set; }
    }

    // Request model for Efficiency Check Job
    public class EfficiencyCheckRequest : BaseJobRequest
    {
        // Example parameters for efficiency check
        public string TableId { get; set; } // ID of the table to check
        public int MinRowThreshold { get; set; } // Minimum rows expected
        public double MaxFragmentationPercentage { get; set; } // Max allowed fragmentation
    }

    // Add request models for other job types:
    // public class DataValidityCheckRequest : BaseJobRequest { ... }
    // public class OtherJobTypeRequest : BaseJobRequest { ... }

}
