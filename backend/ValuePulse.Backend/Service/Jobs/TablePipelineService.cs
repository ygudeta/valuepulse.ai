using Hangfire;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Query;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.DataQuality;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Helper;
using ValuePulse.Backend.Services;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Utility;

namespace ValuePulse.Backend.API.Service.Jobs
{
    [Queue("default")]
    [AutomaticRetry(Attempts = 0)]
    public class TablePipelineService
    {
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _graphService;
        private readonly ColumnClassifierAgent _classifierAgent;
        private readonly KpiGeneratorAgent _kpiAgent;
        private readonly ProfilingQueryGeneratorAgent _profilingAgent;
        private readonly QdrantVectorService _qdrantVectorService;
        private readonly AzureOpenAIEmbeddingService _embeddingService;
        private readonly ILogger<TablePipelineService> _logger;
        private readonly OpenAiConnector _openAiConnector;
        private readonly SemanticJobService _semanticJobService;
        private readonly IDqRuleSuggestionOrchestrator _dqRuleOrchestrator;
        private readonly IconSelectionTool _iconSelectionTool;

        private readonly RepositoryService _repositoryService;
        private readonly DialectProviderFactory _dialectFactory;
        private readonly ValueDictionaryService? _valueDictionary;

        public TablePipelineService(
            AppDbContext context,
            ArangoGraphService graphService,
            ColumnClassifierAgent classifierAgent,
            KpiGeneratorAgent kpiAgent,
            ProfilingQueryGeneratorAgent profilingAgent,
            QdrantVectorService qdrantVectorService,
            AzureOpenAIEmbeddingService embeddingService,
            OpenAiConnector openAiConnector,
            SemanticJobService semanticJobService,
            IDqRuleSuggestionOrchestrator dqRuleOrchestrator,
            IconSelectionTool iconSelectionTool,
            RepositoryService repositoryService,
            DialectProviderFactory dialectFactory,
            ILogger<TablePipelineService> logger,
            ValueDictionaryService? valueDictionary = null)
        {
            _valueDictionary = valueDictionary;
            _context = context;
            _graphService = graphService;
            _classifierAgent = classifierAgent;
            _kpiAgent = kpiAgent;
            _profilingAgent = profilingAgent;
            _qdrantVectorService = qdrantVectorService;
            _embeddingService = embeddingService;
            _openAiConnector = openAiConnector;
            _semanticJobService = semanticJobService;
            _dqRuleOrchestrator = dqRuleOrchestrator;
            _iconSelectionTool = iconSelectionTool;
            _repositoryService = repositoryService ?? throw new ArgumentNullException(nameof(repositoryService));
            _dialectFactory = dialectFactory ?? throw new ArgumentNullException(nameof(dialectFactory));
            _logger = logger;
        }

        
        [JobDisplayName("Generate DQ Rules: {1}")]
        public async Task RunQualityRuleGenerationAsync(long jobExecutionId, string tableId, string tableFullName)
        {
            await TrackJobAsync(jobExecutionId, async () =>
            {
                if (!await _graphService.TableHasRulesAsync(tableId))
                {
                    await _dqRuleOrchestrator.SuggestAndSaveInitialRulesAsync(tableId, tableFullName);
                }
            });
        }

        [JobDisplayName("Generate Table Summary: {1}")]
        public async Task RunTableSummaryGenerationAsync(long jobExecutionId, string tableId, string tableKey)
        {
            await TrackJobAsync(jobExecutionId, async () =>
            {
                var tableDto = await _graphService.GetTableWithColumnsByIdAsync(tableId);
                if (tableDto?.Table == null) throw new Exception("Table not found");

                var unifiedTable = UnifiedConverter.FromGraph(tableDto);
                var description = await _openAiConnector.GenerateTableDescriptionStructuredAsync(unifiedTable);
                var summary = description.Summary ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(summary))
                {
                    var table = await _graphService.GetTableByIdAsync(tableId);
                    table.Summary = summary;
                    if (!string.IsNullOrWhiteSpace(description.FriendlyName))
                        table.FriendlyName = description.FriendlyName;
                    await _iconSelectionTool.AssignIconAndColorToTableAsync(table, summary, table.FriendlyName);
                    await _graphService.UpdateVertexAsync<TableVertex>("Table", table.Key, table);
                }
            });
        }

