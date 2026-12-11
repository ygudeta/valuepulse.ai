namespace ValuePulse.Backend.Models.Graph
{
    public class QueryLogDocument
    {
        public string _key { get; set; }
        public DateTimeOffset Timestamp { get; set; }
        public string UserId { get; set; }
        public string SessionId { get; set; }

        public string QueryText { get; set; }
        public string NormalizedQuery { get; set; }
        public string Dialect { get; set; }
        public QueryLogType? QueryType { get; set; }
        public QueryLogSource Source { get; set; }

        public QueryExecutionStats ExecutionStats { get; set; }
        public QueryContext Context { get; set; }

        public string ProductId { get; set; }
        public string DatabaseId { get; set; }
        public string SchemaName { get; set; }
        public string TableName { get; set; }
        public string TableId { get; set; }
    }

    public class QueryExecutionStats
    {
        public TimeSpan Duration { get; set; }
        public int RowCount { get; set; }
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class QueryContext
    {
        public string ClientIp { get; set; }
        public string AgentId { get; set; }
        public string UserPrompt { get; set; }
        public string Purpose { get; set; }
    }

    public enum QueryLogType
    {
        Select,
        Insert,
        Update,
        Delete,
        DDL,
        Explain,
        Other
    }

    public enum QueryLogSource
    {
        UI,
        Agent,
        Dashboard,
        BackgroundJob,
        API,
        Test
    }



}
