using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Repository.DataQuality;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository.Graph;


namespace ValuePulse.Backend.Services.DataQuality
{
    public class RepositoryQualityLoader
    {
        private readonly ArangoGraphService _arangoService;

        public RepositoryQualityLoader(ArangoGraphService arangoService)
        {
            _arangoService = arangoService;
        }

        //public async Task<RepositoryQuality?> LoadRepositoryQualityAsync(string repositoryId)
        //{
        //    // 1. Get Table and Columns
        //    var tableWithColumns = await _arangoService.GetTableWithColumnsByIdAsync(repositoryId);
        //    if (tableWithColumns?.Table == null) return null;

        //    var columns = tableWithColumns.Columns;
        //    var tableId = tableWithColumns.Table.Id;

        //    // 2. Get Run History
        //    var allRuns = await _arangoService.GetProfileRunsForTableAsync(tableId);

        //    // Order by date to calculate trends and find the latest
        //    var sortedRuns = allRuns.OrderBy(r => r.CreatedAt).ToList();
        //    var latestRun = sortedRuns.LastOrDefault();

        //    if (latestRun == null) return new RepositoryQuality(); // Return empty if no runs

        //    // --- DATA GATHERING ---

        //    var definitions = new List<DefinitionQuality>();

        //    // We need to aggregate rule results across all columns to build the "Rules" section
        //    // Keys: "Completeness", "Accuracy", etc. -> Values: {Passed, Failed}
        //    var ruleAggregator = new Dictionary<string, (long Passed, long Failed, long Warning)>();
        //    InitializeRuleCategories(ruleAggregator);

        //    // 3. Process Columns & Find Matching Snapshots (Your specific pattern)
        //    foreach (var column in columns)
        //    {
        //        // Fetch history for this column
        //        var allSnapshots = await _arangoService.GetSnapshotsForColumnAsync(column.Id);

        //        // Find the snapshot that belongs to the latest run based on time proximity (< 600s)
        //        var relevantSnapshot = allSnapshots
        //             //.Where(s => Math.Abs((s.ProfiledAt - latestRun.CreatedAt).TotalSeconds) < 600)
        //             .Where(s => Math.Abs((s.ProfiledAt - latestRun.CreatedAt).TotalSeconds) < 600)
        //            .OrderByDescending(s => s.ProfiledAt)
        //            .FirstOrDefault();

        //        if (relevantSnapshot != null)
        //            latestRun.RowCount = relevantSnapshot.TotalCount;
        //        else
        //            latestRun.RowCount = 0;

        //        // Build the Definition Data
        //        var defQuality = MapSnapshotToDefinition(column, relevantSnapshot, latestRun.RowCount);
        //        definitions.Add(defQuality);

        //        // Aggregate Rule Metrics from this snapshot
        //        if (relevantSnapshot != null && relevantSnapshot.RuleMetrics != null)
        //        {
        //            AggregateRuleMetrics(ruleAggregator, relevantSnapshot.RuleMetrics, latestRun.RowCount);
        //        }
        //    }

        //    // --- SECTION BUILDING ---

        //    // A. Integrity Metrics (Charts)
        //    var integrity = CalculateIntegrityMetrics(sortedRuns);

        //    // B. Counts (Rows over time)
        //    //var countMetric = new CountMetric
        //    //{
        //    //    Label = "rows",
        //    //    Data = sortedRuns.Select(r => new TimeSeriesValue
        //    //    {
        //    //        Date = r.CreatedAt,
        //    //        Value = r.RowCount
        //    //    }).ToList()
        //    //};

        //    var countMetric = BuildDailyCountMetric(sortedRuns);

        //    // C. Analyzed Stats
        //    var analyzed = new List<AnalyzedMetric>
        //    {
        //        new() { Label = "columns", Value = columns.Count.ToString() },
        //        new() { Label = "rows", Value = FormatNumber(latestRun.RowCount) },
        //        new() { Label = "checks", Value = (latestRun.PassedCount + latestRun.FailedCount + latestRun.WarningCount).ToString() }
        //    };

        //    // D. Rules Summary
        //    var rulesSummary = BuildRulesSummary(ruleAggregator);

        //    // E. Summary Text
        //    var summaryText = GenerateTextSummary(latestRun.RowCount, integrity, sortedRuns);

