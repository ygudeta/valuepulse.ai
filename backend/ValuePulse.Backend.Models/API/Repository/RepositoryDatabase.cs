namespace ValuePulse.Backend.Models.API.Repository
{
    public class RepositoryDatabase : RepositoryBase
    {
        public RepositoryDatabase() { Type = RepositoryType.Database; }
        // The 'Items' list will hold Tables, Views, and Procedures.
    }
}
