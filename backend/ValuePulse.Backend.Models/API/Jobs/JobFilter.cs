namespace ValuePulse.Backend.Models.API.Jobs
{
    /// <summary>
    /// Query parameters for filtering the jobs list (see GET /jobs).
    /// </summary>
    public class JobFilter
    {
        /// <summary>Logical source: connection, repository, product, board.</summary>
        public List<string>? Source { get; set; }

        /// <summary>Job type enum names (e.g. MetadataExtraction, GlossaryGeneration).</summary>
        public List<string>? JobType { get; set; }

        /// <summary>Job status enum names (e.g. Succeeded, Running).</summary>
        public List<string>? Status { get; set; }

        public List<string>? Connection { get; set; }
        public List<string>? Product { get; set; }
        public List<string>? Board { get; set; }

        /// <summary>Repository table id without Table/ prefix.</summary>
        public List<string>? Repository { get; set; }
    }
}
