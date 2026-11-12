namespace ValuePulse.Backend.Models.API.Jobs
{
    public class TaskDto : OperationBase
    {
        public string Job { get; set; }
        public string Run { get; set; }
        public List<string> Dependencies { get; set; } = new();
        public string Trigger { get; set; } = "success";
        public List<TaskLog> Logs { get; set; } = new();

        /// <summary>The data object this step works on (null for run-level steps such as reading the catalog).</summary>
        public TaskTarget? Target { get; set; }

        /// <summary>Which pipeline step this is, for grouping tasks into a table × step grid.</summary>
        public TaskStep? Step { get; set; }

        /// <summary>Plain-language failure reason (only when the task failed). Raw detail stays in <see cref="Logs"/>.</summary>
        public string? Reason { get; set; }

        // Discriminators
        public string Type { get; set; } // table, column, kpi, etc.
        public string Flag { get; set; } // connection, repository
    }

    public class TaskTarget
    {
        public string? Catalog { get; set; }
        public string? Schema { get; set; }
        public string Table { get; set; } = "";
        /// <summary>Human-friendly table name, e.g. "Crew Schedule Flight".</summary>
        public string Label { get; set; } = "";
    }

    public class TaskStep
    {
        /// <summary>Stable key: profile, columns, describe, meaning, kpis, quality, search, …</summary>
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        /// <summary>One-word column header for the table × step grid, e.g. "KPIs".</summary>
        public string Short { get; set; } = "";
        public int Order { get; set; }
    }

    public class TaskLog
    {
        public DateTime Time { get; set; }
        public string Message { get; set; }
        public string? Event { get; set; }
    }
}