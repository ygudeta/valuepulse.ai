using Google.Apis.Auth.OAuth2;
using Google.Apis.Bigquery.v2.Data;
using Google.Cloud.BigQuery.V2;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Helpers;

namespace ValuePulse.Backend.Connectors.Providers
{
    public class BigQueryMetadataExtractor
    {
        private readonly BigQueryClient _client;
        private readonly string _projectId;
        private readonly Action<Exception, string> _logError;

        public BigQueryMetadataExtractor(string projectId, string serviceAccountJson, Action<Exception, string> logger = null)
        {
            _projectId = projectId ?? throw new ArgumentNullException(nameof(projectId));
            _logError = logger ?? ((ex, msg) => Console.Error.WriteLine($"[ERROR] {msg} | Reason: {ex.Message}"));

            var credential = GoogleCredential.FromJson(serviceAccountJson)
                .CreateScoped("https://www.googleapis.com/auth/cloud-platform");

            _client = new BigQueryClientBuilder
            {
                ProjectId = _projectId,
                Credential = credential
            }.Build();
        }

        #region Dataset & Table Discovery

        public List<BigQueryDataset> GetDatasets(CancellationToken cancellationToken = default)
        {
            var result = new List<BigQueryDataset>();
            var datasets = _client.ListDatasets(_projectId);

            foreach (var dataset in datasets)
            {
                result.Add(new BigQueryDataset
                {
                    Name = dataset.Reference.DatasetId,
                    Location = dataset.Resource?.Location,
                    ProjectId = dataset.Reference.ProjectId
                });
            }

            return result;
        }

        public List<BigQueryTable> GetTables(string datasetId, CancellationToken cancellationToken = default)
        {
            var result = new List<BigQueryTable>();
            var tables = _client.ListTables(_projectId, datasetId);

            foreach (var table in tables)
            {
                var res = table.Resource;
                var refInfo = table.Reference;

                var bqTable = new BigQueryTable
                {
                    Name = refInfo.TableId,
                    Dataset = datasetId,
                    Project = _projectId,
                    TableType = res?.Type?.ToUpperInvariant() switch
                    {
                        "TABLE" => "BASE TABLE",
                        "VIEW" => "VIEW",
                        "MATERIALIZED_VIEW" => "MATERIALIZED VIEW",
                        "EXTERNAL" => "EXTERNAL",
                        _ => res?.Type?.ToUpperInvariant() ?? "UNKNOWN"
                    }
                };

                if (res != null)
                {
                    if (res.NumRows.HasValue)
                        bqTable.RowCount = (long)res.NumRows.Value;

                    if (res.NumBytes.HasValue)
                        bqTable.SizeInBytes = res.NumBytes.Value;

                    if (res.LastModifiedTime.HasValue)
                        bqTable.LastModified = DateTimeOffset.FromUnixTimeMilliseconds((long)res.LastModifiedTime.Value).UtcDateTime;

                    if (res.CreationTime.HasValue)
                        bqTable.CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds((long)res.CreationTime.Value).UtcDateTime;
                }

                result.Add(bqTable);
            }

            return result;
        }

        public async Task<List<BigQueryColumn>> GetColumnsAsync(string datasetId, string tableId, CancellationToken cancellationToken = default)
        {
            var table = await _client.GetTableAsync(_projectId, datasetId, tableId, cancellationToken: cancellationToken);
            var columns = new List<BigQueryColumn>();

            if (table.Schema?.Fields != null)
            {
                foreach (var field in table.Schema.Fields)
                {
                    MapFieldToColumn(field, columns);
                }
            }

            return columns;
        }

        public Task<List<BigQueryColumn>> GetColumnsAsync(BigQueryTable table, CancellationToken cancellationToken = default)
        {
            return GetColumnsAsync(table.Dataset, table.Name, cancellationToken);
        }

        private void MapFieldToColumn(TableFieldSchema field, List<BigQueryColumn> columnList, string parentPath = null)
        {
            var fullName = string.IsNullOrEmpty(parentPath) ? field.Name : $"{parentPath}.{field.Name}";

            columnList.Add(new BigQueryColumn
            {
                Name = fullName,
                Type = field.Type?.ToUpperInvariant() ?? "STRING",
                RawType = field.Type?.ToUpperInvariant() ?? "STRING",
                Nullable = field.Mode != "REQUIRED",
                Mode = field.Mode ?? "NULLABLE",
                Description = field.Description,
                IsRepeated = field.Mode == "REPEATED"
            });

            if ((field.Type?.ToUpperInvariant() == "RECORD" || field.Type?.ToUpperInvariant() == "STRUCT") && field.Fields != null)
            {
                foreach (var subField in field.Fields)
                {
                    MapFieldToColumn(subField, columnList, fullName);
                }
            }
        }

