namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Base class for various repository types.
    /// Based on TypeData.RepositoryCompound.
    /// </summary>
    public class RepositoryCompound
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string? Note { get; set; }
        public string Type { get; set; } // TypeEnums.FlagsRepository
    }
}
