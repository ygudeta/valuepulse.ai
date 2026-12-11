namespace ValuePulse.Backend.Connectors.VectorDB
{
    // --- LOCAL REPLACEMENTS FOR SDK TYPES ---

    public enum Distance { Cosine, Euclid, Dot }

    public class ScoredPoint
    {
        public string Id { get; set; }
        public float Score { get; set; }
        public Dictionary<string, object> Payload { get; set; } = new();
    }

    public class Filter
    {
        // Initialize lists to avoid NullReferenceException in InternalSearchService
        public List<Condition> Must { get; set; } = new();
        public List<Condition> Should { get; set; } = new();
        public List<Condition> MustNot { get; set; } = new();
    }

    public class Condition
    {
        // A condition can be a Field match OR a Nested Filter
        public FieldCondition Field { get; set; }
        public Filter Filter { get; set; }
    }

    public class FieldCondition
    {
        public string Key { get; set; }
        public Match Match { get; set; }
    }

    public class Match
    {
        public string Keyword { get; set; } // Exact string match
        public long? Integer { get; set; }  // Exact int match
        public bool? Boolean { get; set; }  // Exact bool match
        public string Text { get; set; }    // Full text match
    }
}