        //    return new RepositoryQuality
        //    {
        //        Summary = summaryText,
        //        Integrity = integrity,
        //        Counts = countMetric,
        //        Rows = sortedRuns.Select(r => new RowHistoryEntry { Date = r.CreatedAt, Count = r.RowCount }).ToList(),
        //        Analyzed = analyzed,
        //        Rules = rulesSummary,
        //        Definitions = definitions
        //    };
        //}

        public async Task<RepositoryQuality?> LoadRepositoryQualityAsync(string repositoryId)
        {
            // 1. Get Table and Columns
            var tableWithColumns = await _arangoService.GetTableWithColumnsByIdAsync(repositoryId);
            if (tableWithColumns?.Table == null) return null;

            var columns = tableWithColumns.Columns;
            var tableId = tableWithColumns.Table.Id;

            // 2. Get Run History
            var allRuns = await _arangoService.GetProfileRunsForTableAsync(tableId);

            // Order by date to calculate trends and find the latest
            // run records only: a profile's own record ("Active", the definition) is not a run
            var everyRun = allRuns.Where(r => !string.Equals(r.Status, "Active", StringComparison.OrdinalIgnoreCase))
                .OrderBy(r => r.CreatedAt).ToList();
            var newest = everyRun.LastOrDefault();
            // statistics come from completed runs; a failed run is reported, not shown as data
            var sortedRuns = everyRun.Where(r => !string.Equals(r.Status, "failed", StringComparison.OrdinalIgnoreCase)).ToList();
            var latestRun = sortedRuns.LastOrDefault();

            if (latestRun == null)
                return newest == null ? new RepositoryQuality() : new RepositoryQuality
                {
                    LastRun = new QualityRunInfo { At = newest.CreatedAt, Status = "failed", Error = newest.Error }
                };

            // --- DATA GATHERING ---

            var definitions = new List<DefinitionQuality>();

            // We need to aggregate rule results across all columns to build the "Rules" section
            // Keys: "Completeness", "Accuracy", etc. -> Values: {Passed, Failed}
            var ruleAggregator = new Dictionary<string, (long Passed, long Failed, long Warning)>();
            InitializeRuleCategories(ruleAggregator);

            var activeProfiles = (await _arangoService.GetActiveQualityProfilesAsync()).Where(p => p.TargetTableId == tableId).ToList();

            // 3. Process Columns & Find Matching Snapshots
            var columnRows = new List<(ColumnVertex column, ColumnProfileSnapshotVertex? snap, IEnumerable<DQRuleVertex> rules)>();
            long tableRowCount = 0;

            foreach (var column in columns)
            {
                var allSnapshots = await _arangoService.GetSnapshotsForColumnAsync(column.Id);
                // the checks the table's active profiles run (what the run measured); a column's own rules only when no profile has any
                var rulesForColumn = new List<DQRuleVertex>();
                foreach (var p in activeProfiles)
                    rulesForColumn.AddRange(await _arangoService.GetRulesForColumnForProfileAsync(column.Id, p.Id));
                if (rulesForColumn.Count == 0)
                    rulesForColumn = (await _arangoService.GetRulesForColumnAsync(column.Id)).ToList();
                // the same check twice (e.g. saved by two profiles) counts once
                rulesForColumn = rulesForColumn
                    .GroupBy(r => $"{r.RuleDefinitionId}|{r.ConfiguredConditionsJson}", StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.OrderByDescending(r => r.Severity == "blocking").First())
                    .ToList();

                // the snapshot of this run: by its batch id, else (older runs) the closest one within 10 minutes
                var relevantSnapshot = (!string.IsNullOrEmpty(latestRun.ExecutionBatchId)
                        ? allSnapshots.Where(s => s.ExecutionBatchId == latestRun.ExecutionBatchId).OrderByDescending(s => s.ProfiledAt).FirstOrDefault()
                        : null)
                    ?? allSnapshots
                        .Where(s => string.IsNullOrEmpty(s.ExecutionBatchId) || string.IsNullOrEmpty(latestRun.ExecutionBatchId))
                        .Where(s => Math.Abs((s.ProfiledAt - latestRun.CreatedAt).TotalSeconds) < 600)
                        .OrderBy(s => Math.Abs((s.ProfiledAt - latestRun.CreatedAt).TotalSeconds))
                        .FirstOrDefault();

                if (relevantSnapshot != null)
                    tableRowCount = Math.Max(tableRowCount, relevantSnapshot.TotalCount);

                columnRows.Add((column, relevantSnapshot, rulesForColumn));
            }

            latestRun.RowCount = tableRowCount;

            foreach (var (column, relevantSnapshot, rulesForColumn) in columnRows)
            {
                var totalRowsForStats = tableRowCount > 0 ? tableRowCount : relevantSnapshot?.TotalCount ?? 0;
                var defQuality = MapSnapshotToDefinition(column, relevantSnapshot, totalRowsForStats);
                definitions.Add(defQuality);

                if (relevantSnapshot != null && rulesForColumn != null && rulesForColumn.Any())
                    AggregateRuleMetrics(ruleAggregator, rulesForColumn, relevantSnapshot, totalRowsForStats);
            }

            // --- SECTION BUILDING ---

            // A. Integrity Metrics (Charts)
            var integrity = CalculateIntegrityMetrics(sortedRuns);

            // B. Counts (Rows over time)
            var countMetric = BuildDailyCountMetric(sortedRuns);

            // C. Analyzed Stats
            var analyzed = new List<AnalyzedMetric>
    {
        new() { Label = "columns", Value = columns.Count.ToString() },
        new() { Label = "rows", Value = FormatNumber(latestRun.RowCount) },
        new() { Label = "checks", Value = (latestRun.PassedCount + latestRun.FailedCount + latestRun.WarningCount).ToString() }
    };

            // D. Rules Summary
            var rulesSummary = BuildRulesSummary(ruleAggregator);

            // E. Summary Text
            var summaryText = GenerateTextSummary(latestRun.RowCount, integrity, sortedRuns);

            // every enabled check, judged on this run's snapshot, worst first
            var checks = new List<QualityCheckResult>();
            foreach (var (column, snap, colRules) in columnRows)
            {
                if (snap == null || colRules == null) continue;
                foreach (var rule in colRules.Where(r => r.IsEnabled))
                {
                    var o = DataQualityRuleEvaluator.EvaluateDetailed(rule, snap, tableRowCount > 0 ? tableRowCount : snap.TotalCount);
                    // the check's issue: its owner, or that it's accepted as expected (then it doesn't count as failing)
                    QualityIssueInfo? issue = null;
                    if (!string.IsNullOrEmpty(rule.OpenViolationKey))
                    {
                        DQViolationVertex? v = null;
                        try { v = await _arangoService.GetVertexByIdAsync<DQViolationVertex>("DQViolation/" + rule.OpenViolationKey); } catch { }
                        if (v != null && v.Status is "Open" or "Accepted")
                        {
                            var stillAccepted = v.Status == "Accepted" && v.AcceptedUntil > DateTime.UtcNow;
                            issue = new QualityIssueInfo { Key = v.Key, Status = stillAccepted ? "Accepted" : "Open", Since = v.DetectedAt, OwnerId = v.OwnerId, OwnerName = v.OwnerName, AcceptedUntil = stillAccepted ? v.AcceptedUntil : null, AcceptReason = stillAccepted ? v.AcceptReason : null, AcceptedBy = stillAccepted ? v.AcceptedBy : null };
                        }
                    }
                    if (o.Status == "Failed" && issue?.Status == "Accepted") o = o with { Status = "Accepted" };
                    checks.Add(new QualityCheckResult
                    {
                        Issue = issue,
                        RuleId = rule.Key,
                        Column = column.Name,
                        Type = rule.RuleDefinitionId ?? "",
                        Severity = string.Equals(rule.Severity, "blocking", StringComparison.OrdinalIgnoreCase) ? "blocking" : "warning",
                        Status = o.Status,
                        FailingRows = o.FailingRows,
                        Detail = o.Detail,
                        ColumnId = column.Key,
                        Conditions = ParseConditions(rule.ConfiguredConditionsJson),
                    });
                }
            }
            int Rank(QualityCheckResult c) => c.Status switch { "Failed" => c.Severity == "blocking" ? 0 : 1, "Error" => 2, "Accepted" => 3, "Unsupported" => 4, "Skipped" => 5, _ => 6 };
            checks = checks.OrderBy(Rank).ThenBy(c => c.Column).ToList();

            return new RepositoryQuality
            {
                LastRun = new QualityRunInfo
                {
                    At = newest!.CreatedAt,
                    Status = string.Equals(newest.Status, "failed", StringComparison.OrdinalIgnoreCase) ? "failed" : "completed",
                    Error = newest.Error,
                    Passed = checks.Count(c => c.Status == "Success"),
                    Failed = checks.Count(c => c.Status == "Failed"),
                    BlockingFailed = checks.Count(c => c.Status == "Failed" && c.Severity == "blocking"),
                    Accepted = checks.Count(c => c.Status == "Accepted"),
                    Errors = checks.Count(c => c.Status == "Error"),
                    Unsupported = checks.Count(c => c.Status == "Unsupported"),
                    Skipped = checks.Count(c => c.Status == "Skipped"),
                    Rows = latestRun.RowCount,
                },
                Checks = checks,
                // the last 20 runs (a failed one included), oldest first
                History = everyRun.TakeLast(20).Select(r => new QualityRunInfo
                {
                    At = r.CreatedAt,
                    Status = string.Equals(r.Status, "failed", StringComparison.OrdinalIgnoreCase) ? "failed" : "completed",
                    Error = r.Error,
                    Passed = r.PassedCount,
                    Failed = r.FailedCount,
                    BlockingFailed = r.BlockingFailedCount,
                    Accepted = r.AcceptedCount,
                    Errors = r.ErrorCount,
                    Unsupported = r.UnsupportedCount,
                    Skipped = r.SkippedCount,
                    Rows = r.RowCount,
                }).ToList(),
                Summary = summaryText,
                Integrity = integrity,
                Counts = countMetric,
                Rows = sortedRuns.Select(r => new RowHistoryEntry { Date = r.CreatedAt, Count = r.RowCount }).ToList(),
                Analyzed = analyzed,
                Rules = rulesSummary,
                Definitions = definitions
            };
        }
        // ---------------------------------------------------------
        // MAPPING HELPERS
        // ---------------------------------------------------------

