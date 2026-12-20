using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using global::ValuePulse.Backend.Models.Graph;
using global::ValuePulse.Backend.Repository.Graph;
using global::ValuePulse.Backend.Repository;
using Microsoft.EntityFrameworkCore;
using global::ValuePulse.Backend.Repository.Repository;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository; // Namespace for your specific Repositories



namespace ValuePulse.Backend.API.Service
{
   
        public class SemanticInferenceService
        {
            private readonly AppDbContext _context;
            private readonly ArangoGraphService _arangoService;

            // Inject your existing Repositories
            private readonly MySQLRepository _mysqlRepository;
            private readonly PostgresRepository _postgresRepository;
            private readonly OracleRepository _oracleRepository;
            private readonly DatabricksRepository _databricksRepository;
            private readonly SQLServerRepository _sqlServerRepository;
            private readonly SnowflakeRepository _snowflakeRepository;

            // Heuristic fallback patterns
            private static readonly Regex MeasureKeywords = new Regex(
                @"(amount|total|sum|count|avg|min|max|qty|quantity|price|cost|revenue|margin|value|balance|score)",
                RegexOptions.IgnoreCase | RegexOptions.Compiled);

            public SemanticInferenceService(
                AppDbContext context,
                ArangoGraphService arangoService,
                MySQLRepository mysqlRepository,
                PostgresRepository postgresRepository,
                OracleRepository oracleRepository,
                DatabricksRepository databricksRepository,
                SQLServerRepository sqlServerRepository,
                SnowflakeRepository snowflakeRepository)
            {
                _context = context;
                _arangoService = arangoService;
                _mysqlRepository = mysqlRepository;
                _postgresRepository = postgresRepository;
                _oracleRepository = oracleRepository;
                _databricksRepository = databricksRepository;
                _sqlServerRepository = sqlServerRepository;
                _snowflakeRepository = snowflakeRepository;
            }

