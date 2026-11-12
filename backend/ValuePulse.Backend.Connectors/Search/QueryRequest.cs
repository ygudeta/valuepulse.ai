using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.Connectors.Search
{
    public class QueryRequest
    {
        [Required]
        public string Query { get; set; }

        [Required]
        public long TenantId { get; set; }
    }
}