        private DefinitionQuality MapSnapshotToDefinition(ColumnVertex column, ColumnProfileSnapshotVertex? snapshot, long totalRows)
        {
            var def = new DefinitionQuality
            {
                Id = column.Id,
                Name = column.Name,
                // Simple mapping for UI logic
                Type = ColumnTypes.FromDataType(column.DataType),
            };

            if (snapshot == null)
            {
                // Return basic info if no data for this run
                def.Unique = new QualityStats { Count = "0", Percentage = 0 };
                def.Missing = new QualityStats { Count = "0", Percentage = 0 };
                def.Nulls = new QualityStats { Count = "0", Percentage = 0 };
                return def;
            }

            // Stats parsing
            double.TryParse(snapshot.P50_Value, out double medianVal); // P50 is string in model
            double.TryParse(snapshot.MinValue, out double minVal);
            double.TryParse(snapshot.MaxValue, out double maxVal);

            var numeric = IsNumeric(column.DataType);
            def.Minimum = numeric ? minVal : null;
            def.Maximum = numeric ? maxVal : null;
            // an average of dates is an epoch number, not something to show
            def.Mean = numeric ? snapshot.AverageValue : null;
            def.Median = numeric ? medianVal : null;
            if (!numeric)
            {
                static string? Trim(string? v) => string.IsNullOrEmpty(v) ? null : v.Length > 40 ? v[..40] + "…" : v;
                var isDate = ColumnTypes.FromDataType(column.DataType) is ColumnType.Date or ColumnType.Timestamp;
                string? AsDate(string? v) => DateTime.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var d)
                    ? d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm") : Trim(v);
                def.MinLabel = isDate ? AsDate(snapshot.MinValue) : Trim(snapshot.MinValue);
                def.MaxLabel = isDate ? AsDate(snapshot.MaxValue) : Trim(snapshot.MaxValue);
            }

