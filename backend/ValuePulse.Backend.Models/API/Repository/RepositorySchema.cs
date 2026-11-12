namespace ValuePulse.Backend.Models.API.Repository
{
    public class RepositorySchema : RepositoryBase
    {
        public RepositorySchema() { Type = RepositoryType.Schema; }
        // The 'Items' list in the base class will hold Tables, Views, and Procedures.
    }
}