        [JobDisplayName("Classify Columns: {1}")]
        public async Task RunClassificationAsync(long jobExecutionId, string tableId, string tableKey)
        {
            await TrackJobAsync(jobExecutionId, () => ClassifyTableAsync(tableId));
        }

        /// <summary>
        /// Copies onto <paramref name="column"/> (read before a long AI call) what a person saved on the stored copy since:
        /// description, classification, facts and value meanings. The AI's write would otherwise put the old values back.
        /// </summary>
        public static void KeepPersonEdits(ColumnVertex column, ColumnVertex? stored)
        {
            if (stored == null) return;
            var mine = column.Stewardship ??= new ColumnStewardship();
            var theirs = stored.Stewardship;
            if (theirs?.PersonDescribed == true)
            {
                column.Description = stored.Description;
                (mine.DescriptionBy, mine.DescriptionByName, mine.DescriptionAt) = (theirs.DescriptionBy, theirs.DescriptionByName, theirs.DescriptionAt);
            }
            if (theirs?.PersonClassified == true)
            {
                column.Classification = stored.Classification;
                (mine.ClassificationBy, mine.ClassificationByName, mine.ClassificationAt) = (theirs.ClassificationBy, theirs.ClassificationByName, theirs.ClassificationAt);
            }
            if (stored.Facts?.By == "person") column.Facts = stored.Facts;
            if (stored.Values != null && column.Values != null)
                foreach (var v in stored.Values.Where(v => v.MeaningBy == "person"))
                    if (column.Values.FirstOrDefault(x => x.Value == v.Value) is { } e)
                        (e.Meaning, e.MeaningBy, e.MeaningByName, e.MeaningAt) = (v.Meaning, v.MeaningBy, v.MeaningByName, v.MeaningAt);
        }

