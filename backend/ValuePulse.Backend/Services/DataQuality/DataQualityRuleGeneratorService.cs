using System.Text.Json;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Repository.DataQuality;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.DataQuality;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.Services.DataQuality;

/// <summary>
/// AI rule suggestion and persistence (single path for API and ingestion pipelines).
/// </summary>
public class DataQualityRuleGeneratorService : IDqRuleSuggestionOrchestrator
{
    private readonly ArangoGraphService _graphService;
    private readonly DQRuleSuggesterAgent _ruleSuggesterAgent;
    private readonly ILogger<DataQualityRuleGeneratorService> _logger;

    public DataQualityRuleGeneratorService(
        ArangoGraphService graphService,
        DQRuleSuggesterAgent ruleSuggesterAgent,
        ILogger<DataQualityRuleGeneratorService> logger)
    {
        _graphService = graphService;
        _ruleSuggesterAgent = ruleSuggesterAgent;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task SuggestAndSaveInitialRulesAsync(string tableId, string tableFullName, CancellationToken cancellationToken = default)
    {
        await PersistSuggestionsInternalAsync(tableId, logContext: tableFullName, cancellationToken, returnDtos: false);
    }

    /// <summary>
    /// Suggests rules and persists new <see cref="DQRuleVertex"/> documents; returns API models for created rules only.
    /// </summary>
    public async Task<IEnumerable<QualityRule>?> SuggestDataQualityRulesAsync(string tableId, CancellationToken cancellationToken = default)
    {
        return await PersistSuggestionsInternalAsync(tableId, logContext: tableId, cancellationToken, returnDtos: true);
    }

    private async Task<IEnumerable<QualityRule>?> PersistSuggestionsInternalAsync(
        string tableId,
        string logContext,
        CancellationToken cancellationToken,
        bool returnDtos)
    {
        _logger.LogInformation("DQ rule suggestion for {Context}", LogSafe.Clean(logContext));

        var unifiedTable = await _graphService.GetUnifiedTableByIdAsync(tableId);
        if (unifiedTable == null)
        {
            _logger.LogWarning("Could not find unified table for {TableId}", LogSafe.Clean(tableId));
            return returnDtos ? null : null;
        }

        var suggestions = await _ruleSuggesterAgent.SuggestRulesAsync(unifiedTable);
        if (!suggestions.Any())
        {
            _logger.LogInformation("No DQ rules suggested for {Context}", LogSafe.Clean(logContext));
            return returnDtos ? Array.Empty<QualityRule>() : null;
        }

        var created = new List<QualityRule>();

        foreach (var suggestion in suggestions)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var targetId = suggestion.TargetType.Equals("Table", StringComparison.OrdinalIgnoreCase)
                ? tableId
                : await _graphService.FindColumnIdByNameAsync(tableId, suggestion.TargetName);

            if (string.IsNullOrEmpty(targetId))
            {
                _logger.LogWarning("Skipping suggested rule for missing target {TargetType} '{TargetName}'", suggestion.TargetType, suggestion.TargetName);
                continue;
            }

            var candidate = new DQRuleVertex
            {
                RuleDefinitionId = suggestion.RuleDefinitionId,
                TargetType = suggestion.TargetType,
                TargetName = suggestion.TargetName,
                Description = suggestion.SuggestionReason,
                ConfiguredConditionsJson = suggestion.SuggestedConditions.GetRawText(),
                IsEnabled = true
            };

            var existing = await GetRulesForTargetAsync(targetId);
            if (IsDuplicate(candidate, existing))
            {
                _logger.LogDebug("Skipping duplicate DQ rule {Rule} for target {TargetId}", candidate.RuleDefinitionId, LogSafe.Clean(targetId));
                continue;
            }

            var ruleId = await _graphService.CreateVertexAsync("DQRule", candidate);
            await _graphService.CreateEdgeAsync("MetadataGraph", "APPLIES_TO", new AppliesToEdge { From = ruleId, To = targetId });

            candidate.Id = ruleId;
            if (returnDtos)
                created.Add(MapRuleVertexToApiModel(candidate));
        }

        return returnDtos ? created : null;
    }

    private static bool IsDuplicate(DQRuleVertex candidate, IEnumerable<DQRuleVertex> existing)
    {
        var sig = DqRuleDuplicateSignature.Compute(candidate);
        return existing.Any(e => DqRuleDuplicateSignature.Compute(e) == sig);
    }

    private async Task<IEnumerable<DQRuleVertex>> GetRulesForTargetAsync(string targetId)
    {
        if (targetId.StartsWith("Column/", StringComparison.OrdinalIgnoreCase))
            return await _graphService.GetRulesForColumnAsync(targetId);
        return await _graphService.GetRulesForOwnerAsync(targetId);
    }

    private QualityRule MapRuleVertexToApiModel(DQRuleVertex vertex)
    {
        var ruleDefinitions = _ruleSuggesterAgent._ruleDefinitions;
        var ruleDefinition = ruleDefinitions.FirstOrDefault(rd =>
            rd.Id.Equals(vertex.RuleDefinitionId, StringComparison.OrdinalIgnoreCase));

        var qualityRule = new QualityRule
        {
            Id = vertex.RuleDefinitionId,
            Label = ruleDefinition?.Label ?? vertex.RuleDefinitionId,
            Note = vertex.Description,
            Color = ruleDefinition?.Color ?? vertex.Color
        };

        if (!string.IsNullOrEmpty(vertex.ConfiguredConditionsJson) && ruleDefinition != null)
        {
            try
            {
                var jsonElement = JsonDocument.Parse(vertex.ConfiguredConditionsJson).RootElement;
                qualityRule.Conditions = RuleMapper.MapParametersToConditions(jsonElement, ruleDefinition);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Failed to parse ConfiguredConditionsJson for rule vertex {RuleId}", vertex.Id);
            }
        }

        return qualityRule;
    }
}