        #endregion

        #region Table Details

        public async Task PopulateTableDetailAsync(BigQueryTable table, CancellationToken cancellationToken = default)
        {
            try
            {
                var bqTable = await _client.GetTableAsync(table.Project, table.Dataset, table.Name, cancellationToken: cancellationToken);
                var res = bqTable.Resource;

                if (res != null)
                {
                    if (res.NumRows.HasValue)
                        table.RowCount = (long)res.NumRows.Value;

                    if (res.NumBytes.HasValue)
                        table.SizeInBytes = res.NumBytes.Value;

                    if (res.LastModifiedTime.HasValue)
                        table.LastModified = DateTimeOffset.FromUnixTimeMilliseconds((long)res.LastModifiedTime.Value).UtcDateTime;

                    if (res.CreationTime.HasValue)
                        table.CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds((long)res.CreationTime.Value).UtcDateTime;
                }
            }
            catch (Exception ex)
            {
                _logError(ex, $"Failed to fetch table details for '{table.Project}.{table.Dataset}.{table.Name}'");
            }

            if (table.RowCount == null)
            {
                try
                {
                    var sql = $"SELECT COUNT(*) as row_count FROM `{table.Project}`.`{table.Dataset}`.`{table.Name}`";
                    var results = await _client.ExecuteQueryAsync(sql, parameters: null, cancellationToken: cancellationToken);
                    foreach (var row in results)
                    {
                        table.RowCount = row["row_count"] != null ? Convert.ToInt64(row["row_count"]) : 0;
                        break;
                    }
                }
                catch (Exception ex)
                {
                    _logError(ex, $"SQL fallback for row count failed on '{table.Project}.{table.Dataset}.{table.Name}'");
                }
            }
        }

        #endregion

        #region Constraints

        public async Task<List<BigQueryConstraint>> GetConstraintsAsync(string datasetId, string tableId, CancellationToken cancellationToken = default)
        {
            var constraints = new List<BigQueryConstraint>();

            try
            {
                var pkSql = $@"
                    SELECT tc.constraint_name, tc.constraint_type, kcu.column_name
                    FROM `{_projectId}`.`{datasetId}`.INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
                    JOIN `{_projectId}`.`{datasetId}`.INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
                        ON tc.constraint_name = kcu.constraint_name
                        AND tc.constraint_schema = kcu.constraint_schema
                    WHERE tc.table_name = @tableName
                        AND tc.constraint_schema = @datasetName
                        AND tc.constraint_type IN ('PRIMARY KEY', 'FOREIGN KEY')
                    ORDER BY tc.constraint_name, kcu.ordinal_position";

                var results = await _client.ExecuteQueryAsync(pkSql,
                    parameters: new[]
                    {
                        new BigQueryParameter("tableName", BigQueryDbType.String, tableId),
                        new BigQueryParameter("datasetName", BigQueryDbType.String, datasetId)
                    },
                    cancellationToken: cancellationToken);

                var constraintsDict = new Dictionary<string, BigQueryConstraint>();

                foreach (var row in results)
                {
                    var constraintName = row["constraint_name"]?.ToString();
                    if (string.IsNullOrEmpty(constraintName)) continue;

                    if (!constraintsDict.TryGetValue(constraintName, out var constraint))
                    {
                        constraint = new BigQueryConstraint
                        {
                            Name = constraintName,
                            Type = row["constraint_type"]?.ToString(),
                            Schema = datasetId,
                            Table = tableId
                        };

                        if (constraint.Type == "FOREIGN KEY")
                        {
                            constraint.ForeignKeyDetails = new BigQueryForeignKeyDetails();
                        }

                        constraintsDict[constraintName] = constraint;
                    }

                    var columnName = row["column_name"]?.ToString();
                    if (!string.IsNullOrEmpty(columnName))
                        constraint.Columns.Add(columnName);
                }

                if (constraintsDict.Any(c => c.Value.Type == "FOREIGN KEY"))
                {
                    await PopulateForeignKeyDetailsAsync(datasetId, tableId, constraintsDict, cancellationToken);
                }

                constraints = constraintsDict.Values.ToList();
            }
            catch (Exception ex)
            {
                _logError(ex, $"Constraints fetch failed for {datasetId}.{tableId}");
            }

            return constraints;
        }

