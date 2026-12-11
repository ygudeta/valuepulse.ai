namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Defines the query parameters for filtering a list of Products.
    /// Used in the [FromQuery] attribute in the ProductsController's List method.
    /// </summary>
    public class ProductFilter
    {
        public List<string>? Status { get; set; } // Support Multiple (Draft, Archived, etc.)
        public List<string>? Kit { get; set; }    // Support Multiple (Asset, 360)
        public List<string>? Department { get; set; } // Support Multiple Domains
        public bool? Certified { get; set; }
        public List<string>? Lifecycle { get; set; } // certified, archived, draft (the Products filter "Status")
        public List<string>? Sensitivity { get; set; } // internal, confidential, restricted (multiple)
        public List<string>? Asset { get; set; }
        public List<string>? Repository { get; set; }
        public List<string>? Connection { get; set; }
        public List<string>? Approver { get; set; }
        public List<string>? Owner { get; set; }
    }




}