            // Calculations
            long distinct = snapshot.DistinctCount ?? 0;
            long nulls = snapshot.NullCount ?? 0;

            // Avoid division by zero
            double distinctPct = totalRows > 0 ? Math.Round((double)distinct / totalRows * 100, 2) : 0;
            double nullPct = totalRows > 0 ? Math.Round((double)nulls / totalRows * 100, 2) : 0;

            def.Unique = new QualityStats
            {
                Count = FormatNumber(distinct),
                Percentage = distinctPct
            };

            def.Missing = new QualityStats
            {
                Count = FormatNumber(nulls),
                Percentage = nullPct
            };

            def.Nulls = new QualityStats
            {
                Count = FormatNumber(nulls),
                Percentage = nullPct
            };

            return def;
        }

        private void InitializeRuleCategories(Dictionary<string, (long P, long F, long W)> dict)
        {
            var cats = new[] { "Accuracy", "Completeness", "Conformity", "Consistency", "Timeliness", "Uniqueness", "Plausibility", "Validity", "Integrity" };
            foreach (var c in cats) dict[c] = (0, 0, 0);
        }

        //private void AggregateRuleMetrics(Dictionary<string, (long P, long F, long W)> aggregator, Dictionary<string, long> metrics, long totalRows)
        //{
        //    // Logic: Your RuleMetrics likely stores 'Failed' counts per rule name.
        //    // We assume keys in RuleMetrics map roughly to the categories or specific rules.
        //    // Since we don't have the explicit Rule Definition here, we do a simple string match mapping.

