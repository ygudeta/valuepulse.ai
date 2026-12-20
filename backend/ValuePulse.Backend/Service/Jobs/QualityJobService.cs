using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;
using ValuePulse.Backend.Repository.Helper;
using ValuePulse.Backend.Services.DataQuality;

namespace ValuePulse.Backend.API.Service.Jobs
{
    [Queue("dq")]
    [AutomaticRetry(Attempts = 0)]
    public partial class QualityJobService
    {
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _graphService;
        private readonly ILogger<QualityJobService> _logger;
        private readonly IServiceProvider _serviceProvider;
        private readonly ProfilingQueryGeneratorAgent _queryGenerator;
        private readonly IBackgroundJobClient _backgroundJobClient;

        public QualityJobService(
            AppDbContext context,
            ArangoGraphService graphService,
            ILogger<QualityJobService> logger,
            IServiceProvider serviceProvider,
            ProfilingQueryGeneratorAgent queryGenerator,
            IBackgroundJobClient backgroundJobClient)
        {
            _context = context;
            _graphService = graphService;
            _logger = logger;
            _serviceProvider = serviceProvider;
            _queryGenerator = queryGenerator;
            _backgroundJobClient = backgroundJobClient;
        }

        /// <summary>
        /// ENTRY POINT 1: Scheduled via Hangfire Recurring Job.
        /// Replaces QualityProfileSchedulerService.
        /// </summary>
        [JobDisplayName("Quality Profile Scheduler: Check Due Dates")]
        public async Task PollAndEnqueueScheduledProfilesAsync()
        {
            var hasActiveDqJobs = await _context.JobExecutions
                .AsNoTracking()
                .AnyAsync(j => j.JobType == JobType.QualityRuleGeneration
                            && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running)
                            // a job stuck for hours (crashed worker) must not block every future run
                            && (j.UpdatedAt ?? j.CreatedAt) > DateTime.UtcNow.AddHours(-3));

            if (hasActiveDqJobs)
            {
                _logger.LogInformation("DQ scheduler skipped: existing DQ jobs are still queued or running.");
                return;
            }

            var activeProfiles = await _graphService.GetActiveQualityProfilesAsync();

            foreach (var profile in activeProfiles)
            {
                //if(profile.Name == "Flight Data DQ")
                ////if (true)
                if (IsScheduledToRun(profile))
                {
                    _logger.LogInformation("Profile '{ProfileName}' is due. Enqueueing execution job.", profile.Name);

                    await EnqueueRunAsync(profile);
                }
            }
        }


        /// <summary>Queues one run of a profile (a tracked job) and stamps the profile so the scheduler doesn't queue it twice.</summary>
        public async Task<bool> EnqueueRunAsync(QualityProfileRunVertex profile)
        {
                    // 1. Resolve Table & Connection
            var table = await _graphService.GetTableByIdAsync(profile.TargetTableId);
            var dbVertex = await _graphService.GetDatabaseByTableIdAsync(profile.TargetTableId);
            var connection = await _context.Connections.FindAsync(long.Parse(dbVertex.ConnectionId));

            if (connection == null) return false;

            // 2. Create Job Record for Tracking
            var jobExec = new JobExecution
            {
                JobName = $"DQ Run: {profile.Name}",
                ConnectionId = connection.Id,
                TableId = profile.TargetTableId,
                CompanyId = connection.CompanyId,
                JobType = JobType.QualityRuleGeneration,
                Status = JobStatus.Queued,
                HangfireJobId = "pending",
                CreatedAt = DateTime.UtcNow
            };
            _context.JobExecutions.Add(jobExec);
            await _context.SaveChangesAsync();

            jobExec.JobName = $"Data quality job #{jobExec.Id}";
            await _context.SaveChangesAsync();

            // 3. Enqueue the actual worker
            string hfId = _backgroundJobClient.Enqueue<QualityJobService>(
                s => s.RunProfilingAndQualityAsync(jobExec.Id, profile.Id, profile.TargetTableId));

            jobExec.HangfireJobId = hfId;

            // 4. Update Profile timestamp to prevent double-scheduling
            profile.LastScheduledRunAt = DateTime.UtcNow;
            await _graphService.UpdateVertexAsync<QualityProfileRunVertex>("QualityProfileRun", profile.Key, profile);

            await _context.SaveChangesAsync();
            return true;
        }

        /// <summary>Runs every active profile of a table now. Returns how many were queued.</summary>
        public async Task<int> RunNowAsync(string tableId)
        {
            var profiles = (await _graphService.GetActiveQualityProfilesAsync()).Where(p => p.TargetTableId == tableId).ToList();
            var n = 0;
            foreach (var p in profiles) if (await EnqueueRunAsync(p)) n++;
            return n;
        }

