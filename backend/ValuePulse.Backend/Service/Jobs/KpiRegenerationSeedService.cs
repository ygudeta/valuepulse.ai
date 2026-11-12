using System.Text.Json;
using Hangfire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;
using ValuePulse.Backend.Connectors.SqLGlot;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Query;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Services;
using Valuepulse.Backend.Agents.Tools;

namespace ValuePulse.Backend.API.Service.Jobs;

/// <summary>
/// Regenerates KPIs with dialect-aware sample rows (dev/test seed). Does not modify <see cref="TablePipelineService"/>.
/// Use <see cref="RunForAssetProductsAsync"/> to backfill KPIs for asset-kit products only; use <see cref="RunAsync"/> for a full graph table sweep.
/// </summary>
[Queue("default")]
public class KpiRegenerationSeedService
{
    private const int DefaultPageSize = 100;
    private const int SampleRowCount = 10;

    private enum RegenerateOutcome
    {
        Regenerated,
        SkippedOther,
        SkippedAlreadyHasKpis
    }

    private readonly ArangoGraphService _arangoService;
    private readonly RepositoryService _repositoryService;
    private readonly KpiGeneratorAgent _kpiAgent;
    private readonly IconSelectionTool _iconSelectionTool;
    private readonly DialectProviderFactory _dialectFactory;
    private readonly AppDbContext _dbContext;
    private readonly ILogger<KpiRegenerationSeedService> _logger;
    private readonly IConfiguration _config;

    public KpiRegenerationSeedService(
        ArangoGraphService arangoService,
        RepositoryService repositoryService,
        KpiGeneratorAgent kpiAgent,
        IconSelectionTool iconSelectionTool,
        DialectProviderFactory dialectFactory,
        AppDbContext dbContext,
        ILogger<KpiRegenerationSeedService> logger,
        IConfiguration config)
    {
        _arangoService = arangoService;
        _repositoryService = repositoryService;
        _kpiAgent = kpiAgent;
        _iconSelectionTool = iconSelectionTool;
        _dialectFactory = dialectFactory;
        _dbContext = dbContext;
        _logger = logger;
        _config = config;
    }

