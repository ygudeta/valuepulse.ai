using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph.DataQuality;

namespace ValuePulse.Backend.Models.Graph.DTO
{
    public class TableWithColumnsDto
    {
        public TableWithColumnsDto()
        {
            Columns = new List<ColumnVertex>();
        }
        public TableVertex Table { get; set; }
        public List<ColumnVertex> Columns { get; set; }
    }

    public class FileInfoDto
    {
        [JsonPropertyName("path")]
        public string Path { get; set; }

        [JsonPropertyName("has_permission")]
        public bool HasPermission { get; set; }

        [JsonPropertyName("securable_name")]
        public string SecurableName { get; set; }

        [JsonPropertyName("storage_location")]
        public string StorageLocation { get; set; }

        [JsonPropertyName("securable_type")]
        public string SecurableType { get; set; }

        [JsonPropertyName("lineage_timestamp")]
        public string LineageTimestamp { get; set; }
    }

    /// <summary>
    /// Represents basic information about a table in Unity Catalog.
    /// </summary>
    public class TableInfo
    {
        public string CatalogName { get; set; }
        public string SchemaName { get; set; }
        public string Name { get; set; }
    }

    /// <summary>
    /// Represents basic information about a column.
    /// </summary>
    public class ColumnInfo
    {
        public TableInfo TableInfo { get; set; }
        public string Name { get; set; }
    }

    /// <summary>
    /// A Data Transfer Object that pairs a ColumnVertex with its most recent
    /// ColumnProfileSnapshotVertex. This provides a complete picture of a column's
    /// definition and its current data quality state.
    /// </summary>
    public class ColumnWithProfileDto
    {
        public ColumnVertex Column { get; set; }
        public ColumnProfileSnapshotVertex Profile { get; set; }
    }

    /// <summary>
    /// Represents information about a notebook associated with lineage.
    /// </summary>
    public class NotebookInfo
    {
        public string NotebookId { get; set; }
        public string Path { get; set; }
        public string Url { get; set; }
    }

    /// <summary>
    /// Represents information about a job associated with lineage.
    /// </summary>
    public class JobInfo
    {
        public string JobId { get; set; }
        public string JobName { get; set; }
        public string Url { get; set; }
    }

    /// <summary>
    /// Represents information about a Delta Live Tables (DLT) pipeline.
    /// </summary>
    public class PipelineInfo
    {
        public string PipelineId { get; set; }
        public string PipelineName { get; set; }
        public string Url { get; set; }
    }

    /// <summary>
    /// Represents information about a specific Databricks SQL query execution.
    /// </summary>
    public class QueryInfo
    {
        public string QueryId { get; set; }
        public string QueryText { get; set; }
        public string EndTime { get; set; }
    }

    /// <summary>
    /// Represents information about a Dashboard consuming the data.
    /// </summary>
    public class DashboardInfo
    {
        public string DashboardId { get; set; }
        public string DashboardName { get; set; }
        public string Url { get; set; }
    }

    /// <summary>
    /// Represents a single entry for column-level lineage.
    /// </summary>
    public class ColumnLineageEntry
    {
        public ColumnInfo SourceColumn { get; set; }
        public ColumnInfo TargetColumn { get; set; }
        /// <summary>upstream: the source feeds this table's column; downstream: this table's column feeds the target.</summary>
        public string Direction { get; set; }
        /// <summary>What wrote the target (PIPELINE, NOTEBOOK, JOB, DBSQL_QUERY…), when the source system says.</summary>
        public string EntityType { get; set; }
        /// <summary>When the source system last saw this flow.</summary>
        public string LastSeen { get; set; }
    }

    /// <summary>
    /// Represents an upstream or downstream table in the lineage graph.
    /// </summary>
    

    public class LineageTableReference
    {
        public FileInfoDto FileInfo { get; set; }
        public TableInfo TableInfo { get; set; }
        public string SourceType { get; set; }
        public string Path { get; set; } // optional
        public List<ColumnVertex> Columns { get; set; }

        // Lineage context (optional)
        public string QueryId { get; set; }
        public DateTime? QueryTime { get; set; }
        public string QueryType { get; set; }
        public int? Distance { get; set; }
        public string Status { get; set; } // Either SourceStatus or TargetStatus depending on direction

        public List<JobInfo> JobInfos { get; set; } = new List<JobInfo>();
        public List<PipelineInfo> PipelineInfos { get; set; } = new List<PipelineInfo>();
        public List<NotebookInfo> NotebookInfos { get; set; } = new List<NotebookInfo>();
        public List<DashboardInfo> DashboardInfos { get; set; } = new List<DashboardInfo>();
        public List<QueryInfo> QueryInfos { get; set; } = new List<QueryInfo>();
    }


    /// <summary>
    /// Represents the response structure for table lineage.
    /// Updated to include Pipelines, Queries, and Dashboards.
    /// </summary>
    public class TableLineageResponse
    {
        public List<LineageTableReference> Upstreams { get; set; }
        public List<LineageTableReference> Downstreams { get; set; }

        // Entity Lineage Lists
        public List<NotebookInfo> Notebooks { get; set; }
        public List<JobInfo> Jobs { get; set; }
        public List<PipelineInfo> Pipelines { get; set; }
        public List<QueryInfo> Queries { get; set; }
        public List<DashboardInfo> Dashboards { get; set; }

        public List<ColumnLineageEntry> ColumnLineage { get; set; }

        /// <summary>True when lineage could not be read from the source (so empty lists do not mean "no lineage").</summary>
        public bool? LineageUnavailable { get; set; }
    }

    /// <summary>
    /// Represents an upstream or downstream column in the lineage graph.
    /// </summary>
    public class LineageColumnReference
    {
        public ColumnInfo ColumnInfo { get; set; }
    }

    /// <summary>
    /// Represents the response structure for column lineage.
    /// </summary>
    public class ColumnLineageResponse
    {
        public List<LineageColumnReference> Upstreams { get; set; }
        public List<LineageColumnReference> Downstreams { get; set; }
    }



}

 