        public async Task<ExplorerSemanticData> GenerateSemanticsAsync(ExplorerDb explorer)
        {
            var result = new ExplorerSemanticData();

            // 1. Resolve Context
            var (connection, tableIds) = await ResolveContextAsync(explorer);
            if (connection == null) return result;

            // 2. Fetch "Golden Truth" Metadata from Graph — merge columns across all resolved tables
            var graphColumns = new List<ColumnVertex>();
            foreach (var tableId in tableIds)
            {
                var cols = await _arangoService.GetColumnsForTable(tableId);
                if (cols != null) graphColumns.AddRange(cols);
            }

            // 3. Execute Query (Schema Only)
            var schemaQuery = WrapQueryForSchema(explorer.Input, connection.PlatformName);
            var queryRequest = new QueryRequestModel { Input = schemaQuery };

            QueryModel queryResult = null;
            try
            {
                switch (connection.PlatformName?.ToLower())
                {
                    case "databricks":
                        queryResult = await _databricksRepository.ExecuteQuery(connection, queryRequest, CancellationToken.None);
                        break;
                    case "postgres":
                    case "postgresql":
                        queryResult = await _postgresRepository.ExecutePostgresQueryAsync(connection, queryRequest, CancellationToken.None);
                        break;
                    case "mysql":
                    case "mariadb":
                    case "clickhouse":
                        queryResult = await _mysqlRepository.ExecuteMySqlQueryAsync(connection, queryRequest, CancellationToken.None);
                        break;
                    case "oracle":
                        queryResult = await _oracleRepository.ExecuteOracleQueryAsync(connection, queryRequest, CancellationToken.None);
                        break;
                    case "mssql":
                        queryResult = await _sqlServerRepository.ExecuteSqlServerQueryAsync(connection, queryRequest, CancellationToken.None);
                        break;
                    case "snowflake":
                        queryResult = await _snowflakeRepository.ExecuteQuery(connection, queryRequest, CancellationToken.None);
                        break;
                    default:
                        return result;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Schema inference execution failed: {ex.Message}");
                return result;
            }

            if (queryResult?.Output?.Columns?.Data == null) return result;

            // 4. Processing Loop
            foreach (var colInfo in queryResult.Output.Columns.Data)
            {
                // Find matching graph metadata
                var matchedGraphCol = graphColumns.FirstOrDefault(g =>
                    string.Equals(g.Name, colInfo.Name, StringComparison.OrdinalIgnoreCase));

                // A. ALWAYS Add to "Columns" list (The Table Grid View)
                var genericColumn = MapToGenericColumn(colInfo, matchedGraphCol);
                result.Columns.Add(genericColumn);

                // B. Classify into Dimensions or Measures (The Analytical View)
                if (matchedGraphCol != null && matchedGraphCol.SemanticProfile != null)
                {
                    // Use Graph Metadata for accurate classification
                    MapFromGraph(result, colInfo, matchedGraphCol);
                }
                else
                {
                    // Fallback to Heuristics
                    MapFromHeuristics(result, colInfo);
                }
            }

            return result;
        }

        // --- NEW HELPER METHOD ---
        /// <summary>
        /// Creates a generic column definition for the 'Columns' list, merging Raw SQL info with Graph Metadata if available.
        /// </summary>
        private Dimension MapToGenericColumn(ColumnInfo colInfo, ColumnVertex? graphCol)
        {
            var col = new Dimension
            {
                Name = colInfo.Name,
                Expression = colInfo.Name, // Raw SQL column name
                DataType = colInfo.Type,
                IsValid = true
                //Flag = "column" 
            };

            if (graphCol != null)
            {
                // Prefer Graph Label/Description
                col.Label = graphCol.SemanticProfile?.DisplayName ?? Humanize(graphCol.Name);
                col.Description = graphCol.SemanticProfile?.Description ?? graphCol.Description;

                // If it's a primary key in graph, we can note that (optional, depends on your Dimension model)
                // col.IsPrimaryKey = graphCol.IsPrimaryKey; 
            }
            else
            {
                // Fallback
                col.Label = Humanize(colInfo.Name);
                col.Description = "Query Column";
            }

            return col;
        }
        private async Task<(ConnectionDB? connection, List<string> tableIds)> ResolveContextAsync(ExplorerDb explorer)
            {
                long connectionId = 0;
                var tableIds = new List<string>();

                if (explorer.SourceFrom == "connection")
                {
                    long.TryParse(explorer.SourceEntity, out connectionId);
                }
                else if (explorer.SourceFrom == "product")
                {
                    if (long.TryParse(explorer.SourceEntity, out long productId))
                    {
                        var product = await _context.Products.FindAsync(productId);
                        if (product != null)
                        {
                            if (product.Kit?.Equals("360", StringComparison.OrdinalIgnoreCase) == true)
                            {
                                if (product.Assets == null || !product.Assets.Any())
                                {
                                    Console.WriteLine($"[SemanticInference] 360 product {productId} has no child assets — cannot infer semantics.");
                                    return (null, tableIds);
                                }

                                // Resolve connection from the first available child asset.
                                // Collect table IDs from ALL child assets for complete graph enrichment.
                                foreach (var assetId in product.Assets)
                                {
                                    var asset = await _context.Products.FindAsync(assetId);
                                    if (asset == null) continue;

                                    if (connectionId == 0 && asset.ConnectionId.HasValue)
                                        connectionId = asset.ConnectionId.Value;

                                    if (!string.IsNullOrEmpty(asset.RepositoryId))
                                        tableIds.Add("Table/" + asset.RepositoryId);
                                }
                            }
                            else
                            {
                                connectionId = product.ConnectionId ?? 0;
                                if (!string.IsNullOrEmpty(product.RepositoryId))
                                    tableIds.Add("Table/" + product.RepositoryId);
                            }
                        }
                    }
                }
                else if (explorer.SourceFrom == "table" || explorer.SourceFrom == "repository")
                {
                    var tableId = explorer.SourceEntity.Contains("/") ? explorer.SourceEntity : $"Table/{explorer.SourceEntity}";
                    tableIds.Add(tableId);

                    var dbVertex = await _arangoService.GetDatabaseByTableIdAsync(tableId);
                    if (dbVertex != null && long.TryParse(dbVertex.ConnectionId, out var cid))
                    {
                        connectionId = cid;
                    }
                }

                if (connectionId == 0) return (null, tableIds);

                var connection = await _context.Connections.FindAsync(connectionId);
                return (connection, tableIds);
            }

            private string WrapQueryForSchema(string originalSql, string platform)
            {
                // Goal: Modify query to return 0 rows (Columns only)
                // This prevents loading massive datasets during simple metadata checks.

                var sql = originalSql.Trim().TrimEnd(';');
                platform = platform?.ToLower() ?? "";

                switch (platform)
                {
                    case "mssql":
                    case "sqlserver":
                        // SQL Server uses TOP
                        // Note: Inserting TOP 0 into a complex user string is risky.
                        // Safer wrapper:
                        return $"SELECT TOP 0 * FROM ({sql}) AS SchemaWrapper";

                    case "oracle":
                        return $"SELECT * FROM ({sql}) SchemaWrapper WHERE 1=0";

                    case "postgres":

                    case "postgresql":
                    case "mysql":
                    case "mariadb":
                    case "clickhouse":
                    case "databricks":
                    case "snowflake":
                    default:
                        // Standard LIMIT 0
                        return $"SELECT * FROM ({sql}) AS SchemaWrapper LIMIT 0";
                }
            }

            private void MapFromGraph(ExplorerSemanticData data, ColumnInfo colInfo, ColumnVertex graphCol)
            {
                var profile = graphCol.SemanticProfile;
                var role = profile.PrimaryRole?.ToLowerInvariant() ?? "";

                // "Dimension", "Identifier", "Time" -> Dimension list
                // "Measure", "Metric" -> Measure list
                bool isMeasure = role.Contains("measure") || role.Contains("metric");

                if (isMeasure)
                {
                    data.Measures.Add(new Measure
                    {
                        Name = colInfo.Name,
                        Label = !string.IsNullOrEmpty(profile.DisplayName) ? profile.DisplayName : Humanize(colInfo.Name),
                        Description = profile.Description ?? graphCol.Description,
                        DataType = colInfo.Type, // Use type from query execution
                        Expression = colInfo.Name,
                        IsValid = true,
                        Classification = graphCol.Classification,
                        Synonyms = profile.Synonyms ?? new List<string>()
                    });
                }
                else
                {
                    data.Dimensions.Add(new Dimension
                    {
                        Name = colInfo.Name,
                        Label = !string.IsNullOrEmpty(profile.DisplayName) ? profile.DisplayName : Humanize(colInfo.Name),
                        Description = profile.Description ?? graphCol.Description,
                        DataType = colInfo.Type,
                        DerivationType = "Physical",
                        SourceColumn = graphCol.Name,
                        Expression = colInfo.Name,
                        IsTimeHierarchy = role.Contains("time") || role.Contains("date"),
                        IsValid = true,
                        Classification = graphCol.Classification,
                        Synonyms = profile.Synonyms ?? new List<string>()
                    });
                }
            }

            private void MapFromHeuristics(ExplorerSemanticData data, ColumnInfo colInfo)
            {
                // Fallback when we don't have Graph data (e.g. calculated columns or aliases)

                if (IsMeasureHeuristic(colInfo))
                {
                    data.Measures.Add(new Measure
                    {
                        Name = colInfo.Name,
                        Label = Humanize(colInfo.Name),
                        DataType = colInfo.Type,
                        Description = "Calculated Measure",
                        Expression = colInfo.Name,
                        IsValid = true
                    });
                }
                else
                {
                    bool isTime = colInfo.Type.ToLower().Contains("date") ||
                                  colInfo.Type.ToLower().Contains("time") ||
                                  colInfo.Type.ToLower().Contains("timestamp");

                    data.Dimensions.Add(new Dimension
                    {
                        Name = colInfo.Name,
                        Label = Humanize(colInfo.Name),
                        DataType = colInfo.Type,
                        Description = "Calculated Dimension",
                        DerivationType = "Calculated",
                        Expression = colInfo.Name,
                        IsTimeHierarchy = isTime,
                        IsValid = true
                    });
                }
            }

            private bool IsMeasureHeuristic(ColumnInfo colInfo)
            {
                var type = colInfo.Type?.ToLower() ?? "";

                // 1. Check Data Type
                bool isNumeric = type.Contains("int") || type.Contains("numeric") ||
                                 type.Contains("decimal") || type.Contains("float") ||
                                 type.Contains("double") || type.Contains("real") ||
                                 type.Contains("money") || type.Contains("number");

                if (!isNumeric) return false;

                // 2. Check Name (Regex)
                if (MeasureKeywords.IsMatch(colInfo.Name)) return true;

                // 3. Default numeric to measure
                return true;
            }

            private string Humanize(string input)
            {
                if (string.IsNullOrEmpty(input)) return input;
                string spaced = input.Replace("_", " ").Replace(".", " ");
                return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(spaced.ToLower());
            }
        }
    
}