        /// <summary>
        /// Tries checks on the current data without saving anything: one profiling pass over the columns involved, the
        /// lookups, then each check judged. Outcomes come back in the order of <paramref name="rules"/>.
        /// </summary>
        public async Task<List<RuleOutcome>> TestChecksAsync(string tableId, List<DQRuleVertex> rules)
        {
            var table = await _graphService.GetTableByIdAsync(tableId);
            var dbVertex = await _graphService.GetDatabaseByTableIdAsync(tableId);
            var connection = await _context.Connections.FindAsync(long.Parse(dbVertex.ConnectionId)) ?? throw new Exception("Connection not found.");
            var dto = await _graphService.GetTableWithColumnsByIdAsync(tableId);
            var names = rules.Select(r => r.TargetName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var columns = dto.Columns.Where(c => names.Contains(c.Name)).ToList();
            if (columns.Count == 0) return rules.Select(_ => new RuleOutcome("Skipped", null, null, "Column not found")).ToList();
            var dialectEnum = SqlDialectMapper.MapPlatformToSqlDialect(connection.PlatformName) ?? throw new InvalidOperationException($"Unsupported platform: {connection.PlatformName}");
            var dialect = SqlDialectMapper.ToSqlGlotString(dialectEnum);
            var unified = new UnifiedTable { Database = table.DataBaseName, Schema = table.SchemaName, Name = table.Name, Columns = columns.Select(c => new UnifiedColumn { Name = c.Name, DataType = c.DataType }).ToList() };
            var result = await ExecutePlatformQueryAsync(connection, _queryGenerator.GenerateProfilingQuery(unified, dialect, rules.Where(r => r.IsEnabled).ToList()), tableId, dialect);
            if (result?.Output?.Rows?.Data?.Any() != true) throw new Exception(NoDataMessage("The data could not be read.", result));
            var snaps = ParseSnapshots(result);
            await AddLookupCountsAsync(connection, table, unified, dialect, tableId, rules, snaps);
            return rules.Select(r =>
            {
                var snap = snaps.FirstOrDefault(s => string.Equals(s.name, r.TargetName, StringComparison.OrdinalIgnoreCase)).snapshot;
                return snap == null ? new RuleOutcome("Skipped", null, null, "Column not profiled") : DataQualityRuleEvaluator.EvaluateDetailed(r, snap, snap.TotalCount);
            }).ToList();
        }

        /// <summary>
        /// "Why did this fail?": counts and fetches the rows that break a check, finds what they have in common (values
        /// that are far more common among the failing rows than in the table), names the values a list check doesn't
        /// allow, and asks the AI to explain it in plain words and propose a fix. Sensitive columns are masked in
        /// everything shown or sent to the AI. Reads only.
        /// </summary>
        public async Task<object> InvestigateAsync(string tableId, string column, string type, Dictionary<string, JsonElement>? conditions)
        {
            var table = await _graphService.GetTableByIdAsync(tableId);
            var dbVertex = await _graphService.GetDatabaseByTableIdAsync(tableId);
            var connection = await _context.Connections.FindAsync(long.Parse(dbVertex.ConnectionId)) ?? throw new Exception("Connection not found.");
            var dto = await _graphService.GetTableWithColumnsByIdAsync(tableId);
            var col = dto.Columns.FirstOrDefault(c => string.Equals(c.Name, column, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"Column {column} not found.");
            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialectMapper.MapPlatformToSqlDialect(connection.PlatformName) ?? throw new InvalidOperationException("Unsupported platform"));
            var provider = _serviceProvider.GetRequiredService<ValuePulse.Backend.Connectors.Profiling.DialectProviderFactory>().GetProvider(dialect);
            var unified = new UnifiedTable { Database = table.DataBaseName, Schema = table.SchemaName, Name = table.Name, Columns = dto.Columns.Select(c => new UnifiedColumn { Name = c.Name, DataType = c.DataType }).ToList() };
            var t = provider.GetQualifiedTableName(unified);
            var q = provider.QuoteIdentifier(col.Name);
            var d = (dialect ?? "").ToLowerInvariant();
            var tsql = d is "tsql" or "mssql" or "sqlserver";
            string Str(string e) => d switch { "databricks" or "spark" or "bigquery" => $"CAST({e} AS STRING)", "postgres" or "postgresql" => $"CAST({e} AS TEXT)", "snowflake" => $"CAST({e} AS VARCHAR)", "mysql" => $"CAST({e} AS CHAR)", "oracle" or "oracledb" => $"TO_CHAR({e})", _ => $"CAST({e} AS NVARCHAR(4000))" };
            string? Text(string k) => conditions != null && conditions.TryGetValue(k, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : v.GetRawText()) : null;
            double? Num(string k) => double.TryParse(Text(k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
            List<string> Allowed() => conditions != null && conditions.TryGetValue("allowedValues", out var v)
                ? (v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText()) : (v.GetString() ?? "").Split(',')).Select(x => x.Trim()).Where(x => x != "").ToList()
                : new();
            string Lit(string v) => $"'{v.Replace("'", "''")}'";
            string Inv(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

            // the rows that break the check
            string? where = null;
            var safe = provider.GetSafeNumericCast(col.Name, col.DataType);
            switch ((type ?? "").ToLowerInvariant())
            {
                case "plausibility":
                case "accuracy":
                    var lo = Num(type == "accuracy" ? "minScore" : "minValue"); var hi = Num(type == "accuracy" ? "maxScore" : "maxValue");
                    var tests = new List<string>();
                    if (lo != null) tests.Add($"{safe} < {Inv(lo.Value)}");
                    if (hi != null) tests.Add($"{safe} > {Inv(hi.Value)}");
                    if (tests.Count > 0) where = $"{safe} IS NOT NULL AND ({string.Join(" OR ", tests)})";
                    break;
                case "completeness": where = $"{q} IS NULL"; break;
                case "uniqueness": where = $"{q} IN (SELECT {q} FROM {t} WHERE {q} IS NOT NULL GROUP BY {q} HAVING COUNT(*) > 1)"; break;
                case "conformity":
                    var allowed = Allowed();
                    if (allowed.Count > 0) where = $"{q} IS NOT NULL AND {Str(q)} NOT IN ({string.Join(", ", allowed.Select(Lit))})";
                    else if (Text("format") is { Length: > 0 } rx)
                        where = d switch
                        {
                            "databricks" or "spark" => $"{q} IS NOT NULL AND NOT ({Str(q)} RLIKE {Lit(rx)})",
                            "postgres" or "postgresql" => $"{q} IS NOT NULL AND {Str(q)} !~ {Lit(rx)}",
                            "snowflake" or "oracle" or "oracledb" => $"{q} IS NOT NULL AND NOT REGEXP_LIKE({Str(q)}, {Lit(rx)})",
                            "mysql" => $"{q} IS NOT NULL AND {Str(q)} NOT REGEXP {Lit(rx)}",
                            "bigquery" => $"{q} IS NOT NULL AND NOT REGEXP_CONTAINS({Str(q)}, {Lit(rx)})",
                            _ => null
                        };
                    break;
                case "validity":
                case "integrity":
                    var lt = Text(type == "validity" ? "lookupTable" : "fkReferenceTable"); var lf = Text(type == "validity" ? "lookupField" : "fkReferenceField");
                    var ident = new System.Text.RegularExpressions.Regex(@"^[A-Za-z_][A-Za-z0-9_$]*(\.[A-Za-z_][A-Za-z0-9_$]*){0,3}$");
                    if (lt != null && lf != null && ident.IsMatch(lt) && ident.IsMatch(lf)) where = $"{q} IS NOT NULL AND {q} NOT IN (SELECT {lf} FROM {lt} WHERE {lf} IS NOT NULL)";
                    break;
            }

            async Task<List<List<object>>> Rows(string sql) => (await ExecutePlatformQueryAsync(connection, sql, tableId, dialect))?.Output?.Rows?.Data ?? new();
            string Limit(string sql, int n) => tsql ? sql.Replace("SELECT ", $"SELECT TOP {n} ") : $"{sql} LIMIT {n}";
            long total = 0;
            var totalRows = await Rows($"SELECT COUNT(*) FROM {t}");
            if (totalRows.FirstOrDefault()?.FirstOrDefault() is { } tc) long.TryParse(tc.ToString(), out total);

            // the newest value is the whole story of a freshness check
            if (where == null)
            {
                var newest = (await Rows($"SELECT MAX({q}) FROM {t}")).FirstOrDefault()?.FirstOrDefault()?.ToString();
                var plain = type == "timeliness" ? $"The newest {col.Name} is {newest}." : "This kind of check has no rows to show.";
                return new { check = new { column = col.Name, type }, total, failing = (long?)null, newest, rows = new List<object>(), columns = new List<string>(), patterns = new List<object>(), values = new List<object>(), explanation = plain, cause = (string?)null, proposal = (object?)null };
            }

            long failing = 0;
            if ((await Rows($"SELECT COUNT(*) FROM {t} WHERE {where}")).FirstOrDefault()?.FirstOrDefault() is { } fc) long.TryParse(fc.ToString(), out failing);
            var names = dto.Columns.OrderBy(c => c.OrdinalPosition ?? 0).Select(c => c.Name).ToList();
            var sensitive = dto.Columns.Where(c => ClassificationTaxonomy.IsSensitive(c.Classification) || ClassificationTaxonomy.SensitivityRank(c.Classification?.Sensitivity) >= 2).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var select = string.Join(", ", names.Select(provider.QuoteIdentifier));
            var bad = failing > 0 ? await Rows(Limit($"SELECT {select} FROM {t} WHERE {where}", 500)) : new();
            var sample = failing > 0 ? await Rows(Limit($"SELECT {select} FROM {t}", 1000)) : new();

            // which values the failing rows share far more than the table does
            var patterns = new List<(string col, string val, double inBad, double inAll)>();
            for (int i = 0; i < names.Count && bad.Count >= 3; i++)
            {
                if (string.Equals(names[i], col.Name, StringComparison.OrdinalIgnoreCase) || sensitive.Contains(names[i])) continue;
                var all = sample.Select(r => i < r.Count ? r[i]?.ToString() ?? "(blank)" : "(blank)").ToList();
                if (all.Distinct().Count() is > 25 or < 2) continue;
                foreach (var g in bad.Select(r => i < r.Count ? r[i]?.ToString() ?? "(blank)" : "(blank)").GroupBy(v => v))
                {
                    double inBad = (double)g.Count() / bad.Count, inAll = all.Count == 0 ? 0 : (double)all.Count(v => v == g.Key) / all.Count;
                    if (inBad >= 0.6 && inBad - inAll >= 0.25) patterns.Add((names[i], g.Key, inBad, inAll));
                }
            }
            var topPatterns = patterns.OrderByDescending(p => p.inBad - p.inAll).Take(4)
                .Select(p => new { column = p.col, value = p.val, share = Math.Round(p.inBad, 3), overall = Math.Round(p.inAll, 3), text = $"{p.inBad:P0} of the failing rows have {p.col} = {p.val} (vs {p.inAll:P0} of all rows)" }).ToList();

            // for a list or format check: the values that broke it, most common first
            var values = new List<object>();
            if (type is "conformity" or "validity" or "integrity" or "uniqueness")
                foreach (var r in await Rows(Limit($"SELECT {Str(q)} AS v, COUNT(*) AS n FROM {t} WHERE {where} GROUP BY {Str(q)} ORDER BY COUNT(*) DESC", 15)))
                    values.Add(new { value = sensitive.Contains(col.Name) ? "•••" : r.ElementAtOrDefault(0)?.ToString(), rows = long.TryParse(r.ElementAtOrDefault(1)?.ToString(), out var n) ? n : 0 });

            string Cell(int i, object? v) => sensitive.Contains(names[i]) ? "•••" : v?.ToString() ?? "";
            var shown = bad.Take(20).Select(r => names.Select((_, i) => Cell(i, i < r.Count ? r[i] : null)).ToList()).ToList();

            // the AI explains and proposes (masked rows only); a plain summary stands in if it can't
            string explanation = failing == 0 ? $"No rows break this check now ({total:N0} rows checked)." : $"{failing:N0} of {total:N0} rows break this check.";
            string? cause = null; object? proposal = null;
            if (failing > 0)
                try
                {
                    var ai = _serviceProvider.GetRequiredService<ValuePulse.Backend.Connectors.AI.OpenAIService>();
                    var prompt = new System.Text.StringBuilder();
                    prompt.AppendLine("You are a data quality analyst. A check on a table failed. Explain it to a business user in two short sentences, say the most likely cause, and propose one action.");
                    prompt.AppendLine($"Table: {table.FullName}. Column: {col.Name} ({col.DataType}){(col.Description != null ? ": " + col.Description : "")}.");
                    prompt.AppendLine($"Check: {type} with conditions {JsonSerializer.Serialize(conditions)}. Failing rows: {failing} of {total}.");
                    if (topPatterns.Count > 0) prompt.AppendLine("What failing rows share: " + string.Join("; ", topPatterns.Select(p => p.text)));
                    if (values.Count > 0) prompt.AppendLine("Offending values (value: rows): " + JsonSerializer.Serialize(values));
                    prompt.AppendLine($"Columns: {string.Join(", ", names)}. Up to 10 failing rows (••• = masked):");
                    foreach (var r in shown.Take(10)) prompt.AppendLine(string.Join(" | ", r));
                    prompt.AppendLine("Reply with JSON only: {\"explanation\": \"...\", \"cause\": \"...\", \"proposal\": {\"kind\": \"fix-data\" | \"change-check\" | \"accept\", \"text\": \"...\", \"conditions\": { only for change-check: the new conditions, same keys as the check } }}");
                    var raw = (await ai.GetChatCompletionAsync(prompt.ToString(), new AiModelRequestContext { ComponentId = "quality-investigation", ComponentName = "Quality Investigation", TierKey = "tier2" })).Trim();
                    var a = raw.IndexOf('{'); var b = raw.LastIndexOf('}');
                    if (a >= 0 && b > a)
                    {
                        using var doc = JsonDocument.Parse(raw[a..(b + 1)]);
                        var root = doc.RootElement;
                        explanation = root.TryGetProperty("explanation", out var e) ? e.GetString() ?? explanation : explanation;
                        cause = root.TryGetProperty("cause", out var c) ? c.GetString() : null;
                        if (root.TryGetProperty("proposal", out var p) && p.ValueKind == JsonValueKind.Object)
                            proposal = JsonSerializer.Deserialize<object>(p.GetRawText());
                    }
                }
                catch (Exception ex) { _logger.LogWarning(ex, "AI explanation failed for {Table}.{Column}", table.FullName, col.Name); }

            return new { check = new { column = col.Name, type }, total, failing, newest = (string?)null, rows = shown, columns = names, patterns = topPatterns, values, explanation, cause, proposal };
        }

        /// <summary>
        /// ENTRY POINT 2: The Worker Job.
        /// Replaces ProfilingTaskExecutorService.
        /// </summary>
        [JobDisplayName("Execute DQ Profile: {1}")]
        public async Task RunProfilingAndQualityAsync(long jobExecutionId, string profileId, string tableId)
        {
            try
            {
                await TrackJobAsync(jobExecutionId, () => RunChecksAsync(profileId, tableId));
            }
            catch (Exception ex)
            {
                // a run that fails is recorded too, so the Quality tab says "last run failed: …" instead of showing old results
                try
                {
                    var failed = new QualityProfileRunVertex
                    {
                        Name = $"Run - {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}",
                        CreatedAt = DateTime.UtcNow,
                        TargetTableId = tableId,
                        Status = "failed",
                        Error = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message,
                        Note = "The run did not complete",
                    };
                    var failedId = await _graphService.CreateVertexAsync("QualityProfileRun", failed);
                    if (profileId.Contains('/')) await _graphService.CreateEdgeAsync("MetadataGraph", "RESULT_OF", new BaseEdge { From = failedId, To = profileId });
                    await _graphService.CreateEdgeAsync("MetadataGraph", "HAS_PROFILE_RUN", new HasProfileRunEdge { From = tableId, To = failedId });
                    // a report for the failed run too, so the history shows the gap and why
                    if (profileId.Contains('/') && await _graphService.GetVertexByIdAsync<QualityProfileRunVertex>(profileId) is { } def)
                    {
                        var ret = def.Retention ?? new ReportRetention();
                        await _graphService.SaveQualityReportAsync(new QualityReportVertex
                        {
                            DefinitionKey = def.Key, TableId = tableId, RunKey = failedId.Split('/').Last(), CreatedAt = DateTime.UtcNow, Status = "failed", Error = failed.Error,
                            BottomLine = new ReportBottomLine { Verdict = "stop", Source = "rules", Text = "The report couldn't be produced: " + failed.Error },
                            DetailUntil = DateTime.UtcNow.AddDays(ret.DetailDays), ExpiresAt = DateTime.UtcNow.AddDays(ret.SummaryDays),
                        });
                    }
                }
                catch (Exception inner) { _logger.LogWarning(inner, "Could not record the failed DQ run for {Table}", tableId); }
                throw;
            }
        }

        /// <summary>One run of a profile's checks: profile the columns, count failing rows, judge each enabled rule.</summary>
        public async Task RunChecksAsync(string profileId, string tableId)
        {
            {
                // 1. Fetch Context
                var profile = await _graphService.GetVertexByKeyAsync<QualityProfileRunVertex>("QualityProfileRun", profileId.Split('/')[1]);
                var table = await _graphService.GetTableByIdAsync(tableId);
                var dbVertex = await _graphService.GetDatabaseByTableIdAsync(tableId);
                var connection = await _context.Connections.FindAsync(long.Parse(dbVertex.ConnectionId));

                var columns = await _graphService.GetColumnsForProfileAsync(profileId);

                if (columns.Count() > 0 && profile != null)
                {
                    if (connection == null) throw new Exception("Connection not found.");

                    var dialectEnum = SqlDialectMapper.MapPlatformToSqlDialect(connection.PlatformName);
                    if (dialectEnum == null)
                        throw new InvalidOperationException($"Unsupported platform for DQ profiling: {connection.PlatformName}");
                    var dialectString = SqlDialectMapper.ToSqlGlotString(dialectEnum.Value);
                    var executionBatchId = Guid.NewGuid().ToString("N");

                    var allActiveRules = new List<DQRuleVertex>();

                    foreach (var col in columns)
                    {
                        // this profile's own rules; a column's general rules only when the profile has none
                        // (other profiles' rules on the same column are theirs to run)
                        var colRules = await _graphService.GetRulesForColumnForProfileAsync(col.Id, profileId);

                        // Optional: Filter for IsEnabled if your vertex has that property
                        if (colRules != null)
                        {
                            allActiveRules.AddRange(colRules.Where(r => r.IsEnabled));
                        }
                    }

                    // 2. Generate SQL
                    var unifiedTable = new UnifiedTable
                    {
                        Database = table.DataBaseName,
                        Schema = table.SchemaName,
                        Name = table.Name,
                        Columns = columns.Select(c => new UnifiedColumn { Name = c.Name, DataType = c.DataType }).ToList()
                    };
                    string profilingSql = _queryGenerator.GenerateProfilingQuery(unifiedTable, dialectString, allActiveRules);

                    // 3. Execute Query based on Platform
                    var result = await ExecutePlatformQueryAsync(connection, profilingSql, tableId, dialectString);

                    if (result?.Output?.Rows?.Data?.Any() != true)
                        throw new Exception(NoDataMessage("Profiling query returned no data.", result));

                    // 4. Parse Results into Snapshots
                    var snapshots = ParseSnapshots(result);

                    // 4b. Lookup checks (validity, integrity): rows whose value is missing from the lookup table
                    await AddLookupCountsAsync(connection, table, unifiedTable, dialectString, tableId, allActiveRules, snapshots);
                    //long totalRowCount = snapshots.FirstOrDefault().snapshot?.TotalCount ?? 0;

                    var allExecutionStatuses = new List<string>();
                    var checkResults = new List<ReportCheckResult>();

                    // 5. Save Snapshots and Evaluate Rules
                    foreach (var (columnName, profileSnapshot) in snapshots)
                    {
                        var colId = await _graphService.FindColumnIdByNameAsync(tableId, columnName);
                        if (string.IsNullOrEmpty(colId)) continue;

                        profileSnapshot.ExecutionBatchId = executionBatchId;

                        // Save Snapshot
                        var snapshotId = await _graphService.CreateVertexAsync("ColumnProfileSnapshot", profileSnapshot);
                        await _graphService.CreateEdgeAsync("MetadataGraph", "PROFILE_OF", new ProfileOfEdge { From = snapshotId, To = colId });

                        // Evaluate DQ Rules
                        var colRules = allActiveRules.Where(r => string.Equals(r.TargetName, columnName, StringComparison.OrdinalIgnoreCase)).ToList();
                        await ExecuteColumnDQRulesAsync(colRules, snapshotId, profileSnapshot, table.FullName, columnName, profileSnapshot.TotalCount, allExecutionStatuses, tableId, profile, checkResults);
                    }

                    // 6. Finalize Run Record
                    var runSummary = new QualityProfileRunVertex
                    {
                        Name = $"Run - {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}",
                        CreatedAt = DateTime.UtcNow,
                        TargetTableId = tableId,
                        Status = "completed",
                        PassedCount = allExecutionStatuses.Count(s => s == "Success"),
                        FailedCount = allExecutionStatuses.Count(s => s == "Failed" || s == "Failed:blocking"),
                        AcceptedCount = allExecutionStatuses.Count(s => s == "Accepted"),
                        BlockingFailedCount = allExecutionStatuses.Count(s => s == "Failed:blocking"),
                        WarningCount = allExecutionStatuses.Count(s => s == "Warning"),
                        SkippedCount = allExecutionStatuses.Count(s => s == "Skipped"),
                        ErrorCount = allExecutionStatuses.Count(s => s == "Error"),
                        UnsupportedCount = allExecutionStatuses.Count(s => s == "Unsupported"),
                        Note = $"Automated execution for profile {profile.Name}",
                        RowCount = snapshots.Count > 0 ? snapshots.Max(s => s.Item2.TotalCount) : 0,
                        ExecutionBatchId = executionBatchId,
                    };

                    var summaryId = await _graphService.CreateVertexAsync("QualityProfileRun", runSummary);
                    await _graphService.CreateEdgeAsync("MetadataGraph", "RESULT_OF", new BaseEdge { From = summaryId, To = profileId });
                    await _graphService.CreateEdgeAsync("MetadataGraph", "HAS_PROFILE_RUN", new HasProfileRunEdge { From = tableId, To = summaryId });

                    // the report: what the table looked like, what moved, and the AI's bottom line (a report failing must not fail the run)
                    try
                    {
                        using (AiCallScope.ForCompany(connection.CompanyId))
                            await BuildReportAsync(profile, tableId, summaryId.Split('/').Last(), snapshots, checkResults, connection, dialectString);
                    }
                    catch (Exception rex) { _logger.LogWarning(rex, "Quality report failed for {Table}", tableId); }

                }
            }
        }

        /// <summary>
        /// The message for a profiling run that came back empty: the source's own error when there was one (the repositories
        /// return failures as an empty result with an error message), so the report says why instead of only "no data".
        /// </summary>
        public static string NoDataMessage(string fallback, QueryModel? result) =>
            string.IsNullOrWhiteSpace(result?.ErrorMessage) ? fallback : $"{fallback.TrimEnd('.')}: {result!.ErrorMessage!.Trim()}";

        public async Task<QueryModel> ExecutePlatformQueryAsync(ConnectionDB conn, string sql, string tableId, string dialect)
        {
            var queryRequest = new QueryRequestModel
            {
                SystemRun = true, // a platform run (quality checks), not a person's query
                Input = sql,
                UserId = "QualityJob Agent",
                SessionId = $"dq-{Guid.NewGuid()}",
                DatabaseId = conn.Id.ToString(),
                TableId = tableId,
                Dialect = dialect
            };

            var platform = conn.PlatformName.ToLowerInvariant();
            using var scope = _serviceProvider.CreateScope();

            return platform switch
            {
                "postgresql" => await scope.ServiceProvider.GetRequiredService<PostgresRepository>().ExecutePostgresQueryAsync(conn, queryRequest, CancellationToken.None),
                "mysql" or "mariadb" => await scope.ServiceProvider.GetRequiredService<MySQLRepository>().ExecuteMySqlQueryAsync(conn, queryRequest, CancellationToken.None),
                "clickhouse" => await scope.ServiceProvider.GetRequiredService<ClickHouseRepository>().ExecuteClickHouseQueryAsync(conn, queryRequest, CancellationToken.None),
                "oracledb" => await scope.ServiceProvider.GetRequiredService<OracleRepository>().ExecuteOracleQueryAsync(conn, queryRequest, CancellationToken.None),
                "mssql" => await scope.ServiceProvider.GetRequiredService<SQLServerRepository>().ExecuteSqlServerQueryAsync(conn, queryRequest, CancellationToken.None),
                "databricks" => await scope.ServiceProvider.GetRequiredService<DatabricksRepository>().ExecuteProfilingQuery(conn, queryRequest, CancellationToken.None),
                "snowflake" => await scope.ServiceProvider.GetRequiredService<SnowflakeRepository>().ExecuteQuery(conn, queryRequest, CancellationToken.None),
                "bigquery" => await scope.ServiceProvider.GetRequiredService<BigQueryRepository>().ExecuteProfilingQuery(conn, queryRequest, CancellationToken.None),
                _ => throw new NotSupportedException($"Unsupported platform: {platform}")
            };
        }

        private List<(string name, ColumnProfileSnapshotVertex snapshot)> ParseSnapshots(QueryModel result)
        {
            var list = new List<(string, ColumnProfileSnapshotVertex)>();

            // Safety check for empty result sets
            if (result?.Output?.Rows?.Data == null) return list;

            foreach (var row in result.Output.Rows.Data)
            {
                // Index 0: Column Name
                var columnName = row[0]?.ToString();
                if (string.IsNullOrEmpty(columnName)) continue;

                // Index 1: Total Count (Important for percentages)
                long tc = 0;
                if (row.Count > 1 && row[1] != null)
                {
                    long.TryParse(row[1].ToString(), out tc);
                }

                var snapshot = new ColumnProfileSnapshotVertex
                {
                    ProfiledAt = DateTime.UtcNow,
                    ColumnName = columnName,
                    TotalCount = tc, // Now correctly assigned

                    // Index 2: Null Count
                    NullCount = (row.Count > 2 && row[2] != null && long.TryParse(row[2].ToString(), out var nc)) ? nc : null,

                    // Index 3: Distinct Count
                    DistinctCount = (row.Count > 3 && row[3] != null && long.TryParse(row[3].ToString(), out var dc)) ? dc : null,

                    // Index 4: Min Value
                    MinValue = (row.Count > 4 && row[4] != null) ? row[4].ToString() : null,

                    // Index 5: Max Value
                    MaxValue = (row.Count > 5 && row[5] != null) ? row[5].ToString() : null,

                    // Index 6: Average Value
                    AverageValue = (row.Count > 6 && row[6] != null && double.TryParse(row[6].ToString(), out var avg)) ? avg : null,

                    // Index 7: Std Dev
                    StdDev = (row.Count > 7 && row[7] != null && double.TryParse(row[7].ToString(), out var std)) ? std : null,

                    // Index 8: P25
                    P25_Value = (row.Count > 8 && row[8] != null) ? row[8].ToString() : null,

                    // Index 9: P50 (Median)
                    P50_Value = (row.Count > 9 && row[9] != null) ? row[9].ToString() : null,

                    // Index 10: P75
                    P75_Value = (row.Count > 10 && row[10] != null) ? row[10].ToString() : null,

                    // Index 11: Min Length
                    MinLength = (row.Count > 11 && row[11] != null && int.TryParse(row[11].ToString(), out var minL)) ? minL : null,

                    // Index 12: Max Length
                    MaxLength = (row.Count > 12 && row[12] != null && int.TryParse(row[12].ToString(), out var maxL)) ? maxL : null,

                    // Index 13: Avg Length
                    AvgLength = (row.Count > 13 && row[13] != null && double.TryParse(row[13].ToString(), out var avgL)) ? avgL : null
                };

                // Index 14: Custom Metrics JSON (For Conformity/Regex results)
                // Ensure we check bounds in case the query generator hasn't updated yet
                if (row.Count > 14 && row[14] != null)
                {
                    try
                    {
                        var json = row[14].ToString();
                        // Only attempt parse if we have actual JSON data (not empty or just "{}")
                        if (!string.IsNullOrWhiteSpace(json) && json.Trim() != "{}")
                        {
                            snapshot.RuleMetrics = JsonSerializer.Deserialize<Dictionary<string, long>>(json);
                        }
                    }
                    catch
                    {
                        // Swallow deserialization errors to ensure the main profile is still saved
                        // You could log a warning here using _logger if available
                    }
                }

                // Derived Calculations
                if (snapshot.NullCount.HasValue && tc > 0)
                    snapshot.NullPercentage = (double)snapshot.NullCount.Value / tc;

                if (snapshot.DistinctCount.HasValue && tc > 0)
                    snapshot.Cardinality = (double)snapshot.DistinctCount.Value / tc;

                list.Add((columnName, snapshot));
            }
            return list;
        }
        private async Task ExecuteColumnDQRulesAsync(List<DQRuleVertex> rules, string snapshotId, ColumnProfileSnapshotVertex profile, string tableFullName, string columnName, long totalRowCount, List<string> executionStatuses, string tableId, QualityProfileRunVertex? owner, List<ReportCheckResult>? results = null)
        {
            foreach (var rule in rules)
            {
                var outcome = DataQualityRuleEvaluator.EvaluateDetailed(rule, profile, totalRowCount);
                var blocking = string.Equals(rule.Severity, "blocking", StringComparison.OrdinalIgnoreCase);

                var execution = new DQExecutionVertex
                {
                    ExecutedAt = DateTime.UtcNow,
                    Status = outcome.Status,
                    MeasuredValue = outcome.MeasuredValue,
                    FailingRowCount = outcome.FailingRows,
                    ResultDetailsJson = JsonSerializer.Serialize(new { detail = outcome.Detail }),
                };
                var executionId = await _graphService.CreateVertexAsync("DQExecution", execution);

                await _graphService.CreateEdgeAsync("MetadataGraph", "EXECUTION_OF", new ExecutionOfEdge { From = executionId, To = rule.Id });
                await _graphService.CreateEdgeAsync("MetadataGraph", "BASED_ON", new BasedOnEdge { From = executionId, To = snapshotId });

                // one issue per rule, remembered on the rule: a repeat failure updates it, a pass resolves it,
                // and an accepted one stays accepted (not counted as a failure) until its acceptance runs out
                DQViolationVertex? open = null;
                if (!string.IsNullOrEmpty(rule.OpenViolationKey) && outcome.Status is "Failed" or "Success")
                    try { open = await _graphService.GetVertexByIdAsync<DQViolationVertex>("DQViolation/" + rule.OpenViolationKey); } catch { open = null; }
                if (open != null && !(string.Equals(open.Status, "Open", StringComparison.OrdinalIgnoreCase) || string.Equals(open.Status, "Accepted", StringComparison.OrdinalIgnoreCase))) open = null;
                var accepted = open != null && string.Equals(open.Status, "Accepted", StringComparison.OrdinalIgnoreCase) && open.AcceptedUntil > DateTime.UtcNow;
                executionStatuses.Add(outcome.Status == "Failed" ? (accepted ? "Accepted" : blocking ? "Failed:blocking" : "Failed") : outcome.Status);
                results?.Add(new ReportCheckResult
                {
                    RuleKey = rule.Key,
                    Column = columnName,
                    Type = rule.RuleDefinitionId ?? "",
                    Severity = blocking ? "blocking" : "warning",
                    Status = outcome.Status == "Failed" && accepted ? "Accepted" : outcome.Status,
                    FailingRows = outcome.FailingRows,
                    Detail = outcome.Detail,
                });
                if (outcome.Status == "Failed")
                {
                    if (open != null)
                    {
                        open.LastSeenAt = DateTime.UtcNow;
                        open.Title = $"{columnName}: {outcome.Detail}";
                        open.Severity = blocking ? "Critical" : "Warning";
                        if (string.Equals(open.Status, "Accepted", StringComparison.OrdinalIgnoreCase) && !accepted)
                            open.Status = "Open"; // the acceptance ran out: it's a live issue again
                        await _graphService.UpdateVertexAsync("DQViolation", open.Key, open);
                        await _graphService.CreateEdgeAsync("MetadataGraph", "TRIGGERED_BY", new TriggeredByEdge { From = open.Id, To = executionId });
                    }
                    else
                    {
                        var violation = new DQViolationVertex
                        {
                            Title = $"{columnName}: {outcome.Detail}",
                            ViolationType = rule.RuleDefinitionId,
                            DetectedAt = DateTime.UtcNow,
                            LastSeenAt = DateTime.UtcNow,
                            Status = "Open",
                            Severity = blocking ? "Critical" : "Warning",
                            TableId = tableId,
                            Column = columnName,
                            RuleKey = rule.Key,
                            // a new issue goes to the profile's owner (their Inbox)
                            OwnerId = owner?.OwnerId,
                            OwnerName = owner?.OwnerName,
                        };
                        var vId = await _graphService.CreateVertexAsync("DQViolation", violation);
                        await _graphService.CreateEdgeAsync("MetadataGraph", "TRIGGERED_BY", new TriggeredByEdge { From = vId, To = executionId });
                        rule.OpenViolationKey = vId.Split('/').Last();
                        await _graphService.UpdateVertexAsync("DQRule", rule.Key, rule);
                    }
                }
                else if (outcome.Status == "Success" && !string.IsNullOrEmpty(rule.OpenViolationKey))
                {
                    if (open != null)
                    {
                        open.Status = "Resolved";
                        open.ResolvedAt = DateTime.UtcNow;
                        open.ResolvedBy = "Passed on the next run";
                        await _graphService.UpdateVertexAsync("DQViolation", open.Key, open);
                    }
                    rule.OpenViolationKey = null;
                    await _graphService.UpdateVertexAsync("DQRule", rule.Key, rule);
                }
            }
        }

        /// <summary>
        /// For validity/integrity rules with a lookup table and field: counts rows whose value is not in the lookup
        /// (one query per rule). A lookup that can't be read is recorded as -1 so the rule reports an error.
        /// </summary>
        private async Task AddLookupCountsAsync(ConnectionDB connection, TableVertex table, UnifiedTable unifiedTable, string dialect, string tableId,
            List<DQRuleVertex> rules, List<(string name, ColumnProfileSnapshotVertex snapshot)> snapshots)
        {
            var ident = new System.Text.RegularExpressions.Regex(@"^[A-Za-z_][A-Za-z0-9_$]*(\.[A-Za-z_][A-Za-z0-9_$]*){0,3}$");
            foreach (var rule in rules.Where(r => r.RuleDefinitionId is "validity" or "integrity"))
            {
                var c = new RuleConditionHelper(rule.ConfiguredConditionsJson);
                var lookupTable = c.GetValue<string>(rule.RuleDefinitionId == "validity" ? "lookupTable" : "fkReferenceTable")?.Trim();
                var lookupField = c.GetValue<string>(rule.RuleDefinitionId == "validity" ? "lookupField" : "fkReferenceField")?.Trim();
                var snap = snapshots.FirstOrDefault(s => string.Equals(s.name, rule.TargetName, StringComparison.OrdinalIgnoreCase)).snapshot;
                if (snap == null || string.IsNullOrEmpty(lookupTable) || string.IsNullOrEmpty(lookupField)) continue;
                long count;
                if (!ident.IsMatch(lookupTable) || !ident.IsMatch(lookupField)) count = -1; // not a plain identifier: never put it in SQL
                else
                {
                    try
                    {
                        var provider = _serviceProvider.GetRequiredService<ValuePulse.Backend.Connectors.Profiling.DialectProviderFactory>().GetProvider(dialect);
                        var col = provider.QuoteIdentifier(rule.TargetName);
                        var sql = $"SELECT COUNT(*) AS n FROM {provider.GetQualifiedTableName(unifiedTable)} WHERE {col} IS NOT NULL AND {col} NOT IN (SELECT {lookupField} FROM {lookupTable} WHERE {lookupField} IS NOT NULL)";
                        var res = await ExecutePlatformQueryAsync(connection, sql, tableId, dialect);
                        var cell = res?.Output?.Rows?.Data?.FirstOrDefault()?.FirstOrDefault();
                        count = cell != null && long.TryParse(cell.ToString(), out var n) ? n : -1;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Lookup check failed for rule {Rule}", rule.Id);
                        count = -1;
                    }
                }
                snap.RuleMetrics ??= new Dictionary<string, long>();
                snap.RuleMetrics[rule.MetricKey("lookup")] = count;
            }
        }

        private static (string Status, double? MeasuredValue) EvaluateRule(
            DQRuleVertex rule,
            ColumnProfileSnapshotVertex profile,
            long totalRowCount) =>
            DataQualityRuleEvaluator.Evaluate(rule, profile, totalRowCount);
        private async Task TrackJobAsync(long jobExecutionId, Func<Task> action)
        {
            var job = await _context.JobExecutions.FindAsync(jobExecutionId);
            if (job == null) return;
            try
            {
                job.Status = JobStatus.Running;
                job.StartedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                await action();
                job.Status = JobStatus.Succeeded;
                job.FinishedAt = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                job.Status = JobStatus.Failed;
                job.Error = ex.Message;
                throw;
            }
            finally
            {
                job.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            }
        }

        private bool IsScheduledToRun(QualityProfileRunVertex profile)
        {
            // due when any active schedule fired since the last scheduled run; paused ones (or no cron) never are
            var lastRun = new DateTimeOffset(profile.LastScheduledRunAt ?? DateTime.UtcNow.AddYears(-1), TimeSpan.Zero);
            var next = ScheduleRules.NextOccurrence(ScheduleRules.ReadList(profile.Schedule, profile.Schedules), lastRun);
            return next.HasValue && next.Value <= DateTimeOffset.UtcNow;
        }

        private string ConvertCronAlias(string alias) => alias.ToLower() switch
        {
            "@hourly" => "0 * * * *",
            "@daily" => "0 0 * * *",
            "@weekly" => "0 0 * * 0",
            "@monthly" => "0 0 1 * *",
            _ => alias
        };
    }
}