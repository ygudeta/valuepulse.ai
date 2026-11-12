namespace ValuePulse.Backend.Models.API.Repository
{
    /// <summary>
    /// Query parameters for filtering the Arango-backed repository catalog list.
    /// Bind with <c>[FromQuery(Name = "")]</c> like other resource filters.
    /// </summary>
    public class RepositoryFilter
    {
        /// <summary>Arango <c>Table</c> document keys (<c>_key</c>) to restrict the list.</summary>
        public List<string>? RepoIds { get; set; }
    }
}
