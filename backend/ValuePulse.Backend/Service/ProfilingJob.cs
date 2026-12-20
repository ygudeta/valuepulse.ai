using System.Text.Json;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;

namespace ValuePulse.Backend.API.Service
{
    public class ProfilingJob : BackgroundService
    {
        private readonly ILogger<ProfilingJob> _logger;
        private readonly IServiceProvider _serviceProvider;
        private readonly ArangoGraphService _graphHelper;
        private GlossaryGenerationService _glossaryGenerator;

        public ProfilingJob(
            ILogger<ProfilingJob> logger,
            IServiceProvider serviceProvider,
            ArangoGraphService graphHelper)
        {
            _logger = logger;
            _serviceProvider = serviceProvider;
            _graphHelper = graphHelper;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("ProfilingJob started.");

            while (!stoppingToken.IsCancellationRequested)
            {
                using var scope = _serviceProvider.CreateScope();

                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                _glossaryGenerator = scope.ServiceProvider.GetRequiredService<GlossaryGenerationService>();

                try
                {
                    var tasks = await _graphHelper.GetPendingProfilingTasksAsync();
                    if (tasks.Any())
                    {
                        _logger.LogInformation($"Found {tasks.Count()} pending profiling tasks.");
                    }

                    foreach (var task in tasks)
                    {
                        if (stoppingToken.IsCancellationRequested) break;

                        try
                        {
                            _logger.LogInformation($"🔍 Processing profiling task for table: {task.TargetTableFullName} ({task.Key})");
                            //await _graphHelper.UpdateVertexAsync($"ProfilingTask/{task.Key}", new { Status = "Running", LastAttemptedAt = DateTime.UtcNow, AttemptCount = task.AttemptCount + 1 });

                            
                            task.Status = "Running";
                            task.LastAttemptedAt = DateTime.UtcNow;
                            task.AttemptCount += 1;
                            await _graphHelper.UpdateVertexAsync<ProfilingTaskVertex>("ProfilingTask", task.Key, task);

                            var dbVertex = await _graphHelper.GetDatabaseByTableIdAsync(task.TargetTableId);
                            if (dbVertex == null || string.IsNullOrEmpty(dbVertex.ConnectionId))
                            {
                                throw new Exception($"Could not find database or connection info for table ID {task.TargetTableId}");
                            }

                            var connection = await context.Connections.FindAsync(long.Parse(dbVertex.ConnectionId));
                            if (connection == null)
                            {
                                throw new Exception($"Connection not found for ID {dbVertex.ConnectionId}");
                            }

                            await ExecuteAndProcessProfilingTaskAsync(task, connection, stoppingToken, scope);
                        }
                        catch (Exception ex)
                        {
                            //await _graphHelper.UpdateVertexAsync($"ProfilingTask/{task.Key}", new { Status = "Failed", ErrorMessage = ex.Message });


                            task.Status = "Failed";
                            task.ErrorMessage = ex.Message;
                            await _graphHelper.UpdateVertexAsync<ProfilingTaskVertex>("ProfilingTask", task.Key, task);

                            _logger.LogError(ex, $"❌ Failed to process profiling task {task.Key} for table {task.TargetTableFullName}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unexpected error in the main ProfilingJob execution loop.");
                }

                await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
            }

            _logger.LogInformation("ProfilingJob stopped.");
        }

        private async Task ExecuteAndProcessProfilingTaskAsync(ProfilingTaskVertex task, ConnectionDB conn, CancellationToken ct, IServiceScope scope)
        {
            var queryRequest = new QueryRequestModel
            {
                SystemRun = true, // a platform run (profiling statistics), not a person's query: the masking check for people doesn't apply
                Input = task.ProfilingSql,
                UserId = "ProfilingJob Agent",
                SessionId = $"agent-run-{Guid.NewGuid()}",
                DatabaseId = conn.Id.ToString(),
                TableId = task.TargetTableId,
                Dialect = task.SqlDialect
            };

            var platform = conn.PlatformName.ToLowerInvariant();
            var result = platform switch
            {
                "postgresql" => await scope.ServiceProvider.GetRequiredService<PostgresRepository>().ExecutePostgresQueryAsync(conn, queryRequest, ct),
                "mysql" or "mariadb" => await scope.ServiceProvider.GetRequiredService<MySQLRepository>().ExecuteMySqlQueryAsync(conn, queryRequest, ct),
                "clickhouse" => await scope.ServiceProvider.GetRequiredService<ClickHouseRepository>().ExecuteClickHouseQueryAsync(conn, queryRequest, ct),
                "oracledb" => await scope.ServiceProvider.GetRequiredService<OracleRepository>().ExecuteOracleQueryAsync(conn, queryRequest, ct),
                "mssql" => await scope.ServiceProvider.GetRequiredService<SQLServerRepository>().ExecuteSqlServerQueryAsync(conn, queryRequest, ct),
                "databricks" => await scope.ServiceProvider.GetRequiredService<DatabricksRepository>().ExecuteQuery(conn, queryRequest, ct),
                "snowflake" => await scope.ServiceProvider.GetRequiredService<SnowflakeRepository>().ExecuteQuery(conn, queryRequest, ct),
                "bigquery" => await scope.ServiceProvider.GetRequiredService<BigQueryRepository>().ExecuteQuery(conn, queryRequest, ct),
                _ => throw new NotSupportedException($"Unsupported platform: {platform}")
            };

            if (result?.Output?.Rows?.Data?.Any() != true)
            {
                throw new Exception("Profiling query returned no data.");
            }

            _logger.LogInformation($"✅ Query for task '{task.Key}' returned {result.Output.Rows.Data.Count} rows (profiles).");

            var snapshots = new List<(string columnName, ColumnProfileSnapshotVertex vertex)>();
            long totalRowCount = 0;

            foreach (var row in result.Output.Rows.Data)
            {
                var columnName = row[0]?.ToString();
                if (string.IsNullOrEmpty(columnName)) continue;

                var totalCountForRow = long.TryParse(row[1]?.ToString(), out var tc) ? tc : (long?)null;
                if (totalRowCount == 0 && totalCountForRow.HasValue)
                {
                    totalRowCount = totalCountForRow.Value;
                }

                var snapshot = new ColumnProfileSnapshotVertex
                {
                    ProfiledAt = DateTime.UtcNow,
                    ColumnName = columnName,
                    NullCount = long.TryParse(row[2]?.ToString(), out var nc) ? nc : null,
                    DistinctCount = long.TryParse(row[3]?.ToString(), out var dc) ? dc : null,
                    MinValue = row[4]?.ToString(),
                    MaxValue = row[5]?.ToString(),
                    AverageValue = double.TryParse(row[6]?.ToString(), out var avg) ? avg : null,
                    StdDev = double.TryParse(row[7]?.ToString(), out var std) ? std : null,
                    P25_Value = row[8]?.ToString(),
                    P50_Value = row[9]?.ToString(),
                    P75_Value = row[10]?.ToString(),
                    MinLength = int.TryParse(row[11]?.ToString(), out var minL) ? minL : null,
                    MaxLength = int.TryParse(row[12]?.ToString(), out var maxL) ? maxL : null,
                    AvgLength = double.TryParse(row[13]?.ToString(), out var avgL) ? avgL : null,
                };

                if (snapshot.NullCount.HasValue && totalCountForRow.HasValue && totalCountForRow.Value > 0)
                    snapshot.NullPercentage = (double)snapshot.NullCount.Value / totalCountForRow.Value;
                if (snapshot.DistinctCount.HasValue && totalCountForRow.HasValue && totalCountForRow.Value > 0)
                    snapshot.Cardinality = (double)snapshot.DistinctCount.Value / totalCountForRow.Value;

                snapshots.Add((columnName, snapshot));
            }

            var allExecutionStatuses = new List<string>();

            foreach (var (columnName, profileSnapshot) in snapshots)
            {
                if (string.IsNullOrEmpty(columnName)) continue;

                var columnId = await _graphHelper.FindColumnIdByNameAsync(task.TargetTableId, columnName);
                if (columnId == null)
                {
                    _logger.LogWarning($"⚠️ Could not find column '{columnName}' for table ID '{task.TargetTableId}'. Skipping profile snapshot and DQ execution.");
                    continue;
                }

                var snapshotId = await _graphHelper.CreateVertexAsync("ColumnProfileSnapshot", profileSnapshot);
                await _graphHelper.CreateEdgeAsync("MetadataGraph", "PROFILE_OF", new ProfileOfEdge { From = snapshotId, To = columnId });

                await ExecuteColumnDQRulesAsync(columnId, snapshotId, profileSnapshot, task.TargetTableFullName, columnName, totalRowCount, allExecutionStatuses);
            }

            _logger.LogInformation("Aggregating results and creating quality profile run summary for table {TableId}", task.TargetTableId);

            var profileRun = new QualityProfileRunVertex
            {
                Name = $"Profile Run - {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}",
                CreatedAt = DateTime.UtcNow,
                TargetTableId = task.TargetTableId,
                PassedCount = allExecutionStatuses.Count(s => s == "Success"),
                FailedCount = allExecutionStatuses.Count(s => s == "Failed"),
                WarningCount = allExecutionStatuses.Count(s => s == "Warning"), // Placeholder
                SkippedCount = allExecutionStatuses.Count(s => s == "Skipped" || s == "Error")
            };

            var profileRunId = await _graphHelper.CreateVertexAsync("QualityProfileRun", profileRun);
            await _graphHelper.CreateEdgeAsync("MetadataGraph", "HAS_PROFILE_RUN", new HasProfileRunEdge { From = task.TargetTableId, To = profileRunId });

            //await _graphHelper.UpdateVertexAsync($"ProfilingTask/{task.Key}", new { Status = "Completed", CompletedAt = DateTime.UtcNow, ErrorMessage = (string)null });

            task.Status = "Completed";
            task.CompletedAt = DateTime.UtcNow;
            task.ErrorMessage = null;

            await _graphHelper.UpdateVertexAsync<ProfilingTaskVertex>("ProfilingTask", task.Key, task);
            try
            {
                _logger.LogInformation($"✍️ Generating business glossary for table: {task.TargetTableFullName}");
                await _glossaryGenerator.GenerateAndSaveGlossaryAsync(task.TargetTableId);
                _logger.LogInformation($"✅ Successfully generated and saved glossary for {task.TargetTableFullName}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Failed to generate glossary for table {task.TargetTableFullName}. The profiling task itself was successful.");
            }
        }

        private async Task ExecuteColumnDQRulesAsync(string columnId, string snapshotId, ColumnProfileSnapshotVertex profile, string tableFullName, string columnName, long totalRowCount, List<string> executionStatuses)
        {
            var rules = await _graphHelper.GetRulesForColumnAsync(columnId);
            if (!rules.Any()) return;

            _logger.LogInformation($"Executing {rules.Count} DQ rule(s) for column '{columnName}'.");

            foreach (var rule in rules)
            {
                var (status, measuredValue) = EvaluateRule(rule, profile, totalRowCount);
                executionStatuses.Add(status);

                var execution = new DQExecutionVertex
                {
                    ExecutedAt = DateTime.UtcNow,
                    Status = status,
                    MeasuredValue = measuredValue
                };
                var executionId = await _graphHelper.CreateVertexAsync("DQExecution", execution);

                await _graphHelper.CreateEdgeAsync("MetadataGraph", "EXECUTION_OF", new ExecutionOfEdge { From = executionId, To = rule.Id });
                await _graphHelper.CreateEdgeAsync("MetadataGraph", "BASED_ON", new BasedOnEdge { From = executionId, To = snapshotId });

                if (status == "Failed")
                {
                    _logger.LogWarning($"🔥 DQ Violation: Rule '{rule.RuleDefinitionId}' failed for column '{columnName}'. Measured value: {measuredValue}");
                    var violation = new DQViolationVertex
                    {
                        Title = $"Rule '{rule.RuleDefinitionId}' violated on column '{tableFullName}.{columnName}'",
                        ViolationType = rule.RuleDefinitionId,
                        DetectedAt = DateTime.UtcNow,
                        LastSeenAt = DateTime.UtcNow,
                        Severity = "Warning",
                        Status = "Open"
                    };
                    var violationId = await _graphHelper.CreateVertexAsync("DQViolation", violation);
                    await _graphHelper.CreateEdgeAsync("MetadataGraph", "TRIGGERED_BY", new TriggeredByEdge { From = violationId, To = executionId });
                }
            }
        }

        private (string Status, double? MeasuredValue) EvaluateRule(DQRuleVertex rule, ColumnProfileSnapshotVertex profile, long totalRowCount)
        {
            try
            {
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

                switch (rule.RuleDefinitionId?.ToLowerInvariant())
                {
                    case "completeness":
                        {
                            if (!profile.NullPercentage.HasValue) return ("Skipped", null);
                            var conditions = JsonSerializer.Deserialize<CompletenessConditions>(rule.ConfiguredConditionsJson, options);
                            if (conditions?.NullCheck != "enabled") return ("Skipped", null);

                            var measured = profile.NullPercentage.Value;
                            bool success = measured == 0;
                            if (conditions.MaxMissing.HasValue)
                            {
                                success = (profile.NullCount ?? 0) <= conditions.MaxMissing.Value;
                            }
                            return success ? ("Success", measured) : ("Failed", measured);
                        }

                    case "uniqueness":
                        {
                            if (!profile.Cardinality.HasValue) return ("Skipped", null);
                            var measured = profile.Cardinality.Value;
                            return measured == 1.0 ? ("Success", measured) : ("Failed", measured);
                        }

                    case "conformity":
                    case "accuracy":
                    case "consistency":
                    case "timeliness":
                        return ("Skipped", null);

                    default:
                        _logger.LogWarning($"Evaluation logic skipped for rule '{rule.RuleDefinitionId}' ({rule.Key}). Rule definition ID was '{rule.RuleDefinitionId ?? "NULL"}'.");
                        return ("Skipped", null);
                }
            }
            catch (JsonException jsonEx)
            {
                _logger.LogError(jsonEx, $"Error parsing parameters for rule '{rule.RuleDefinitionId}' ({rule.Key}). Conditions: {rule.ConfiguredConditionsJson}");
                return ("Error", null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error evaluating rule '{rule.RuleDefinitionId}' ({rule.Key}).");
                return ("Error", null);
            }
        }

        #region DTOs for Rule Evaluation
        public class CompletenessConditions
        {
            public string NullCheck { get; set; }
            public int? MaxMissing { get; set; }
        }
        #endregion
    }
}