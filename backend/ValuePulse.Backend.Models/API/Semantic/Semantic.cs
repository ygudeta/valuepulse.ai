namespace ValuePulse.Backend.Models.API.Semantic
{
    public class Semantic
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string? Description { get; set; } // Maps to "note" in your sample
        public string Flag { get; set; }        // "dimension" or "measure"
        public string Type { get; set; }        // "int", "varchar", etc
        public string Expression { get; set; }
        public string? Synonym { get; set; }
        public string? Display { get; set; }
    }
}