        /// <summary>
        /// Classifies (and describes) a table's columns from evidence. A person's classification or description is kept;
        /// a different AI answer is stored as a suggestion.
        /// </summary>
        public async Task ClassifyTableAsync(string tableId)
        {
            {
                var tableDto = await _graphService.GetTableWithColumnsByIdAsync(tableId);
                var unifiedCols = tableDto.Columns.Select(c => new UnifiedColumn
                {
                    Name = c.Name,
                    DataType = c.DataType,
                    Description = c.Description,
                    IsNullable = bool.TryParse(c.IsNullable, out var b) && b
                }).ToList();

                var columnSummary = await _openAiConnector.GenerateSemanticMultiColumnAsync(unifiedCols);
                PromptGenerator.AssignSemanticProfilesFromJsonResponse(columnSummary, unifiedCols);

                // evidence: real values (formats, ranges, categories) decide before names do
                var samples = RepositoryService.SamplesByColumn(await _repositoryService.GetSampleRowsAsync(tableId, 100));
                var classifiedCols = await _classifierAgent.ClassifyAsync(tableDto.Table.Name, unifiedCols, samples);

                foreach (var col in classifiedCols)
                {
                    var column = tableDto.Columns.FirstOrDefault(c => c.Name == col.Name);
                    if (column == null) continue;

                    // the AI call takes minutes: a person may have described or classified the column meanwhile (a fresh
                    // table, right after it appeared). Take their answer from the stored column so it is not overwritten.
                    KeepPersonEdits(column, await _graphService.GetVertexByKeyAsync<ColumnVertex>("Column", column.Key));

                    // a person's classification and description are theirs: the AI keeps a different answer as a suggestion
                    var now = DateTime.UtcNow;
                    var steward = column.Stewardship ??= new ColumnStewardship();
                    var aiDescription = col.SemanticProfile?.Description ?? col.Description ?? column.Description;
                    if (steward.PersonDescribed)
                    {
                        if (!string.IsNullOrWhiteSpace(aiDescription) && !string.Equals(aiDescription, column.Description, StringComparison.Ordinal))
                            (steward.SuggestedDescription, steward.SuggestedAt) = (aiDescription, now);
                    }
                    else
                    {
                        column.Description = aiDescription;
                        (steward.DescriptionBy, steward.DescriptionByName, steward.DescriptionAt) = ("ai", null, now);
                    }
                    if (steward.PersonClassified)
                    {
                        if (col.Classification != null && !string.Equals(col.Classification.AttributeKey, column.Classification?.AttributeKey, StringComparison.OrdinalIgnoreCase))
                            (steward.SuggestedClassification, steward.SuggestedAt) = (col.Classification, now);
                        // facts about the data still update under a person's classification
                        if (column.Classification != null && col.Classification != null)
                        {
                            column.Classification.StorageIssue = col.Classification.StorageIssue;
                            if (column.Classification.Kind is "category" or "flag" && col.Classification.AllowedValues != null)
                                column.Classification.AllowedValues = col.Classification.AllowedValues;
                        }
                    }
                    else
                    {
                        column.Classification = col.Classification;
                        (steward.ClassificationBy, steward.ClassificationByName, steward.ClassificationAt) = ("ai", null, now);
                    }
                    column.BusinessMeaning = col.BusinessMeaning;
                    column.SemanticProfile = col.SemanticProfile;
                    await _graphService.UpdateVertexAsync<ColumnVertex>("Column", column.Key, column);
                }
            }

            // Observed data profile and value dictionaries, refreshed on every run (certified meanings are kept). They run
            // here, before KPI and semantic-view generation, so those build on the stored values and formats instead of
            // assuming them.
            if (_valueDictionary != null)
            {
                try
                {
                    var r = await _valueDictionary.BuildForTableAsync(tableId, draftMeanings: true);
                    _logger.LogInformation("Data profile for {Table}: {Dicts} value dictionaries, {Meanings} meanings drafted", r.Table, r.Dictionaries, r.Meanings);
                    if (r.Notes.Count > 0) _logger.LogWarning("Data profile for {Table}: {Notes}", r.Table, string.Join(" | ", r.Notes.Take(5)));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Data profile / value dictionary failed for {TableId}; generation continues without it", tableId);
                }
            }
        }

        [JobDisplayName("Setup Profiling: {1}")]
        public async Task RunProfilingSetupAsync(long jobExecutionId, string tableId, string tableKey, string sqlDialect)
        {
            await TrackJobAsync(jobExecutionId, async () =>
            {
                var tableDto = await _graphService.GetTableWithColumnsByIdAsync(tableId);
                var unifiedTable = UnifiedConverter.FromGraph(tableDto);

                string profilingTaskKey = GenerateDeterministicKey($"{tableKey}|profilingtask");

                //var allActiveRules = new List<DQRuleVertex>();

                //foreach (var col in tableDto.Columns)
                //{
                //    // Reuse existing method to get rules per column
                //    var colRules = await _graphService.GetRulesForColumnAsync(col.Id);

                //    // Optional: Filter for IsEnabled if your vertex has that property
                //    if (colRules != null)
                //    {
                //        allActiveRules.AddRange(colRules.Where(r => r.IsEnabled));
                //    }
                //}

                var profilingSql = _profilingAgent.GenerateProfilingQuery(unifiedTable, sqlDialect, new List<DQRuleVertex>());

                var profilingTask = new ProfilingTaskVertex
                {
                    Key = profilingTaskKey,
                    TargetTableId = tableId.Split('/')[1],
                    TargetTableFullName = tableDto.Table.FullName,
                    SqlDialect = sqlDialect,
                    ProfilingSql = profilingSql,
                    Status = "Pending",
                    CreatedAt = DateTime.UtcNow
                };

                await _graphService.UpsertVertexAsync("ProfilingTask", profilingTaskKey, profilingTask);
            });
        }

