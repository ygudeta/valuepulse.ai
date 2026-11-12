namespace ValuePulse.Backend.Models.API.Base
{
    /// <summary>
    /// A generic API response for a single data item (a document).
    /// The Meta property uses MetaDocument.
    /// </summary>
    /// <typeparam name="TData">The type of the single data item.</typeparam>
    public class DocumentApiResponse<TData> : IApiResponse<MetaDocument, TData>
    {
        public MetaDocument Meta { get; set; }
        public TData Data { get; set; }
    }
}
