using Microsoft.AspNetCore.Mvc;

namespace ValuePulse.Backend.Models.API.Workflow
{
    /// <summary>
    /// Defines the query parameters for filtering a list of Workflows.
    /// Used in the [FromQuery] attribute in the WorkflowsController's List method.
    /// Query keys align with product/connection list patterns (e.g. <c>?product=</c>, <c>?owner=</c>).
    /// </summary>
    public class WorkflowFilter
    {
        public List<string>? Status { get; set; }

        /// <summary>Filter by product id(s). Use <c>?product=443</c> (or repeat for multiple).</summary>
        [FromQuery(Name = "product")]
        public List<long>? Product { get; set; }

        /// <summary>Filter by product id(s). Use <c>?productId=</c> if the client sends that key instead.</summary>
        public List<long>? ProductId { get; set; }

        /// <summary>Filter by owner user id(s). Use <c>?owner=</c>.</summary>
        [FromQuery(Name = "owner")]
        public List<long>? Owner { get; set; }

        /// <summary>Filter by owner user id(s). Use <c>?ownerId=</c> if the client sends that key instead.</summary>
        public List<long>? OwnerId { get; set; }
    }
}
