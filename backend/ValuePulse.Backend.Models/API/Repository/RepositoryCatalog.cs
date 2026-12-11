namespace ValuePulse.Backend.Models.API.Repository
{
    public class RepositoryCatalog : RepositoryBase
    {
        public RepositoryCatalog() { Type = RepositoryType.Catalog; }
        // The 'Items' list will hold Schemas and Databases.
    }
}