        //    foreach (var kvp in metrics)
        //    {
        //        string ruleName = kvp.Key.ToLower();
        //        long failures = kvp.Value;
        //        long passed = totalRows - failures; // Simple assumption: Rows - Failures = Passed
        //        if (passed < 0) passed = 0;

        //        string category = "Accuracy"; // Default

        //        if (ruleName.Contains("null") || ruleName.Contains("miss") || ruleName.Contains("complete")) category = "Completeness";
        //        else if (ruleName.Contains("format") || ruleName.Contains("regex") || ruleName.Contains("conform")) category = "Conformity";
        //        else if (ruleName.Contains("unique") || ruleName.Contains("distinct")) category = "Uniqueness";
        //        else if (ruleName.Contains("date") || ruleName.Contains("time") || ruleName.Contains("fresh")) category = "Timeliness";
        //        else if (ruleName.Contains("consist") || ruleName.Contains("ref")) category = "Consistency";

        //        if (aggregator.ContainsKey(category))
        //        {
        //            var current = aggregator[category];
        //            // Warning logic isn't in RuleMetrics (it's usually a threshold), so we assume 0 or derived elsewhere
        //            aggregator[category] = (current.P + passed, current.F + failures, current.W);
        //        }
        //    }
        //}

        /// <summary>Rows passing and failing per quality dimension, from each enabled rule's outcome on this snapshot.</summary>
        private void AggregateRuleMetrics(Dictionary<string, (long P, long F, long W)> aggregator, IEnumerable<DQRuleVertex> rules, ColumnProfileSnapshotVertex snapshot, long totalRows)
        {
            foreach (var rule in rules.Where(r => r.IsEnabled))
            {
                var o = DataQualityRuleEvaluator.EvaluateDetailed(rule, snapshot, totalRows);
                if (o.Status is not ("Success" or "Failed")) continue; // skipped, errored or unsupported checks say nothing about rows
                long failures = o.FailingRows ?? (o.Status == "Failed" ? totalRows : 0);
                long passed = Math.Max(0, totalRows - failures);
                var category = MapDefinitionIdToCategory((rule.RuleDefinitionId ?? "accuracy").ToLowerInvariant());
                if (aggregator.TryGetValue(category, out var current))
                    aggregator[category] = (current.P + passed, current.F + failures, current.W);
            }
        }

        private static string MapDefinitionIdToCategory(string definitionId)
        {
            if (definitionId.Contains("complete")) return "Completeness";
            if (definitionId.Contains("conform")) return "Conformity";
            if (definitionId.Contains("unique")) return "Uniqueness";
            if (definitionId.Contains("time")) return "Timeliness";
            if (definitionId.Contains("consist")) return "Consistency";
            if (definitionId.Contains("plausib")) return "Plausibility";
            if (definitionId.Equals("validity", StringComparison.OrdinalIgnoreCase) || definitionId.StartsWith("validity", StringComparison.OrdinalIgnoreCase))
                return "Validity";
            if (definitionId.Contains("integr")) return "Integrity";
            if (definitionId.Contains("accur")) return "Accuracy";
            return "Accuracy";
        }

        private List<RuleSummary> BuildRulesSummary(Dictionary<string, (long P, long F, long W)> aggregator)
        {
            var result = new List<RuleSummary>();
            foreach (var kvp in aggregator)
            {
                result.Add(new RuleSummary
                {
                    Label = kvp.Key,
                    Note = GetStandardNote(kvp.Key),
                    Result = new AggregatedResult
                    {
                        Passed = (int)kvp.Value.P, // Casting long to int as per AggregatedResult model
                        Failed = (int)kvp.Value.F,
                        Warning = (int)kvp.Value.W,
                        Suspicious = 0
                    }
                });
            }
            return result;
        }

