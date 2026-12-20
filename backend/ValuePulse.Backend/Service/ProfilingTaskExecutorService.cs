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
    /// <summary>
    /// A background service that polls for and executes pending profiling tasks.
    /// This service acts as the "worker" in the scheduling/execution architecture.
    /// </summary>
    public class ProfilingTaskExecutorService : BackgroundService
    {
        private readonly ILogger<ProfilingTaskExecutorService> _logger;
        private readonly IServiceProvider _serviceProvider;
        private GlossaryGenerationService _glossaryGenerator;

        public ProfilingTaskExecutorService(
            ILogger<ProfilingTaskExecutorService> logger,
            IServiceProvider serviceProvider)
        {
            _logger = logger;
            _serviceProvider = serviceProvider;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("ProfilingTaskExecutorService started.");

            while (!stoppingToken.IsCancellationRequested)
            {
                using var scope = _serviceProvider.CreateScope();

                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                _glossaryGenerator = scope.ServiceProvider.GetRequiredService<GlossaryGenerationService>();
                var graphHelper = scope.ServiceProvider.GetRequiredService<ArangoGraphService>();

                try
                {
                    var tasks = await graphHelper.GetPendingProfilingTasksAsync();
                    if (tasks.Any())
                    {
                        _logger.LogInformation("Found {TaskCount} pending profiling tasks.", tasks.Count());
                    }

                    foreach (var task in tasks)
                    {
                        if (stoppingToken.IsCancellationRequested) break;

                        try
                        {
                            _logger.LogInformation("Processing profiling task {TaskKey} for table: {TableName}", task.Key, task.TargetTableFullName);

                            task.Status = "Running";
                            task.LastAttemptedAt = DateTime.UtcNow;
                            task.AttemptCount = task.AttemptCount + 1;
                            await graphHelper.UpdateVertexAsync<ProfilingTaskVertex>("ProfilingTask", task.Key, task);
                             
                            var dbVertex = await graphHelper.GetDatabaseByTableIdAsync(task.TargetTableId);
                            if (dbVertex == null || string.IsNullOrEmpty(dbVertex.ConnectionId))
                            {
                                throw new Exception($"Could not find database or connection info for table ID {task.TargetTableId}");
                            }

                            var connection = await context.Connections.FindAsync(long.Parse(dbVertex.ConnectionId));
                            if (connection == null)
                            {
                                throw new Exception($"Connection not found for ID {dbVertex.ConnectionId}");
                            }

                            await ExecuteAndProcessProfilingTaskAsync(task, connection, stoppingToken, scope, graphHelper);
                        }
                        catch (Exception ex)
                        {
                            task.Status = "Failed";
                            task.ErrorMessage = ex.Message.ToString();  
                            await graphHelper.UpdateVertexAsync<ProfilingTaskVertex>("ProfilingTask", task.Key, task); 

                            _logger.LogError(ex, "Failed to process profiling task {TaskKey} for table {TableName}", task.Key, task.TargetTableFullName);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unexpected error in the main ProfilingTaskExecutorService execution loop.");
                }

                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }

            _logger.LogInformation("ProfilingTaskExecutorService stopped.");
        }

        private async Task ExecuteAndProcessProfilingTaskAsync(ProfilingTaskVertex task, ConnectionDB conn, CancellationToken ct, IServiceScope scope, ArangoGraphService graphHelper)
        {
            var queryRequest = new QueryRequestModel
            {
                SystemRun = true, // a platform run (profiling statistics), not a person's query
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
                "databricks" => await scope.ServiceProvider.GetRequiredService<DatabricksRepository>().ExecuteProfilingQuery(conn, queryRequest, ct),
                "snowflake" => await scope.ServiceProvider.GetRequiredService<SnowflakeRepository>().ExecuteQuery(conn, queryRequest, ct),
                "bigquery" => await scope.ServiceProvider.GetRequiredService<BigQueryRepository>().ExecuteProfilingQuery(conn, queryRequest, ct),
                _ => throw new NotSupportedException($"Unsupported platform: {platform}")
            };

            if (result?.Output?.Rows?.Data?.Any() != true)
            {
                throw new Exception("Profiling query returned no data.");
            }

            _logger.LogInformation("Query for task '{TaskKey}' returned {RowCount} rows (profiles).", task.Key, result.Output.Rows.Data.Count);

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

                var columnId = await graphHelper.FindColumnIdByNameAsync(task.TargetTableId, columnName);
                if (columnId == null)
                {
                    _logger.LogWarning("Could not find column '{ColumnName}' for table ID '{TableId}'. Skipping profile snapshot and DQ execution.", columnName, task.TargetTableId);
                    continue;
                }

                var snapshotId = await graphHelper.CreateVertexAsync("ColumnProfileSnapshot", profileSnapshot);
                await graphHelper.CreateEdgeAsync("MetadataGraph", "PROFILE_OF", new ProfileOfEdge { From = snapshotId, To = columnId });

                await ExecuteColumnDQRulesAsync(columnId, snapshotId, profileSnapshot, task.TargetTableFullName, columnName, totalRowCount, allExecutionStatuses, graphHelper);
            }

            _logger.LogInformation("Aggregating results and creating quality profile run summary for table {TableId}", task.TargetTableId);

            var profileRunResult = new QualityProfileRunVertex
            {
                Name = $"Execution - {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}",
                CreatedAt = DateTime.UtcNow,
                TargetTableId = task.TargetTableId,
                PassedCount = allExecutionStatuses.Count(s => s == "Success"),
                FailedCount = allExecutionStatuses.Count(s => s == "Failed"),
                WarningCount = allExecutionStatuses.Count(s => s == "Warning"),
                SkippedCount = allExecutionStatuses.Count(s => s == "Skipped" || s == "Error"),
                Note = $"Execution triggered by profile {task.TriggeredByProfileId}"
            };

            var profileRunResultId = await graphHelper.CreateVertexAsync("QualityProfileRun", profileRunResult);

            if (!string.IsNullOrEmpty(task.TriggeredByProfileId))
            {
                // Create an edge linking this execution result back to the original configuration that scheduled it.
                await graphHelper.CreateEdgeAsync("MetadataGraph", "RESULT_OF", new BaseEdge { From = profileRunResultId, To = task.TriggeredByProfileId });

                // Update the original profile configuration with a link to this latest run.
                task.TriggeredByProfileId = profileRunResultId; 
                await graphHelper.UpdateVertexAsync<ProfilingTaskVertex>("ProfilingTask", task.Key, task);

                //await graphHelper.UpdateVertexAsync(task.TriggeredByProfileId, new { LastExecutionRunId = profileRunResultId });
                _logger.LogInformation("Updated profile '{ProfileId}' with the latest execution run ID '{RunId}'.", task.TriggeredByProfileId, profileRunResultId);
            }

            await graphHelper.CreateEdgeAsync("MetadataGraph", "HAS_PROFILE_RUN", new HasProfileRunEdge { From = task.TargetTableId, To = profileRunResultId });

            task.Status = "Completed";
            task.CompletedAt = DateTime.UtcNow;
            task.ErrorMessage = null;
            await graphHelper.UpdateVertexAsync<ProfilingTaskVertex>("ProfilingTask", task.Key, task);

            //await graphHelper.UpdateVertexAsync($"ProfilingTask/{task.Key}", new { Status = "Completed", CompletedAt = DateTime.UtcNow, ErrorMessage = (string)null });

            
        }

        private async Task ExecuteColumnDQRulesAsync(string columnId, string snapshotId, ColumnProfileSnapshotVertex profile, string tableFullName, string columnName, long totalRowCount, List<string> executionStatuses, ArangoGraphService graphHelper)
        {
            var rules = await graphHelper.GetRulesForColumnAsync(columnId);
            if (!rules.Any()) return;

            _logger.LogInformation("Executing {RuleCount} DQ rule(s) for column '{ColumnName}'.", rules.Count, columnName);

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
                var executionId = await graphHelper.CreateVertexAsync("DQExecution", execution);

                await graphHelper.CreateEdgeAsync("MetadataGraph", "EXECUTION_OF", new ExecutionOfEdge { From = executionId, To = rule.Id });
                await graphHelper.CreateEdgeAsync("MetadataGraph", "BASED_ON", new BasedOnEdge { From = executionId, To = snapshotId });

                if (status == "Failed")
                {
                    _logger.LogWarning("DQ Violation: Rule '{RuleDefId}' failed for column '{ColumnName}'. Measured value: {MeasuredValue}", rule.RuleDefinitionId, columnName, measuredValue);
                    var violation = new DQViolationVertex
                    {
                        Title = $"Rule '{rule.RuleDefinitionId}' violated on column '{tableFullName}.{columnName}'",
                        ViolationType = rule.RuleDefinitionId,
                        DetectedAt = DateTime.UtcNow,
                        LastSeenAt = DateTime.UtcNow,
                        Severity = "Warning", // This could be configurable in the future
                        Status = "Open"
                    };
                    var violationId = await graphHelper.CreateVertexAsync("DQViolation", violation);
                    await graphHelper.CreateEdgeAsync("MetadataGraph", "TRIGGERED_BY", new TriggeredByEdge { From = violationId, To = executionId });
                }
            }
        }

        //private (string Status, double? MeasuredValue) EvaluateRule(DQRuleVertex rule, ColumnProfileSnapshotVertex profile, long totalRowCount)
        //{
        //    try
        //    {
        //        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        //        switch (rule.RuleDefinitionId?.ToLowerInvariant())
        //        {
        //            case "completeness":
        //                {
        //                    if (!profile.NullPercentage.HasValue) return ("Skipped", null);
        //                    var conditions = JsonSerializer.Deserialize<CompletenessConditions>(rule.ConfiguredConditionsJson, options);
        //                    if (conditions?.NullCheck != "enabled") return ("Skipped", null);

        //                    var measured = profile.NullPercentage.Value;
        //                    bool success = measured == 0;
        //                    if (conditions.MaxMissing.HasValue)
        //                    {
        //                        success = (profile.NullCount ?? 0) <= conditions.MaxMissing.Value;
        //                    }
        //                    return success ? ("Success", measured) : ("Failed", measured);
        //                }

        //            case "uniqueness":
        //                {
        //                    if (!profile.Cardinality.HasValue) return ("Skipped", null);
        //                    var measured = profile.Cardinality.Value;
        //                    return measured == 1.0 ? ("Success", measured) : ("Failed", measured);
        //                }

        //            case "conformity":
        //            case "accuracy":
        //            case "consistency":
        //            case "timeliness":
        //                return ("Skipped", null);

        //            default:
        //                _logger.LogWarning("Evaluation logic skipped for rule '{RuleDefId}' ({RuleKey}).", rule.RuleDefinitionId, rule.Key);
        //                return ("Skipped", null);
        //        }
        //    }
        //    catch (JsonException jsonEx)
        //    {
        //        _logger.LogError(jsonEx, "Error parsing parameters for rule '{RuleDefId}' ({RuleKey}). Conditions: {Conditions}", rule.RuleDefinitionId, rule.Key, rule.ConfiguredConditionsJson);
        //        return ("Error", null);
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, "Error evaluating rule '{RuleDefId}' ({RuleKey}).", rule.RuleDefinitionId, rule.Key);
        //        return ("Error", null);
        //    }
        //}

        private (string Status, double? MeasuredValue) EvaluateRule(DQRuleVertex rule, ColumnProfileSnapshotVertex profile, long totalRowCount)
        {
            try
            {
                var conditions = new RuleConditionHelper(rule.ConfiguredConditionsJson);

                switch (rule.RuleDefinitionId?.ToLowerInvariant())
                {
                    case "completeness":
                        {
                            if (conditions.GetValue<string>("nullCheck") != "enabled") return ("Skipped", null);
                            if (!profile.NullPercentage.HasValue) return ("Skipped", null);

                            var measured = profile.NullPercentage.Value;
                            var maxMissing = conditions.GetValue<long?>("maxMissing");

                            // If maxMissing is defined, it is the primary success criteria.
                            bool success = maxMissing.HasValue
                                ? (profile.NullCount ?? 0) <= maxMissing.Value
                                : measured == 0; // Otherwise, we expect zero nulls.

                            return success ? ("Success", measured) : ("Failed", measured);
                        }

                    case "uniqueness":
                        {
                            if (!profile.Cardinality.HasValue) return ("Skipped", null);
                            var measured = profile.Cardinality.Value;
                            // Using a small tolerance for floating-point comparison.
                            bool success = Math.Abs(measured - 1.0) < 1e-9;
                            return success ? ("Success", measured) : ("Failed", measured);
                        }

                    case "plausibility":
                        {
                            var minCondition = conditions.GetValue<double?>("minValue");
                            var maxCondition = conditions.GetValue<double?>("maxValue");

                            if (!minCondition.HasValue && !maxCondition.HasValue) return ("Skipped", null);

                            bool minCheckPassed = true;
                            bool maxCheckPassed = true;

                            if (minCondition.HasValue && TryParseProfileValue(profile.MinValue, out var profileMin))
                            {
                                minCheckPassed = profileMin >= minCondition.Value;
                            }

                            if (maxCondition.HasValue && TryParseProfileValue(profile.MaxValue, out var profileMax))
                            {
                                maxCheckPassed = profileMax <= maxCondition.Value;
                            }

                            // Measured value is complex here; we return 1.0 for success, 0.0 for failure.
                            bool success = minCheckPassed && maxCheckPassed;
                            return success ? ("Success", 1.0) : ("Failed", 0.0);
                        }

                    case "timeliness":
                        {
                            var maxAgeDays = conditions.GetValue<int?>("maxAgeDays");
                            if (!maxAgeDays.HasValue) return ("Skipped", null);

                            if (string.IsNullOrEmpty(profile.MaxValue) || !DateTime.TryParse(profile.MaxValue, out var maxDate))
                            {
                                // Can't determine age if the max value isn't a valid date.
                                return ("Skipped", null);
                            }

                            var measuredAge = (DateTime.UtcNow - maxDate.ToUniversalTime()).TotalDays;
                            bool success = measuredAge <= maxAgeDays.Value;

                            return success ? ("Success", measuredAge) : ("Failed", measuredAge);
                        }

                    // --- The following rules require enhancements to the profiling query ---
                    // The current ColumnProfileSnapshotVertex does not contain the necessary metrics
                    // (e.g., non-conforming count, foreign key violation count) to evaluate them.
                    // They are marked as "Skipped" until the profiling task can provide this data.

                    case "conformity":
                        // TO-DO: To evaluate conformity (regex or allowed values), the profiling SQL must be
                        // enhanced to return a 'non_conforming_count'. The evaluation would then be:
                        // `bool success = non_conforming_count == 0;`
                        // For now, this check cannot be performed.
                        _logger.LogTrace("Skipping 'conformity' rule for {ColumnName}. Profiling data not available.", profile.ColumnName);
                        return ("Skipped", null);

                    case "validity":
                    case "integrity":
                        // TO-DO: To evaluate validity (lookup table) or integrity (foreign key), the profiling SQL
                        // needs to perform a LEFT JOIN against the reference table and count rows that
                        // do not find a match. This is a targeted, cross-table query beyond a simple profile.
                        _logger.LogTrace("Skipping '{RuleDefId}' rule for {ColumnName}. Cross-table checks not supported by standard profiling.", rule.RuleDefinitionId, profile.ColumnName);
                        return ("Skipped", null);

                    case "consistency":
                    case "accuracy":
                        // TO-DO: These are the most complex rules. Consistency may require cross-system checks,
                        // and accuracy requires a "source of truth". These typically require custom-written
                        // DQ jobs rather than evaluation against a standard profile.
                        _logger.LogTrace("Skipping '{RuleDefId}' rule for {ColumnName}. Evaluation logic is application-specific.", rule.RuleDefinitionId, profile.ColumnName);
                        return ("Skipped", null);

                    default:
                        _logger.LogWarning("Evaluation logic not implemented for rule '{RuleDefId}' on rule key {RuleKey}.", rule.RuleDefinitionId, rule.Key);
                        return ("Skipped", null);
                }
            }
            catch (JsonException jsonEx)
            {
                _logger.LogError(jsonEx, "Error parsing JSON conditions for rule '{RuleDefId}' ({RuleKey}). Conditions: {Conditions}", rule.RuleDefinitionId, rule.Key, rule.ConfiguredConditionsJson);
                return ("Error", null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An unexpected error occurred while evaluating rule '{RuleDefId}' ({RuleKey}).", rule.RuleDefinitionId, rule.Key);
                return ("Error", null);
            }
        }


        /// <summary>
        /// A simple helper to parse string values from the profile snapshot into comparable doubles.
        /// It can handle both numeric and DateTime strings.
        /// </summary>
        /// <param name="value">The string value from the snapshot (e.g., "2025-10-17" or "123.45").</param>
        /// <param name="result">The parsed value, represented as a double.</param>
        /// <returns>True if parsing was successful.</returns>
        private bool TryParseProfileValue(string? value, out double result)
        {
            result = 0;
            if (value == null) return false;

            // First, try to parse as a number
            if (double.TryParse(value, out result))
            {
                return true;
            }

            // Next, try to parse as a date and use Ticks for comparison
            if (DateTime.TryParse(value, out var dateValue))
            {
                result = dateValue.Ticks;
                return true;
            }

            return false;
        }
        public class CompletenessConditions
        {
            public string NullCheck { get; set; }
            public int? MaxMissing { get; set; }
        }
    }
}