        private async Task PopulateForeignKeyDetailsAsync(string datasetId, string tableId,
            Dictionary<string, BigQueryConstraint> constraintsDict, CancellationToken cancellationToken)
        {
            try
            {
                var fkSql = $@"
                    SELECT
                        tc.constraint_name,
                        kcu.column_name AS from_column,
                        ccu.table_schema AS referenced_schema,
                        ccu.table_name AS referenced_table,
                        ccu.column_name AS to_column
                    FROM `{_projectId}`.`{datasetId}`.INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
                    JOIN `{_projectId}`.`{datasetId}`.INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
                        ON tc.constraint_name = kcu.constraint_name
                        AND tc.table_schema = kcu.table_schema
                    JOIN `{_projectId}`.`{datasetId}`.INFORMATION_SCHEMA.CONSTRAINT_COLUMN_USAGE ccu
                        ON tc.constraint_name = ccu.constraint_name
                    WHERE tc.table_name = @tableName
                        AND tc.table_schema = @datasetName
                        AND tc.constraint_type = 'FOREIGN KEY'
                    ORDER BY tc.constraint_name, kcu.ordinal_position";

                var fkResults = await _client.ExecuteQueryAsync(fkSql,
                    parameters: new[]
                    {
                        new BigQueryParameter("tableName", BigQueryDbType.String, tableId),
                        new BigQueryParameter("datasetName", BigQueryDbType.String, datasetId)
                    },
                    cancellationToken: cancellationToken);

                foreach (var row in fkResults)
                {
                    var constraintName = row["constraint_name"]?.ToString();
                    if (string.IsNullOrEmpty(constraintName)) continue;
                    if (!constraintsDict.TryGetValue(constraintName, out var constraint)) continue;
                    if (constraint.ForeignKeyDetails == null) continue;

                    constraint.ForeignKeyDetails.ReferencedSchema = row["referenced_schema"]?.ToString();
                    constraint.ForeignKeyDetails.ReferencedTable = row["referenced_table"]?.ToString();

                    var refColumn = row["to_column"]?.ToString();
                    if (!string.IsNullOrEmpty(refColumn))
                        constraint.ForeignKeyDetails.ReferencedColumns.Add(refColumn);
                }
            }
            catch (Exception ex)
            {
                _logError(ex, $"FK details fetch failed for {datasetId}.{tableId}");
            }
        }

        #endregion
    }

    #region Data Transfer Objects

    public class BigQueryDataset
    {
        public string Name { get; set; }
        public string ProjectId { get; set; }
        public string Location { get; set; }
        public List<BigQueryTable> Tables { get; set; } = new();
    }

    public class BigQueryTable
    {
        public string Name { get; set; }
        public string Dataset { get; set; }
        public string Project { get; set; }
        public string FullName => $"`{Project}`.`{Dataset}`.`{Name}`";
        public string TableType { get; set; }

        public long? RowCount { get; set; }
        public long? SizeInBytes { get; set; }
        public DateTime? LastModified { get; set; }
        public DateTime? CreatedAt { get; set; }

        public List<BigQueryColumn> Columns { get; set; } = new();
        public List<string> Constraints { get; set; } = new();
    }

    public class BigQueryColumn : IColumnMetadata
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string RawType { get; set; }
        public bool Nullable { get; set; }
        public string Mode { get; set; }
        public string Description { get; set; }
        public bool IsRepeated { get; set; }

        string IColumnMetadata.DataType => RawType ?? Type;
        bool IColumnMetadata.IsNullable => Nullable;
    }

    public class BigQueryConstraint
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string Schema { get; set; }
        public string Table { get; set; }
        public List<string> Columns { get; set; } = new();
        public BigQueryForeignKeyDetails ForeignKeyDetails { get; set; }
    }

    public class BigQueryForeignKeyDetails
    {
        public string ReferencedSchema { get; set; }
        public string ReferencedTable { get; set; }
        public List<string> ReferencedColumns { get; set; } = new();
        public string UpdateRule { get; set; }
        public string DeleteRule { get; set; }
    }

    #endregion
}