        [JobDisplayName("Generate KPIs: {1}")]
        public async Task RunKpiGenerationAsync(long jobExecutionId, string tableId, string tableKey, string sqlDialect)
        {
            await TrackJobAsync(jobExecutionId, async () =>
            {
                var tableDto = await _graphService.GetTableWithColumnsByIdAsync(tableId);
                var unifiedTable = UnifiedConverter.FromGraph(tableDto);

                var promptDialectHints = SqlDialectMapper.GetLlmDialectPromptName(sqlDialect);

                // Fetch sample rows to ground the LLM in real data; fall back to schema-only if unavailable.
                string? sampleJson = null;
                bool sampleAttempted = true;
                try
                {
                    var dbVertex = await _graphService.GetDatabaseByTableIdAsync(tableId);
                    if (dbVertex != null && !string.IsNullOrEmpty(dbVertex.ConnectionId))
                    {
                        const int SampleRowCount = 10;
                        var profileProvider = _dialectFactory.GetProviderForKpiDialect(sqlDialect);
                        var sampleSql = profileProvider.BuildSampleRowsSelectSql(unifiedTable, SampleRowCount);

                        var queryRequest = new QueryRequestModel
                        {
                            Input = sampleSql,
                            Dialect = sqlDialect,
                            Limit = SampleRowCount,
                            Skip = 0,
                            TableId = tableKey,
                            DatabaseId = dbVertex.Id,
                            SchemaName = tableDto.Table.SchemaName,
                            TableName = tableDto.Table.Name
                        };

                        var response = await _repositoryService.ExecuteQueryAsync(tableKey, queryRequest);
                        sampleJson = BuildSampleJson(response, SampleRowCount);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Sample query failed for {TableId}; generating KPIs from schema only.", tableId);
                    sampleJson = null;
                }

                // observed facts per column (profile + value dictionary) so KPIs use real codes and formats
                Dictionary<string, string>? observed = null;
                try
                {
                    var graphCols = await _graphService.GetColumnsForTable(tableId.StartsWith("Table/") ? tableId : "Table/" + tableId);
                    observed = graphCols.Where(c => c?.Name != null).GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First())
                        .Select(c => (c.Name, Line: ValuePulse.Backend.Connectors.AI.SemanticDiscoveryAgent.ObservedAndValues(c)))
                        .Where(x => x.Line != null)
                        .ToDictionary(x => x.Name, x => x.Line!, StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception ex) { _logger.LogWarning(ex, "Observed column facts unavailable for {TableId}", tableId); }

                var kpis = await _kpiAgent.GenerateKpisAsync(
                    unifiedTable,
                    tableId,
                    unifiedTable.Columns,
                    sqlDialect,
                    promptDialectHints,
                    sampleJson,
                    sampleAttempted,
                    observed);
                await _iconSelectionTool.AssignIconsToKpisAsync(kpis, unifiedTable.Name);

                foreach (var kpi in kpis)
                {
                    var kpiKey = await _graphService.CreateVertexAsync("TableKpi", kpi);
                    await _graphService.UpsertEdgeAsync("HasKpi", tableId, kpiKey);
                }
            });
        }

        [JobDisplayName("Build Semantic View: {1}")]
        public async Task RunSemanticViewBuildAsync(long jobExecutionId, string tableId)
        {
            await TrackJobAsync(jobExecutionId, async () =>
            {
                await _semanticJobService.BuildSemanticViewForTableAsync(jobExecutionId, tableId);
            });
        }

        [JobDisplayName("Index Vectors: {1}")]
        public async Task RunVectorizationAsync(long jobExecutionId, string tableId, string tableKey, long tenantId)
        {
            // Search indexing is the last, optional step: the table is already catalogued, described and usable.
            // If indexing fails (e.g. the embedding service is unreachable) the step finishes with a warning
            // carrying the real error instead of failing the whole catalog scan.
            string? indexWarning = null;
            await TrackJobAsync(jobExecutionId, async () =>
            {
              try
              {
                var docsToIndex = new List<UniversalSearchDocument>();

                var tableDto = await _graphService.GetTableWithColumnsByIdAsync(tableId);
                if (tableDto?.Table == null) throw new Exception($"Table {tableId} not found in Graph.");

                var unifiedTable = UnifiedConverter.FromGraph(tableDto);
                var tableStats = await _graphService.GetTableWithStatsById(tableId);
                var kpis = await _graphService.GetTopKpisForTableAsync(tableId);

                var job = await _context.JobExecutions.FindAsync(jobExecutionId);
                var companyId = job?.CompanyId ?? tenantId;

                // A. INDEX THE TABLE
                string tableSummary = tableDto.Table.Summary ?? "";
                var tableText = UnifiedTableTextConverter.Build(unifiedTable, tableStats.Stats);
                var tableVector = await _embeddingService.GetEmbeddingAsync(tableText);

                string catalogName = tableDto.Table.DataBaseName;
                string schemaName = tableDto.Table.SchemaName;

                var tableSparseInput = $"{unifiedTable.Name} {unifiedTable.Schema} {catalogName} {schemaName}";
                var tableSparseVector = _qdrantVectorService.GenerateSparseVector(tableSparseInput);

                docsToIndex.Add(new UniversalSearchDocument
                {
                    Id = tableKey,
                    Type = "Table",
                    SubType = tableDto.Table.TableType ?? "BASE TABLE",
                    Name = unifiedTable.Name,
                    Description = $"{unifiedTable.Name} ({tableDto.Table.FullName}). {tableSummary}",
                    Route = $"/repository/{tableKey}",
                    DenseVector = tableVector.ToArray(),
                    SparseVector = tableSparseVector,
                    TenantId = tenantId,
                    Owner = "System",
                    AdditionalPayload = new Dictionary<string, object>
                    {
                        { "full_name", tableDto.Table.FullName },
                        { "database_name", catalogName },
                        { "schema_name", schemaName },
                        { "row_count", tableStats?.Stats.EstimatedRowCount ?? 0 },
                        { "last_modified", tableStats?.Stats.LastActivityTimestamp ?? DateTime.MinValue }
                    }
                });

                // B. INDEX THE COLUMNS
                foreach (var col in unifiedTable.Columns)
                {
                    string colDescription = col.SemanticProfile?.Description ?? col.BusinessMeaning ?? "";
                    string colText = $"Column: {col.Name}. Data Type: {col.DataType}. Meaning: {colDescription}. Parent Table: {unifiedTable.Name} ({tableDto.Table.FullName})";
                    var colVector = await _embeddingService.GetEmbeddingAsync(colText);

                    var colSparseInput = $"{col.Name} {unifiedTable.Name}";
                    var colSparseVector = _qdrantVectorService.GenerateSparseVector(colSparseInput);

                    string colSearchKey = GenerateDeterministicKey($"{tableKey}|{col.Name}|search");

                    docsToIndex.Add(new UniversalSearchDocument
                    {
                        Id = colSearchKey,
                        Type = "Column",
                        SubType = col.Classification?.AttributeLabel ?? "Attribute",
                        Name = col.Name,
                        Description = colDescription,
                        Route = $"/repository/{tableKey}?column={col.Name}",
                        DenseVector = colVector.ToArray(),
                        SparseVector = colSparseVector,
                        TenantId = tenantId,
                        Owner = "System",
                        AdditionalPayload = new Dictionary<string, object>
                        {
                            { "parent_table", unifiedTable.Name },
                            { "parent_full_name", tableDto.Table.FullName },
                            { "data_type", col.DataType },
                            { "is_primary_key", col.IsPrimaryKey },
                            { "is_pii", ClassificationTaxonomy.IsSensitive(col.Classification) || ClassificationTaxonomy.SensitivityRank(col.Classification?.Sensitivity) >= 2 }
                        }
                    });
                }

                // C. INDEX KPIS
                if (kpis != null && kpis.Any())
                {
                    foreach (var kpi in kpis)
                    {
                        string kpiText = $"Metric: {kpi.Title}. Logic: {kpi.Expression}. Description: {kpi.Description}. Parent Table: {unifiedTable.Name}";
                        var kpiVector = await _embeddingService.GetEmbeddingAsync(kpiText);

                        var kpiSparseInput = $"{kpi.Title} {unifiedTable.Name}";
                        var kpiSparseVector = _qdrantVectorService.GenerateSparseVector(kpiSparseInput);

                        string kpiSearchKey = GenerateDeterministicKey($"{tableKey}|kpi|{kpi.Title}");

                        docsToIndex.Add(new UniversalSearchDocument
                        {
                            Id = kpiSearchKey,
                            Type = "Metric",
                            SubType = "AutoGenerated",
                            Name = kpi.Title,
                            Description = kpi.Description,
                            Route = $"/repository/{tableKey}?tab=kpi",
                            DenseVector = kpiVector.ToArray(),
                            SparseVector = kpiSparseVector,
                    TenantId = companyId,
                            Owner = "AI Agent",
                            AdditionalPayload = new Dictionary<string, object>
                            {
                                { "expression", kpi.Expression },
                                { "parent_table", unifiedTable.Name },
                                { "parent_full_name", tableDto.Table.FullName },
                            }
                        });
                    }
                }

                await _qdrantVectorService.UpsertUniversalDocumentsAsync("metadata_collection", docsToIndex);
              }
              catch (Exception ex)
              {
                  _logger.LogWarning(ex, "Search indexing skipped for {TableId}", tableId);
                  indexWarning = JobDescriptionGenerator.SearchIndexSkippedPrefix + JobDescriptionGenerator.RawDetail(ex);
              }
            });

            if (indexWarning != null)
            {
                // Succeeded + Error = "finished with a warning" (see JobDescriptionGenerator.IsWarning).
                var job = await _context.JobExecutions.FindAsync(jobExecutionId);
                if (job != null)
                {
                    job.Error = indexWarning;
                    await _context.SaveChangesAsync();
                }
            }
        }

        private async Task TrackJobAsync(long jobExecutionId, Func<Task> action)
        {
            var job = await _context.JobExecutions.FindAsync(jobExecutionId);
            if (job == null) return;

            try
            {
                job.Status = JobStatus.Running;
                job.StartedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();

                // AI calls in this step run for the connection's company (its AI Models settings, its usage)
                using (job.CompanyId > 0 ? AiCallScope.ForCompany(job.CompanyId) : null)
                    await action();

                job.Status = JobStatus.Succeeded;
                job.FinishedAt = DateTime.UtcNow;
                job.DurationMs = (long)(DateTime.UtcNow - job.StartedAt.Value).TotalMilliseconds;
            }
            catch (Exception ex)
            {
                job.Status = JobStatus.Failed;
                job.Error = ex.Message;
                _logger.LogError(ex, "Job {JobId} failed", jobExecutionId);
                throw;
            }
            finally
            {
                job.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            }
        }

        private string GenerateDeterministicKey(string input)
        {
            using (var sha256 = SHA256.Create())
            {
                var bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(input));
                return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
            }
        }

        private static string? BuildSampleJson(RepositoryQueryResponse? response, int maxRows)
        {
            if (response?.Output?.Rows == null || response.Output.Rows.Count == 0)
                return null;

            var cols = response.Output.Columns?.Select(c => c.Name).ToList() ?? new List<string>();
            var rows = response.Output.Rows.Take(maxRows).ToList();
            var list = new List<Dictionary<string, object?>>();
            foreach (var row in rows)
            {
                var dict = new Dictionary<string, object?>();
                for (var j = 0; j < cols.Count && j < row.Count; j++)
                    dict[cols[j] ?? $"col{j}"] = row[j];
                list.Add(dict);
            }

            return JsonSerializer.Serialize(list);
        }
    }
}