    [JobDisplayName("KPI regeneration seed (paged)")]
    public async Task RunAsync()
    {
        var pageSize = _config.GetValue("WorkflowSampleSeed:KpiRegenerationPageSize", DefaultPageSize);
        var offset = 0;
        var processed = 0;
        var skipped = 0;
        var skippedAlreadyHasKpis = 0;
        var failed = 0;

        while (true)
        {
            var batch = await _arangoService.GetTableVerticesPagedAsync(offset, pageSize);
            if (batch.Count == 0)
                break;

            foreach (var table in batch)
            {
                try
                {
                    var outcome = await RegenerateTableAsync(table);
                    switch (outcome)
                    {
                        case RegenerateOutcome.Regenerated:
                            processed++;
                            break;
                        case RegenerateOutcome.SkippedAlreadyHasKpis:
                            skippedAlreadyHasKpis++;
                            break;
                        default:
                            skipped++;
                            break;
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    _logger.LogError(ex, "KPI regeneration failed for table {TableId}", table.Id);
                }
            }

            offset += pageSize;
        }

        _logger.LogInformation(
            "KPI regeneration seed finished: processed={Processed}, skipped={Skipped}, skippedAlreadyHasKpis={SkippedAlreadyHasKpis}, failed={Failed}",
            processed, skipped, skippedAlreadyHasKpis, failed);
    }

    /// <summary>
    /// For each non-360 <c>asset</c> product with a <see cref="ProductDB.RepositoryId"/>, ensures KPIs exist for that repository table.
    /// Skips tables that already have any KPI (when <c>KpiRegenerationSkipWhenKpisExist</c> is true). Repository keys are de-duplicated across products.
    /// </summary>
    [JobDisplayName("KPI seed for asset products (repository tables)")]
    public async Task RunForAssetProductsAsync()
    {
        var companyId = _config.GetValue("WorkflowSampleSeed:KpiAssetProductCompanyId", 6L);

        IQueryable<ProductDB> query = _dbContext.Products
            .AsNoTracking()
            .Where(p => p.Kit == "asset" && p.RepositoryId != null && p.RepositoryId != "");

        if (companyId > 0)
            query = query.Where(p => p.CompanyId == companyId);

        var repositoryIds = await query.Select(p => p.RepositoryId!).ToListAsync();

        var tableKeys = repositoryIds
            .Select(r => r.Trim())
            .Where(r => r.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var processed = 0;
        var skipped = 0;
        var skippedAlreadyHasKpis = 0;
        var failed = 0;

        foreach (var tableKey in tableKeys)
        {
            try
            {
                var outcome = await RegenerateKpisForTableKeyAsync(tableKey);
                switch (outcome)
                {
                    case RegenerateOutcome.Regenerated:
                        processed++;
                        break;
                    case RegenerateOutcome.SkippedAlreadyHasKpis:
                        skippedAlreadyHasKpis++;
                        break;
                    default:
                        skipped++;
                        break;
                }
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogError(ex, "KPI regeneration failed for asset product table key {TableKey}", tableKey);
            }
        }

        _logger.LogInformation(
            "KPI asset-product seed finished: distinctTables={Tables}, processed={Processed}, skipped={Skipped}, skippedAlreadyHasKpis={SkippedAlreadyHasKpis}, failed={Failed}",
            tableKeys.Count, processed, skipped, skippedAlreadyHasKpis, failed);
    }

    private async Task<RegenerateOutcome> RegenerateTableAsync(TableVertex table)
    {
        if (string.IsNullOrEmpty(table.Key))
            return RegenerateOutcome.SkippedOther;

        return await RegenerateKpisForTableKeyAsync(table.Key);
    }

    /// <summary>Runs the same KPI pipeline as the table pipeline for a single Arango table key (<c>Table/_key</c>).</summary>
    private async Task<RegenerateOutcome> RegenerateKpisForTableKeyAsync(string tableKey)
    {
        var fullTableId = $"Table/{tableKey}";

        if (_config.GetValue("WorkflowSampleSeed:KpiRegenerationSkipWhenKpisExist", true))
        {
            var existingKpis = await _arangoService.GetAllKpisForTableAsync(fullTableId);
            if (existingKpis.Count > 0)
            {
                _logger.LogDebug(
                    "Skip {TableId}: already has {Count} KPI(s) (any test/valid state).",
                    fullTableId, existingKpis.Count);
                return RegenerateOutcome.SkippedAlreadyHasKpis;
            }
        }

        var tableDto = await _arangoService.GetTableWithColumnsByIdAsync(fullTableId);
        if (tableDto?.Table == null || tableDto.Columns == null || tableDto.Columns.Count == 0)
        {
            _logger.LogDebug("Skip {TableId}: no columns.", fullTableId);
            return RegenerateOutcome.SkippedOther;
        }

        // 2. FETCH DB VERTEX SAFELY using the fully qualified ID
        var dbVertex = await _arangoService.GetDatabaseByTableIdAsync(fullTableId);
        if (dbVertex == null || string.IsNullOrEmpty(dbVertex.ConnectionId))
        {
            _logger.LogDebug("Skip {TableId}: no database/connection.", fullTableId);
            return RegenerateOutcome.SkippedOther;
        }

        var unifiedTable = UnifiedConverter.FromGraph(tableDto);

        if (!long.TryParse(dbVertex.ConnectionId, out var connectionId))
        {
            _logger.LogDebug("Skip {TableId}: invalid ConnectionId.", fullTableId);
            return RegenerateOutcome.SkippedOther;
        }

        var connection = await _dbContext.Connections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == connectionId);
        if (connection == null)
        {
            _logger.LogDebug("Skip {TableId}: connection {ConnectionId} not found.", fullTableId, connectionId);
            return RegenerateOutcome.SkippedOther;
        }

        // 3. DIALECT DECOUPLING: Get the System key (for SqlGlot/DB) AND Prompt rules (for LLM)
        // NOTE: Ensure your SqlDialectMapper has the MapPlatformToSqlDialectString and GetLlmDialectPromptName methods!
        var systemDialect = SqlDialectMapper.MapPlatformToSqlDialectString(connection.PlatformName);
        var promptDialectHints = SqlDialectMapper.GetLlmDialectPromptName(connection.PlatformName);

        if (string.IsNullOrEmpty(systemDialect))
        {
            _logger.LogWarning("Skip {TableId}: unsupported platform {Platform}.", fullTableId, connection.PlatformName);
            return RegenerateOutcome.SkippedOther;
        }

        ISqlDialectProfileProvider profileProvider;
        try
        {
            profileProvider = _dialectFactory.GetProviderForKpiDialect(systemDialect);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Skip {TableId}: dialect {Dialect} not supported for profiling.", fullTableId, systemDialect);
            return RegenerateOutcome.SkippedOther;
        }

        await _arangoService.DeleteKpisForTableAsync(fullTableId);

        string? sampleJson = null;
        const bool regenerationSampleMode = true;
        try
        {
            var sampleSql = profileProvider.BuildSampleRowsSelectSql(unifiedTable, SampleRowCount);

            // 4. CONTEXT FIX: Pass DatabaseId, SchemaName, and TableName to the logger/runner
            var queryRequest = new QueryRequestModel
            {
                Input = sampleSql,
                Dialect = systemDialect,
                Limit = SampleRowCount,
                Skip = 0,
                TableId = tableKey,
                DatabaseId = dbVertex.Id,                // Correctly passed
                SchemaName = tableDto.Table.SchemaName,  // Correctly passed
                TableName = tableDto.Table.Name          // Correctly passed
            };

            var response = await _repositoryService.ExecuteQueryAsync(tableKey, queryRequest);
            sampleJson = BuildSampleJson(response, SampleRowCount);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Sample query failed for {TableId}; generating from schema only.", fullTableId);
            sampleJson = null;
        }

        // 5. INJECT BOTH DIALECT STRINGS into the generator
        var kpis = await _kpiAgent.GenerateKpisAsync(
            unifiedTable,
            fullTableId, // Must be "Table/Key" so the agent splits it safely
            unifiedTable.Columns,
            systemDialect,      // Goes into KPIVertex.Dialect
            promptDialectHints, // Goes into the LLM prompt
            sampleJson,
            regenerationSampleMode);

        if (kpis.Count == 0)
        {
            _logger.LogWarning("No KPIs generated for {TableId}.", fullTableId);
            return RegenerateOutcome.Regenerated;
        }

        await _iconSelectionTool.AssignIconsToKpisAsync(kpis, unifiedTable.Name);

        foreach (var kpi in kpis)
        {
            var kpiKey = await _arangoService.CreateVertexAsync("TableKpi", kpi);
            await _arangoService.UpsertEdgeAsync("HasKpi", fullTableId, kpiKey);
        }

        _logger.LogInformation("Regenerated {Count} KPIs for {TableId}.", kpis.Count, fullTableId);
        return RegenerateOutcome.Regenerated;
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
