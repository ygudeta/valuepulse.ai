namespace ValuePulse.Backend.Models.API.Base
{
    /// <summary>
    /// A generic API response for a list of data items (a collection).
    /// The Meta property uses MetaCollection.
    /// </summary>
    /// <typeparam name="TData">The type of the items within the data list.</typeparam>
    public class CollectionApiResponse<TData> : IApiResponse<MetaCollection, List<TData>>
    {
        public MetaCollection Meta { get; set; }
        public List<TData> Data { get; set; }
    }
}
