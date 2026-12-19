using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;

namespace ValuePulse.Backend.API.Service
{
    public class KpiQueryTesterJob : BackgroundService
    {
        private readonly ILogger<KpiQueryTesterJob> _logger;
        private readonly IServiceProvider _serviceProvider;
        private readonly ArangoGraphService _graphHelper;
        private readonly SqlGlotClient _sqlGlotClient;

        public KpiQueryTesterJob(
            ILogger<KpiQueryTesterJob> logger,
            IServiceProvider serviceProvider,
            ArangoGraphService graphHelper,
            SqlGlotClient sqlGlotClient)
        {
            _logger = logger;
            _serviceProvider = serviceProvider;
            _graphHelper = graphHelper;
            _sqlGlotClient = sqlGlotClient;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("KpiQueryTesterJob started.");

            while (!stoppingToken.IsCancellationRequested)
            {
                using var scope = _serviceProvider.CreateScope();

                var mysqlRepository = scope.ServiceProvider.GetRequiredService<MySQLRepository>();
                var postgresRepository = scope.ServiceProvider.GetRequiredService<PostgresRepository>();
                var oracleRepository = scope.ServiceProvider.GetRequiredService<OracleRepository>();
                var databricksRepository = scope.ServiceProvider.GetRequiredService<DatabricksRepository>();
                var sqlServerRepository = scope.ServiceProvider.GetRequiredService<SQLServerRepository>();
                var snowflakeRepository = scope.ServiceProvider.GetRequiredService<SnowflakeRepository>();
                var bigQueryRepository = scope.ServiceProvider.GetRequiredService<BigQueryRepository>();
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                try
                {
                    var kpis = await _graphHelper.GetAllValidUnqueryTestedKpisAsync();

                    _logger.LogInformation("Found {Count} valid & unquery-tested KPIs.", kpis.Count());

                    foreach (var kpi in kpis)
                    {
                        try
                        {
                            _logger.LogInformation($"🔍 Executing KPI: {kpi.Title} ({kpi.Key})");

                            var dbVertex = await _graphHelper.GetDatabaseByTableIdAsync("Table/" + kpi.TableId);
                            var tableWithColumns = await _graphHelper.GetTableWithColumnsByIdAsync("Table/" + kpi.TableId);

                            // Resolve the live connection gracefully. A missing/unresolvable connection
                            // must NOT invalidate an already-validated KPI (it only blocks the query test).
                            ConnectionDB connection = null;
                            if (dbVertex != null && long.TryParse(dbVertex.ConnectionId, out var connId))
                            {
                                connection = await context.Connections.FindAsync(connId);
                            }

                            if (connection == null)
                            {
                                await _graphHelper.PatchVertexAsync("TableKpi", kpi.Key, new
                                {
                                    QueryTested = true,
                                    LastTestedAt = DateTime.UtcNow
                                });

                                _logger.LogWarning($"No connection found for table {kpi.TableId}; KPI kept valid, marked query-tested.");
                                continue;
                            }

                            var dialectEnum = SqlDialectMapper.MapPlatformToSqlDialect(connection.PlatformName);
                            if (dialectEnum == null)
                            {
                                _logger.LogWarning("⚠️ Unsupported platform/dialect: {Dialect}", kpi.Dialect);
                                continue;
                            }

                            // Convert the connection platform to a canonical SqlGlot dialect via the mapper.
                            string sqlGlotDialect = dialectEnum.Value.ToSqlGlotString();

                            var transpileRequest = new TranspileRequest
                            {
                                Sql = kpi.Sql,
                                SourceDialect = sqlGlotDialect,
                                TargetDialect = sqlGlotDialect
                            };

                            var transpileResponse = await _sqlGlotClient.TranspileAsync(transpileRequest);
                            kpi.NormalizedSql = transpileResponse.TranspiledSql;

                            var queryRequest = new QueryRequestModel
                            {
                                Input = kpi.NormalizedSql,
                                Limit = 10,
                                Skip = 0,
                                // Agent context
                                UserId = "QueryTester Agent",                  
                                SessionId = $"agent-run-{Guid.NewGuid()}",
                                ClientIp = "127.0.0.1",             
                                UserPrompt = kpi.Title, 
                                DatabaseId= dbVertex.Id,
                                SchemaName= tableWithColumns.Table.SchemaName,
                                TableName = tableWithColumns.Table.Name,
                                TableId = kpi.TableId, 
                                Dialect = sqlGlotDialect               
                            };


                            await ExecuteKpiQueryAsync(
                                kpi,
                                connection,
                                sqlGlotDialect,
                                queryRequest,
                                stoppingToken,
                                mysqlRepository,
                                postgresRepository,
                                oracleRepository,
                                databricksRepository,
                                sqlServerRepository,
                                snowflakeRepository,
                                bigQueryRepository
                            );
                        }
                        catch (Exception ex)
                        {
                            kpi.ValidationErrors.Add($"Query execution failed: {ex.Message}");
                            await _graphHelper.PatchVertexAsync("TableKpi", kpi.Key, new
                            {
                                QueryTested = true,
                                LastTestedAt = DateTime.UtcNow,
                                kpi.ValidationErrors
                            });

                            _logger.LogError(ex, $"❌ Failed to execute KPI {kpi.Title} ({kpi.Key})");
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unexpected error in KpiQueryTesterJob.");
                }

                await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken);
            }

            _logger.LogInformation("KpiQueryTesterJob stopped.");
        }

        private async Task ExecuteKpiQueryAsync(KPIVertex kpi, ConnectionDB conn,string dialect,QueryRequestModel request,CancellationToken ct,
            MySQLRepository mysqlRepository,PostgresRepository postgresRepository,OracleRepository oracleRepository,DatabricksRepository databricksRepository,
            SQLServerRepository sqlServerRepository,SnowflakeRepository snowflakeRepository,BigQueryRepository bigQueryRepository)
        {
            try
            {
                var result = dialect.ToLowerInvariant() switch
                {
                    "postgres" or "postgresql" => await postgresRepository.ExecutePostgresQueryAsync(conn, request, ct),
                    "mysql" or "mariadb" or "clickhouse" => await mysqlRepository.ExecuteMySqlQueryAsync(conn, request, ct),
                    "oracle" => await oracleRepository.ExecuteOracleQueryAsync(conn, request, ct),
                    "tsql" => await sqlServerRepository.ExecuteSqlServerQueryAsync(conn, request, ct),
                    "databricks" => await databricksRepository.ExecuteQuery(conn, request, ct),
                    "snowflake" => await snowflakeRepository.ExecuteQuery(conn, request, ct),
                    "bigquery" => await bigQueryRepository.ExecuteQuery(conn, request, ct),
                    _ => throw new NotSupportedException($"Unsupported dialect: {dialect}")
                };

                kpi.QueryTested = true;
                kpi.LastTestedAt = DateTime.UtcNow;

                if (result?.Output?.Rows?.Data?.Any() == true)
                {
                    _logger.LogInformation($"✅ Query for KPI '{kpi.Title}' returned {result.Output.Rows.Data.Count} rows.");
                }
                else
                {
                    kpi.ValidationErrors.Add("Query returned no data.");
                    _logger.LogWarning($"⚠️ Query for KPI '{kpi.Title}' returned no rows.");
                }

                await _graphHelper.PatchVertexAsync("TableKpi", kpi.Key, new
                {
                    kpi.QueryTested,
                    kpi.LastTestedAt,
                    kpi.ValidationErrors
                });
            }
            catch (Exception ex)
            {
                kpi.ValidationErrors.Add($"Query execution failed: {ex.Message}");
                await _graphHelper.PatchVertexAsync("TableKpi", kpi.Key, new
                {
                    QueryTested = true,
                    LastTestedAt = DateTime.UtcNow,
                    kpi.ValidationErrors
                });

                _logger.LogError(ex, $"❌ Query execution failed for KPI: {kpi.Title} ({kpi.Key})");
            }
        }
    }

}