        // ---------------------------------------------------------
        // CHART & TEXT GENERATION HELPERS
        // ---------------------------------------------------------

        private IntegrityMetrics CalculateIntegrityMetrics(List<QualityProfileRunVertex> hourlyRuns)
        {
            var metrics = new IntegrityMetrics();
            if (hourlyRuns == null || !hourlyRuns.Any()) return metrics;

            // 1. Group by date to get daily snapshots
            // We focus on the *Latest* run of the day to represent the final state of the data for that day.
            // This prevents "Double Counting" errors if the profiler ran multiple times (e.g., failed then fixed).
            var dailySummaries = hourlyRuns
                .GroupBy(run => run.CreatedAt.Date)
                .Select(dayGroup =>
                {
                    var finalRun = dayGroup.OrderByDescending(r => r.CreatedAt).First();
                    return new
                    {
                        Date = dayGroup.Key,
                        RunTime = finalRun.CreatedAt,
                        RowCount = finalRun.RowCount,
                        // Use the counts from the final run of the day
                        Passed = finalRun.PassedCount,
                        Failed = finalRun.FailedCount,
                        Warning = finalRun.WarningCount
                    };
                })
                .OrderBy(s => s.Date)
                .ToList();

            // Iterate to build the chart data
            for (int i = 0; i < dailySummaries.Count; i++)
            {
                var current = dailySummaries[i];
                var prev = i > 0 ? dailySummaries[i - 1] : null;

                metrics.Dates.Add(current.Date.ToString("MMM dd"));

                // --- 1. Stability Score (Pass Rate) ---
                // Logic: What % of checks passed? 
                // This is an absolute measure of quality, independent of historical volume.
                double totalChecks = current.Passed + current.Failed + current.Warning;
                double stabilityScore = 100.0;

                if (totalChecks > 0)
                {
                    stabilityScore = (double)current.Passed / totalChecks * 100.0;
                }
                else if (current.Failed > 0 || current.Warning > 0)
                {
                    // Fallback: If total checks is 0 but we have errors recorded
                    stabilityScore = 0.0;
                }

                metrics.Stability.Add(Math.Round(stabilityScore));

                // --- 2. Deviation Score (Volume Stability) ---
                // Logic: Day-over-Day Percentage Change.
                // 100 = No change (Perfectly stable).
                // 0 = 100% change (Doubled or wiped out).
                double deviationScore = 100.0;

                if (prev != null && prev.RowCount > 0)
                {
                    double diff = Math.Abs(current.RowCount - prev.RowCount);
                    double pctChange = diff / prev.RowCount;

                    // Calculate score: 100 - (PercentChange * 100).
                    // Example: 5% growth -> 100 - 5 = 95 Score.
                    // Example: 200% spike -> 100 - 200 = -100 (Clamped to 0).
                    deviationScore = Math.Max(0, 100.0 - (pctChange * 100.0));
                }

                metrics.Deviation.Add(Math.Round(deviationScore));

                // --- 3. Freshness Score (Schedule Adherence) ---
                // Logic: Time since previous run. 
                // Expectation: ~24 hours. We give a buffer (e.g., 28 hours) before punishing.
                double freshnessScore = 100.0;

                if (prev != null)
                {
                    double hoursSinceLast = (current.RunTime - prev.RunTime).TotalHours;

                    // If the gap is reasonable (<= 28 hours), score is 100.
                    // If it takes longer, we decay the score.
                    // Decay Rate: 5 points per hour late. 
                    // Example: 48 hours gap (Missed a day) -> 20 hours late -> 100 points lost -> Score 0.
                    double maxAllowedGap = 28.0;

                    if (hoursSinceLast > maxAllowedGap)
                    {
                        double lateHours = hoursSinceLast - maxAllowedGap;
                        freshnessScore = Math.Max(0, 100.0 - (lateHours * 5.0));
                    }
                }

                metrics.Freshness.Add(Math.Round(freshnessScore));
            }

            return metrics;
        }


        //private IntegrityMetrics CalculateIntegrityMetrics(List<QualityProfileRunVertex> hourlyRuns)
        //{
        //    var metrics = new IntegrityMetrics();
        //    if (hourlyRuns.Count < 2) return metrics; // Not enough data to calculate trends

        //    // ====================================================================
        //    // STEP 1: Aggregate hourly runs into daily summaries
        //    // ====================================================================
        //    var dailySummaries = hourlyRuns
        //        .GroupBy(run => run.CreatedAt.Date)
        //        .Select(dayGroup => new
        //        {
        //            Date = dayGroup.Key,
        //            // Use the stats from the LAST run of the day as the representative value
        //            LatestRun = dayGroup.OrderByDescending(r => r.CreatedAt).First(),
        //            // Sum up all issues that occurred during the day
        //            TotalFailures = dayGroup.Sum(r => r.FailedCount),
        //            TotalWarnings = dayGroup.Sum(r => r.WarningCount)
        //        })
        //        .OrderBy(s => s.Date)
        //        .ToList();

        //    if (!dailySummaries.Any()) return metrics;

        //    // ====================================================================
        //    // STEP 2: Calculate overall MIN/MAX values needed for normalization
        //    // ====================================================================
        //    double overallAvgRowCount = hourlyRuns.Average(r => r.RowCount);

        //    // Find the min/max raw deviation (absolute difference from the mean)
        //    var rawDeviations = dailySummaries.Select(d => Math.Abs(d.LatestRun.RowCount - overallAvgRowCount)).ToList();
        //    double minDeviation = rawDeviations.Min();
        //    double maxDeviation = rawDeviations.Max();

        //    // Find the min/max raw stability issues (total daily failures)
        //    var rawStabilityIssues = dailySummaries.Select(d => (double)(d.TotalFailures + d.TotalWarnings)).ToList();
        //    double minStabilityIssues = rawStabilityIssues.Min();
        //    double maxStabilityIssues = rawStabilityIssues.Max();

        //    // Find the min/max raw freshness delay (time since previous day's last run)
        //    var rawFreshnessDelays = new List<double>();
        //    for (int i = 0; i < dailySummaries.Count; i++)
        //    {
        //        var prevRunTime = (i > 0) ? dailySummaries[i - 1].LatestRun.CreatedAt : dailySummaries[i].LatestRun.CreatedAt.AddDays(-1); // Assume 1 day for first entry
        //        rawFreshnessDelays.Add((dailySummaries[i].LatestRun.CreatedAt - prevRunTime).TotalMinutes);
        //    }
        //    double minFreshness = rawFreshnessDelays.Min();
        //    double maxFreshness = rawFreshnessDelays.Max();


        //    // ====================================================================
        //    // STEP 3: Build the final metrics list using normalized 0-100 scores
        //    // ====================================================================
        //    for (int i = 0; i < dailySummaries.Count; i++)
        //    {
        //        var summary = dailySummaries[i];
        //        metrics.Dates.Add(summary.Date.ToString("MMM dd"));

        //        // --- Freshness Score (Higher is better) ---
        //        // Raw metric: Minutes since previous day's data. Lower is better.
        //        double currentFreshness = rawFreshnessDelays[i];
        //        double freshnessScore = Normalize(currentFreshness, minFreshness, maxFreshness);
        //        metrics.Freshness.Add(freshnessScore);

        //        // --- Deviation Score (Higher is better) ---
        //        // Raw metric: Absolute difference from the average. Lower is better.
        //        double currentDeviation = Math.Abs(summary.LatestRun.RowCount - overallAvgRowCount);
        //        double deviationScore = Normalize(currentDeviation, minDeviation, maxDeviation);
        //        metrics.Deviation.Add(deviationScore);

        //        // --- Stability Score (Higher is better) ---
        //        // Raw metric: Sum of failures and warnings. Lower is better.
        //        double currentStabilityIssues = rawStabilityIssues[i];
        //        double stabilityScore = Normalize(currentStabilityIssues, minStabilityIssues, maxStabilityIssues);
        //        metrics.Stability.Add(stabilityScore);
        //    }

        //    return metrics;
        //}

        /// <summary>
        /// Row counts for the most recent profile runs (up to 10), one point per run, chronological.
        /// Used for the main "counts" chart in the UI.
        /// </summary>
        private CountMetric BuildDailyCountMetric(List<QualityProfileRunVertex> allRuns)
        {
            if (allRuns == null || !allRuns.Any())
            {
                return new CountMetric { Label = "rows", Data = new List<TimeSeriesValue>() };
            }

            var recent = allRuns
                .OrderByDescending(r => r.CreatedAt)
                .Take(10)
                .OrderBy(r => r.CreatedAt)
                .Select(r => new TimeSeriesValue
                {
                    Date = r.CreatedAt,
                    Value = r.RowCount
                })
                .ToList();

            return new CountMetric
            {
                Label = "rows",
                Data = recent
            };
        }

        /// <summary>
        /// Normalizes a raw value to a 0-100 score where a HIGH score is always GOOD.
        /// It assumes a lower raw value is better.
        /// </summary>
        /// <param name="current">The raw value for the current data point.</param>
        /// <param name="min">The minimum raw value observed in the entire dataset.</param>
        /// <param name="max">The maximum raw value observed in the entire dataset.</param>
        /// <returns>A score between 0 and 100.</returns>
        private double Normalize(double current, double min, double max)
        {
            // If there's no variation in the data, the score is perfect.
            if (max - min == 0) return 100.0;

            // Calculate the percentage of "badness" (0.0 to 1.0)
            double percentage = (current - min) / (max - min);

            // Invert the score (1.0 becomes 0, 0.0 becomes 100) and round it
            return Math.Round((1.0 - percentage) * 100);
        }
        private string GenerateTextSummary(long currentRows, IntegrityMetrics integrity, List<QualityProfileRunVertex> history)
        {
            var lastRun = history.LastOrDefault();
            if (lastRun == null)
                return string.Empty;

            var totalChecks = lastRun.PassedCount + lastRun.FailedCount + lastRun.WarningCount;
            var sb = new StringBuilder();
            sb.Append($"The latest quality run ({lastRun.CreatedAt:yyyy-MM-dd HH:mm} UTC) scanned about {FormatNumber(currentRows)} rows in the table. ");

            if (totalChecks > 0)
            {
                if (lastRun.FailedCount > 0 || lastRun.WarningCount > 0)
                {
                    var parts = new List<string>();
                    if (lastRun.FailedCount > 0) parts.Add($"{lastRun.FailedCount} failed");
                    if (lastRun.WarningCount > 0) parts.Add($"{lastRun.WarningCount} warning(s)");
                    sb.Append($"Of {totalChecks} rule checks executed, {string.Join(" and ", parts)}. ");
                }
                else
                {
                    sb.Append($"All {totalChecks} executed rule checks passed. ");
                }
            }
            else
            {
                sb.Append("No rule check results were recorded for that run. ");
            }

            if (history.Count > 2)
            {
                var last = history[^1].RowCount;
                var prev = history[^2].RowCount;
                if (prev > 0 && Math.Abs(last - prev) > prev * 0.2)
                    sb.Append("Row count changed by more than 20% compared with the previous run.");
            }

            return sb.ToString().TrimEnd();
        }

        // ---------------------------------------------------------
        // UTILITIES
        // ---------------------------------------------------------

        private string FormatNumber(long num)
        {
            if (num >= 1_000_000) return (num / 1_000_000D).ToString("0.#") + "M";
            if (num >= 1_000) return (num / 1_000D).ToString("0.#") + "K";
            return num.ToString();
        }

        private static Dictionary<string, JsonElement>? ParseConditions(string? json)
        {
            try { return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json); }
            catch { return null; }
        }

        private bool IsNumeric(string? type)
        {
            if (string.IsNullOrEmpty(type)) return false;
            type = type.ToLower();
            return ColumnTypes.FromDataType(type) is ColumnType.Int or ColumnType.Decimal or ColumnType.Float or ColumnType.Double || type.Contains("money");
        }

        private string GetStandardNote(string label)
        {
            return label switch
            {
                "Accuracy" => "Data should accurately represent real-world entities. Context matters!",
                "Completeness" => "This rule validates that all values are present (though not necessarily correct).",
                "Conformity" => "Ensures data follows formatting standards (dates, addresses, etc).",
                "Consistency" => "Checks that different values of the same record do not contradict.",
                "Timeliness" => "Ensures that the data is accessible and up to date.",
                "Uniqueness" => "Checks that values aren't duplicated (e.g. Primary Keys).",
                "Plausibility" => "Validates that numeric values stay within expected bounds.",
                "Validity" => "Domain and lookup-based validation against reference data.",
                "Integrity" => "Referential and structural integrity checks.",
                _ => "Quality check execution."
            };
        }
    }
}
