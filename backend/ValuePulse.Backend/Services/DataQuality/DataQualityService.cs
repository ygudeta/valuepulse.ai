using System.Globalization;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Repository.DataQuality;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ChartComponent = ValuePulse.Backend.Models.API.Repository.DataQuality.ChartComponent;
using Option = ValuePulse.Backend.Models.API.Repository.DataQuality.Option;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.Services.DataQuality;

/// <summary>
/// Data quality profiles, repository updates that include DQ rules, and profiling task creation.
/// </summary>
public class DataQualityService
{
    private readonly ArangoGraphService _arangoService;
    private readonly ILogger<DataQualityService> _logger;
    private readonly AppDbContext _context;
    private readonly ProfilingQueryGeneratorAgent _profilingAgent;
    private readonly DQRuleSuggesterAgent _ruleSuggesterAgent;
    private readonly IServiceProvider _serviceProvider;

    public DataQualityService(
        ArangoGraphService arangoService,
        ILogger<DataQualityService> logger,
        AppDbContext context,
        ProfilingQueryGeneratorAgent profilingAgent,
        DQRuleSuggesterAgent ruleSuggesterAgent,
        IServiceProvider serviceProvider)
    {
        _arangoService = arangoService;
        _logger = logger;
        _context = context;
        _profilingAgent = profilingAgent;
        _ruleSuggesterAgent = ruleSuggesterAgent;
        _serviceProvider = serviceProvider;
    }

    private List<DQRuleSuggesterAgent.RuleDefinition> GetDefinitions() => _ruleSuggesterAgent._ruleDefinitions;

    /// <summary>
    /// Builds column definitions including persisted DQ rules (for table detail API).
    /// </summary>
    public async Task<List<Definition>> BuildDefinitionsWithRulesAsync(TableWithColumnsDto tableDto)
    {
        var ruleTasks = new Dictionary<string, Task<IEnumerable<DQRuleVertex>>>();
        foreach (var col in tableDto.Columns)
        {
            var columnId = "Column/" + col.Key;
            ruleTasks[columnId] = _arangoService.GetRulesForOwnerAsync(columnId);
        }
        await Task.WhenAll(ruleTasks.Values);

        var definitions = new List<Definition>();
        foreach (var col in tableDto.Columns)
        {
            var definition = MapColumnVertexToDefinition(col);
            var columnId = "Column/" + col.Key;
            var columnRules = await ruleTasks[columnId];
            if (columnRules != null)
                definition.Rules = columnRules.Select(MapRuleVertexToApiModel).ToList();
            definitions.Add(definition);
        }
        return definitions;
    }

    public async Task<RepositoryBase?> CreateProfilingTaskAsync(string tableId)
    {
        _logger.LogInformation("Initiating manual profiling task creation for table: {TableId}", LogSafe.Clean(tableId));

        var dbVertex = await _arangoService.GetDatabaseByTableIdAsync(tableId);
        if (dbVertex == null || string.IsNullOrEmpty(dbVertex.ConnectionId))
        {
            _logger.LogWarning("Could not find database or connection info for table {TableId}", LogSafe.Clean(tableId));
            return null;
        }

        var connection = await _context.Connections.FindAsync(long.Parse(dbVertex.ConnectionId));
        if (connection == null)
        {
            _logger.LogWarning("Connection not found for ID {ConnectionId} associated with table {TableId}", dbVertex.ConnectionId, LogSafe.Clean(tableId));
            return null;
        }

        var dialectEnum = SqlDialectMapper.MapPlatformToSqlDialect(connection.PlatformName);
        if (dialectEnum == null)
        {
            _logger.LogWarning("Unsupported platform for profiling: {PlatformName}", connection.PlatformName);
            return null;
        }

        var unifiedTable = await _arangoService.GetUnifiedTableByIdAsync(tableId);
        if (unifiedTable == null)
        {
            _logger.LogWarning("Could not retrieve table structure for {TableId} to generate profiling query.", LogSafe.Clean(tableId));
            return null;
        }

        var dialectString = SqlDialectMapper.ToSqlGlotString(dialectEnum.Value);
        var profilingSql = _profilingAgent.GenerateProfilingQuery(unifiedTable, dialectString, new List<DQRuleVertex>());

        var profilingTask = new ProfilingTaskVertex
        {
            TargetTableId = tableId,
            TargetTableFullName = unifiedTable.Database + "." + unifiedTable.Schema + "." + unifiedTable.Name,
            SqlDialect = dialectString,
            ProfilingSql = profilingSql,
            Status = "Pending",
            CreatedAt = DateTime.UtcNow
        };

        var taskId = await _arangoService.CreateVertexAsync("ProfilingTask", profilingTask);
        _logger.LogInformation("Successfully created manual profiling task {TaskId} for table {TableId}", taskId, LogSafe.Clean(tableId));

        var repo = _serviceProvider.GetRequiredService<RepositoryService>();
        return await repo.GetRepositoryDetailsAsync(tableId);
    }

    public async Task<RepositoryBase?> UpdateRepositoryDetailsAsync(string tableId, RepositoryUpdatePayload payload)
    {
        _logger.LogInformation("Updating repository details for table: {TableId}", LogSafe.Clean(tableId));

        var tableVertex = await _arangoService.GetVertexByIdAsync<TableVertex>(tableId);
        if (tableVertex == null)
        {
            _logger.LogWarning("Update failed: Table with ID '{TableId}' not found.", LogSafe.Clean(tableId));
            return null;
        }

        if (!string.IsNullOrWhiteSpace(payload.Note))
        {
            tableVertex.Summary = payload.Note;
            tableVertex.LastUpdatedAt = DateTime.UtcNow;
            var (tableCollection, tableKey) = ParseVertexId(tableId);
            await _arangoService.UpdateVertexAsync(tableCollection, tableKey, tableVertex);
        }

        var userName = new Lazy<string?>(() =>
        {
            var me = _serviceProvider.GetService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
            return me == null ? null : _context.Users.Where(u => u.Id == me.UserId).Select(u => u.Name).FirstOrDefault();
        });

        if (payload.Definitions != null)
        {
            foreach (var defPayload in payload.Definitions)
            {
                var columnId = "Column/" + defPayload.Id;
                var column = await _arangoService.GetVertexByIdAsync<ColumnVertex>(columnId);
                if (column == null)
                {
                    _logger.LogWarning("Skipping update for non-existent column with ID: {ColumnId}", LogSafe.Clean(defPayload.Id));
                    continue;
                }

                // only what actually changed is written; a person's change is recorded as theirs (the AI won't overwrite it)
                var steward = column.Stewardship ??= new ColumnStewardship();
                var now = DateTime.UtcNow;
                var changed = false;
                if (defPayload.Note != null && !string.Equals(defPayload.Note, column.Description ?? "", StringComparison.Ordinal))
                {
                    column.Description = defPayload.Note;
                    (steward.DescriptionBy, steward.DescriptionByName, steward.DescriptionAt) = ("person", userName.Value, now);
                    steward.SuggestedDescription = null;
                    changed = true;
                }
                if (defPayload.Values != null && column.Values != null)
                {
                    // a person confirming or correcting a value's meaning certifies it (the AI never overwrites it)
                    foreach (var vm in defPayload.Values)
                    {
                        var entry = column.Values.FirstOrDefault(v => v.Value == vm.Value);
                        if (entry == null) continue;
                        var meaning = string.IsNullOrWhiteSpace(vm.Meaning) ? null : vm.Meaning.Trim();
                        if (entry.MeaningBy == "person" && string.Equals(entry.Meaning, meaning, StringComparison.Ordinal)) continue;
                        (entry.Meaning, entry.MeaningBy, entry.MeaningByName, entry.MeaningAt) = (meaning, "person", userName.Value, now);
                        changed = true;
                    }
                }
                if (defPayload.Facts != null)
                {
                    // a person confirming or editing the label and rule certifies them
                    var label = string.IsNullOrWhiteSpace(defPayload.Facts.Label) ? null : defPayload.Facts.Label.Trim();
                    var rule = string.IsNullOrWhiteSpace(defPayload.Facts.Rule) ? null : defPayload.Facts.Rule.Trim();
                    var f0 = column.Facts;
                    if (f0 == null || f0.By != "person" || f0.Label != label || f0.Rule != rule)
                    {
                        column.Facts = new ColumnFacts { Label = label, Rule = rule, By = "person", ByName = userName.Value, At = now };
                        changed = true;
                    }
                }
                if (defPayload.Tags != null && !(column.Tags ?? new()).SequenceEqual(defPayload.Tags))
                {
                    column.Tags = defPayload.Tags;
                    changed = true;
                }
                if (defPayload.Classification != null)
                {
                    var next = defPayload.Classification.ToDataClassification();
                    var cur = column.Classification;
                    var sameClass = string.Equals(next?.AttributeKey ?? "", cur?.AttributeKey ?? "", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(next?.CategoryKey ?? "", cur?.CategoryKey ?? "", StringComparison.OrdinalIgnoreCase);
                    // same class: only a sent sensitivity or unit that differs is a change (the rest of the AI's evidence stays)
                    var sens = defPayload.Classification.Sensitivity;
                    var unit = defPayload.Classification.Unit;
                    var sensChanged = sameClass && cur != null && !string.IsNullOrWhiteSpace(sens) && !string.Equals(sens, cur.Sensitivity ?? ClassificationTaxonomy.DefaultSensitivity(cur), StringComparison.OrdinalIgnoreCase);
                    var unitChanged = sameClass && cur != null && unit != null && !string.Equals(unit.Trim(), cur.Unit ?? "", StringComparison.Ordinal);
                    if (sensChanged || unitChanged)
                    {
                        if (sensChanged) cur!.Sensitivity = ClassificationTaxonomy.SensitivityRank(sens) >= ClassificationTaxonomy.SensitivityRank(ClassificationTaxonomy.DefaultSensitivity(cur)) ? sens!.ToLowerInvariant() : ClassificationTaxonomy.DefaultSensitivity(cur);
                        if (unitChanged) cur!.Unit = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim();
                        cur!.Method = "person"; cur.Confidence = 1;
                        (steward.ClassificationBy, steward.ClassificationByName, steward.ClassificationAt) = ("person", userName.Value, now);
                        changed = true;
                    }
                    else if (!sameClass)
                    {
                        if (next != null && cur != null && next.Unit == null && ClassificationTaxonomy.KindFor(next) == "measure") next.Unit = cur.Unit;
                        column.Classification = next;
                        (steward.ClassificationBy, steward.ClassificationByName, steward.ClassificationAt) = ("person", userName.Value, now);
                        steward.SuggestedClassification = null;
                        changed = true;
                    }
                }
                if (changed)
                {
                    column.LastUpdatedAt = now;
                    var (colCollection, colKey) = ParseVertexId(columnId);
                    await _arangoService.UpdateVertexAsync(colCollection, colKey, column);
                }

                // rules are reconciled in place: unchanged rules keep their id (and so their run history) and their on/off state
                if (defPayload.Rules != null)
                    await ReconcileColumnRulesAsync(columnId, column.Name, defPayload.Rules);
            }
        }

        _logger.LogInformation("Successfully updated details for table: {TableId}", LogSafe.Clean(tableId));
        var repositoryService = _serviceProvider.GetRequiredService<RepositoryService>();
        return await repositoryService.GetRepositoryDetailsAsync(tableId);
    }

    /// <summary>
    /// A person confirms the classifications of these columns as they are: each becomes theirs (certain, and kept
    /// on re-sync). Columns of other tables are ignored. Returns how many were confirmed.
    /// </summary>
    public async Task<int> ConfirmClassificationsAsync(string tableId, IEnumerable<string> columnKeys)
    {
        var me = _serviceProvider.GetService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
        var name = me == null ? null : await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(_context.Users.Where(u => u.Id == me.UserId).Select(u => u.Name));
        var table = await _arangoService.GetTableWithColumnsByIdAsync(tableId);
        if (table?.Columns == null) return 0;
        var wanted = new HashSet<string>(columnKeys ?? Enumerable.Empty<string>());
        var now = DateTime.UtcNow;
        var count = 0;
        foreach (var column in table.Columns.Where(c => wanted.Contains(c.Key) && c.Classification != null))
        {
            column.Classification.Method = "person";
            column.Classification.Confidence = 1;
            column.Classification.Sensitivity ??= ClassificationTaxonomy.DefaultSensitivity(column.Classification);
            var steward = column.Stewardship ??= new ColumnStewardship();
            (steward.ClassificationBy, steward.ClassificationByName, steward.ClassificationAt) = ("person", name, now);
            steward.SuggestedClassification = null;
            column.LastUpdatedAt = now;
            await _arangoService.UpdateVertexAsync("Column", column.Key, column);
            count++;
        }
        return count;
    }

    /// <summary>
    /// Makes a column's rules match the payload without recreating the ones that did not change. Rules are paired by
    /// rule type in order; a pair with different conditions is updated in place, extra payload rules are created and
    /// rules missing from the payload are removed.
    /// </summary>
    private async Task ReconcileColumnRulesAsync(string columnId, string columnName, List<RuleUpdatePayload> wanted)
    {
        var existing = (await _arangoService.GetRulesForColumnAsync(columnId)).ToList();
        var pool = existing.GroupBy(r => r.RuleDefinitionId ?? "", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => new Queue<DQRuleVertex>(g), StringComparer.OrdinalIgnoreCase);
        var kept = new HashSet<string>();
        foreach (var rulePayload in wanted)
        {
            var parameters = rulePayload.Conditions?.ToDictionary(c => c.Id, c => c.Value);
            var json = JsonSerializer.Serialize(parameters);
            if (pool.TryGetValue(rulePayload.Id ?? "", out var q) && q.Count > 0)
            {
                var rule = q.Dequeue();
                kept.Add(rule.Id);
                var sev = string.IsNullOrWhiteSpace(rulePayload.Severity) ? rule.Severity : rulePayload.Severity.ToLowerInvariant();
                if (!SameConditions(rule.ConfiguredConditionsJson, json) || sev != rule.Severity)
                {
                    rule.ConfiguredConditionsJson = json;
                    rule.Severity = sev;
                    await _arangoService.UpdateVertexAsync("DQRule", rule.Key, rule);
                }
                continue;
            }
            var newRule = new DQRuleVertex
            {
                RuleDefinitionId = rulePayload.Id,
                TargetType = "Column",
                TargetName = columnName,
                ConfiguredConditionsJson = json,
                IsEnabled = true
            };
            var newRuleId = await _arangoService.CreateVertexAsync("DQRule", newRule);
            await _arangoService.CreateEdgeAsync("MetadataGraph", "APPLIES_TO", new AppliesToEdge { From = newRuleId, To = columnId });
        }
        foreach (var rule in existing.Where(r => !kept.Contains(r.Id)))
            await _arangoService.DeleteRuleAsync(rule.Id);
    }

    /// <summary>Same conditions regardless of key order or number formatting ("5" and 5 are the same threshold).</summary>
    private static bool SameConditions(string? a, string? b)
    {
        static Dictionary<string, string> Norm(string? j)
        {
            if (string.IsNullOrWhiteSpace(j) || j == "null") return new();
            try
            {
                using var d = JsonDocument.Parse(j);
                return d.RootElement.ValueKind != JsonValueKind.Object ? new()
                    : d.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.GetRawText(), StringComparer.OrdinalIgnoreCase);
            }
            catch { return new() { ["raw"] = j }; }
        }
        var x = Norm(a); var y = Norm(b);
        return x.Count == y.Count && x.All(kv => y.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }

    private static (string Collection, string Key) ParseVertexId(string vertexId)
    {
        var parts = vertexId.Split('/');
        if (parts.Length != 2 || string.IsNullOrEmpty(parts[0]) || string.IsNullOrEmpty(parts[1]))
            throw new FormatException($"Invalid vertex ID format: '{vertexId}'. Expected 'Collection/Key'.");
        return (parts[0], parts[1]);
    }

    /// <summary>
    /// Prefer snapshots that share <see cref="QualityProfileRunVertex.ExecutionBatchId"/> with the run; otherwise match by time window.
    /// </summary>
    private static ColumnProfileSnapshotVertex? ResolveSnapshotForProfileRun(
        IEnumerable<ColumnProfileSnapshotVertex> allSnapshots,
        QualityProfileRunVertex profileRun)
    {
        var list = allSnapshots as IList<ColumnProfileSnapshotVertex> ?? allSnapshots.ToList();
        if (list.Count == 0) return null;

        if (!string.IsNullOrEmpty(profileRun.ExecutionBatchId))
        {
            var byBatch = list
                .Where(s => !string.IsNullOrEmpty(s.ExecutionBatchId) && s.ExecutionBatchId == profileRun.ExecutionBatchId)
                .OrderByDescending(s => s.ProfiledAt)
                .FirstOrDefault();
            if (byBatch != null) return byBatch;
        }

        return list
            .Where(s => Math.Abs((s.ProfiledAt - profileRun.CreatedAt).TotalSeconds) < 600)
            .OrderByDescending(s => s.ProfiledAt)
            .FirstOrDefault();
    }

    public async Task<IEnumerable<QualityRule>> GetAvailableQualityRulesAsync(string columnId)
    {
        var column = await _arangoService.GetVertexByIdAsync<ColumnVertex>(columnId);
        if (column == null)
        {
            _logger.LogWarning("Could not find column with ID {ColumnId} to get available rules.", LogSafe.Clean(columnId));
            return null;
        }

        var unifiedTable = new UnifiedTable();
        unifiedTable.Columns.Add(new UnifiedColumn
        {
            Name = column.Name,
            DataType = column.DataType,
            Description = column.Description
        });

        var suggestions = await _ruleSuggesterAgent.SuggestRulesAsync(unifiedTable);
        var ruleDefinitions = _ruleSuggesterAgent._ruleDefinitions;

        return suggestions
            .Select(rule => RuleMapper.MapSuggestedRuleToQualityRule(rule, ruleDefinitions))
            .ToList();
    }

    public async Task<string> CreateQualityProfileAsync(string tableId, QualityProfileCreatePayload payload)
    {
        _logger.LogInformation("Creating new quality profile '{ProfileName}' for table {TableId}", LogSafe.Clean(payload.Name), LogSafe.Clean(tableId));

        var me = _serviceProvider.GetService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
        var profileRunVertex = new QualityProfileRunVertex
        {
            Name = payload.Name,
            Note = payload.Note,
            TargetTableId = tableId,
            // every schedule as a list (a single schedule is a one-item list); the single one mirrors the first
            Schedules = ValuePulse.Backend.API.Service.ScheduleRules.ReadList(payload.Schedule, payload.Schedules),
            Schedule = ValuePulse.Backend.API.Service.ScheduleRules.Primary(ValuePulse.Backend.API.Service.ScheduleRules.ReadList(payload.Schedule, payload.Schedules))!,
            CreatedAt = DateTime.UtcNow,
            Status = "Active",
            Purpose = payload.Purpose,
            Audience = payload.Audience,
            ReportColumns = payload.ReportColumns,
            Retention = payload.Retention,
            // whoever sets up the checks looks after the issues they raise (reassignable per issue)
            OwnerId = me?.UserId,
            OwnerName = me == null ? null : await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(_context.Users.Where(u => u.Id == me.UserId).Select(u => u.Name)),
        };
        var profileRunId = await _arangoService.CreateVertexAsync("QualityProfileRun", profileRunVertex);

        foreach (var check in payload.Checks)
        {
            var columnId = "Column/" + check.Id;
            var column = await _arangoService.GetVertexByIdAsync<ColumnVertex>(columnId);
            if (column == null)
            {
                _logger.LogWarning("Skipping rule application for non-existent column ID: {ColumnId}", LogSafe.Clean(columnId));
                continue;
            }

            foreach (var ruleApp in check.Rules)
            {
                var parameters = ruleApp.Conditions?.ToDictionary(c => c.Id, c => c.Value);
                var parametersJson = JsonSerializer.Serialize(parameters);

                var newRule = new DQRuleVertex
                {
                    RuleDefinitionId = ruleApp.Id,
                    TargetType = "Column",
                    TargetName = column.Name,
                    Description = $"User-defined rule '{ruleApp.Id}' from profile '{payload.Name}'.",
                    ConfiguredConditionsJson = parametersJson,
                    IsEnabled = true,
                    Severity = string.Equals(ruleApp.Severity, "blocking", StringComparison.OrdinalIgnoreCase) ? "blocking" : "warning"
                };

                var newRuleId = await _arangoService.CreateVertexAsync("DQRule", newRule);

                await _arangoService.CreateEdgeAsync("MetadataGraph", "APPLIES_TO", new AppliesToEdge { From = newRuleId, To = columnId });
                await _arangoService.CreateEdgeAsync("MetadataGraph", "PART_OF_PROFILE", new BaseEdge { From = profileRunId, To = newRuleId });
                _logger.LogInformation("Successfully created rule {RuleId} for column {ColumnId} as part of profile {ProfileId}", newRuleId, LogSafe.Clean(columnId), profileRunId);
            }
        }

        return profileRunId;
    }

    /// <summary>The table's current profile (newest active) with its checks exactly as saved, or null when it has none.</summary>
    public async Task<object?> GetEditableChecksAsync(string tableId)
    {
        var profile = (await _arangoService.GetActiveQualityProfilesAsync())
            .Where(p => p.TargetTableId == tableId).OrderByDescending(p => p.CreatedAt).FirstOrDefault();
        if (profile == null) return null;
        var checks = new List<object>();
        foreach (var col in await _arangoService.GetColumnsForProfileAsync(profile.Id))
            foreach (var r in await _arangoService.GetRulesForColumnForProfileAsync(col.Id, profile.Id))
            {
                Dictionary<string, JsonElement> cond;
                try { cond = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(r.ConfiguredConditionsJson ?? "{}") ?? new(); } catch { cond = new(); }
                checks.Add(new { ruleId = r.Key, column = col.Name, columnId = col.Key ?? col.Id?.Split('/').Last(), type = r.RuleDefinitionId, conditions = cond, severity = r.Severity == "blocking" ? "blocking" : "warning", enabled = r.IsEnabled });
            }
        var schedules = ValuePulse.Backend.API.Service.ScheduleRules.ReadList(profile.Schedule, profile.Schedules);
        return new { profileId = profile.Key, name = profile.Name, schedule = ValuePulse.Backend.API.Service.ScheduleRules.Primary(schedules), schedules, purpose = profile.Purpose, audience = profile.Audience,
            reportColumns = profile.ReportColumns?.Select(c => new { c.Name, c.Skip, c.Distribution, c.Shape }), retention = profile.Retention ?? new ReportRetention(), checks };
    }

    /// <summary>
    /// Edits a profile in place: name and schedule; checks with a ruleId are updated (conditions, severity), new ones are
    /// created and linked, and the profile's checks missing from the payload are removed. Rule ids (and run history) stay.
    /// </summary>
    /// <summary>Pause / Resume / Delete: replaces only the report's schedules (an empty list: manual runs only).</summary>
    public async Task<bool> UpdateQualityProfileSchedulesAsync(string tableId, string profileKey, List<Schedule> schedules)
    {
        var profileId = profileKey.Contains('/') ? profileKey : "QualityProfileRun/" + profileKey;
        var profile = await _arangoService.GetVertexByIdAsync<QualityProfileRunVertex>(profileId);
        if (profile == null || profile.TargetTableId != tableId) return false;
        // the hourly poller skips paused schedules; a paused one keeps its cron and zone
        profile.Schedules = ValuePulse.Backend.API.Service.ScheduleRules.ReadList(null, schedules);
        profile.Schedule = ValuePulse.Backend.API.Service.ScheduleRules.Primary(profile.Schedules)!;
        await _arangoService.UpdateVertexAsync("QualityProfileRun", profile.Key, profile);
        return true;
    }

    public async Task<bool> UpdateQualityProfileAsync(string tableId, string profileKey, QualityProfileCreatePayload payload)
    {
        var profileId = profileKey.Contains('/') ? profileKey : "QualityProfileRun/" + profileKey;
        var profile = await _arangoService.GetVertexByIdAsync<QualityProfileRunVertex>(profileId);
        if (profile == null || profile.TargetTableId != tableId) return false;
        profile.Name = string.IsNullOrWhiteSpace(payload.Name) ? profile.Name : payload.Name.Trim();
        if (payload.Schedules != null || payload.Schedule != null)
        {
            profile.Schedules = ValuePulse.Backend.API.Service.ScheduleRules.ReadList(payload.Schedule, payload.Schedules);
            profile.Schedule = ValuePulse.Backend.API.Service.ScheduleRules.Primary(profile.Schedules)!;
        }
        profile.Purpose = payload.Purpose ?? profile.Purpose;
        profile.Audience = payload.Audience ?? profile.Audience;
        profile.Retention = payload.Retention ?? profile.Retention;
        if (payload.ReportColumns != null)
        {
            // keep the histogram edges already set (they keep reports comparable)
            var old = (profile.ReportColumns ?? new()).ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var c in payload.ReportColumns)
                if (c.HistogramEdges == null && old.TryGetValue(c.Name, out var o)) c.HistogramEdges = o.HistogramEdges;
            profile.ReportColumns = payload.ReportColumns;
        }
        if (profile.OwnerId == null)
        {
            // profiles from before owners: the person editing takes it on
            var me = _serviceProvider.GetService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
            profile.OwnerId = me?.UserId;
            profile.OwnerName = me == null ? null : await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(_context.Users.Where(u => u.Id == me.UserId).Select(u => u.Name));
        }
        await _arangoService.UpdateVertexAsync("QualityProfileRun", profile.Key, profile);

        var existing = new Dictionary<string, DQRuleVertex>();
        foreach (var col in await _arangoService.GetColumnsForProfileAsync(profileId))
            foreach (var r in await _arangoService.GetRulesForColumnForProfileAsync(col.Id, profileId))
                existing[r.Key] = r;

        var kept = new HashSet<string>();
        foreach (var check in payload.Checks)
        {
            var columnId = "Column/" + check.Id;
            var column = await _arangoService.GetVertexByIdAsync<ColumnVertex>(columnId);
            if (column == null) continue;
            foreach (var ruleApp in check.Rules)
            {
                var json = JsonSerializer.Serialize(ruleApp.Conditions?.ToDictionary(c => c.Id, c => c.Value));
                var sev = string.Equals(ruleApp.Severity, "blocking", StringComparison.OrdinalIgnoreCase) ? "blocking" : "warning";
                if (!string.IsNullOrEmpty(ruleApp.RuleId) && existing.TryGetValue(ruleApp.RuleId, out var rule))
                {
                    kept.Add(rule.Key);
                    if (!SameConditions(rule.ConfiguredConditionsJson, json) || rule.Severity != sev || rule.RuleDefinitionId != ruleApp.Id)
                    {
                        rule.RuleDefinitionId = ruleApp.Id;
                        rule.ConfiguredConditionsJson = json;
                        rule.Severity = sev;
                        await _arangoService.UpdateVertexAsync("DQRule", rule.Key, rule);
                    }
                    continue;
                }
                var newRule = new DQRuleVertex
                {
                    RuleDefinitionId = ruleApp.Id,
                    TargetType = "Column",
                    TargetName = column.Name,
                    Description = $"Check '{ruleApp.Id}' of profile '{profile.Name}'.",
                    ConfiguredConditionsJson = json,
                    IsEnabled = true,
                    Severity = sev,
                };
                var newRuleId = await _arangoService.CreateVertexAsync("DQRule", newRule);
                await _arangoService.CreateEdgeAsync("MetadataGraph", "APPLIES_TO", new AppliesToEdge { From = newRuleId, To = columnId });
                await _arangoService.CreateEdgeAsync("MetadataGraph", "PART_OF_PROFILE", new BaseEdge { From = profileId, To = newRuleId });
            }
        }
        foreach (var r in existing.Values.Where(r => !kept.Contains(r.Key)))
            await _arangoService.DeleteRuleAsync(r.Id);
        return true;
    }

    /// <summary>Adds one check to the table's current profile (the agent's "make this a check"); returns false when there is no profile.</summary>
    public async Task<bool> AdoptCheckAsync(string tableId, SuggestedCheck check)
    {
        var profile = (await _arangoService.GetActiveQualityProfilesAsync())
            .Where(p => p.TargetTableId == tableId).OrderByDescending(p => p.CreatedAt).FirstOrDefault();
        if (profile == null) return false;
        var json = JsonSerializer.Serialize(check.Conditions);
        var columnId = "Column/" + check.ColumnId;
        var column = await _arangoService.GetVertexByIdAsync<ColumnVertex>(columnId);
        if (column == null) return false;
        // the same kind of check on the column is updated rather than duplicated
        var existing = (await _arangoService.GetRulesForColumnForProfileAsync(columnId, profile.Id))
            .FirstOrDefault(r => r.RuleDefinitionId == check.Type && (check.Type != "conformity" || (r.ConfiguredConditionsJson ?? "").Contains("allowedValues") == check.Conditions.ContainsKey("allowedValues")));
        if (existing != null)
        {
            existing.ConfiguredConditionsJson = json;
            await _arangoService.UpdateVertexAsync("DQRule", existing.Key, existing);
            return true;
        }
        var rule = new DQRuleVertex { RuleDefinitionId = check.Type, TargetType = "Column", TargetName = column.Name, Description = check.Reason, ConfiguredConditionsJson = json, IsEnabled = true, Severity = check.Severity };
        var ruleId = await _arangoService.CreateVertexAsync("DQRule", rule);
        await _arangoService.CreateEdgeAsync("MetadataGraph", "APPLIES_TO", new AppliesToEdge { From = ruleId, To = columnId });
        await _arangoService.CreateEdgeAsync("MetadataGraph", "PART_OF_PROFILE", new BaseEdge { From = profile.Id, To = ruleId });
        return true;
    }

    /// <summary>
    /// Which dashboards a table feeds: boards whose data products are this table (or a 360 product built on it), and
    /// in each, the widgets whose definition mentions the column.
    /// </summary>
    public async Task<List<object>> ImpactAsync(string tableKey, string column)
    {
        var me = _serviceProvider.GetService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
        var companyId = me?.CompanyId;
        var assetIds = _context.Products.Where(p => p.RepositoryId == tableKey && (companyId == null || p.CompanyId == companyId)).Select(p => p.Id).ToList();
        if (assetIds.Count == 0) return new();
        var productIds = new HashSet<long>(assetIds);
        foreach (var p in _context.Products.Where(p => p.Kit == "360" && (companyId == null || p.CompanyId == companyId)).Select(p => new { p.Id, p.Assets }).ToList())
            if (p.Assets != null && p.Assets.Any(assetIds.Contains)) productIds.Add(p.Id);
        var productNames = _context.Products.Where(p => productIds.Contains(p.Id)).ToDictionary(p => p.Id, p => p.Name);

        static long SourceId(ValuePulse.Backend.Models.API.BI.SourceRecord? s)
        {
            if (s == null || !s.TryGetValue("from", out var f) || !string.Equals(f?.ToString(), "product", StringComparison.OrdinalIgnoreCase)) return 0;
            if (!s.TryGetValue("entity", out var e) || e == null) return 0;
            var text = e is JsonElement je ? (je.ValueKind == JsonValueKind.Object && je.TryGetProperty("id", out var idEl) ? idEl.ToString() : je.ToString()) : e.ToString();
            return long.TryParse(text, out var id) ? id : 0;
        }

        var result = new List<object>();
        var word = new System.Text.RegularExpressions.Regex($@"\b{System.Text.RegularExpressions.Regex.Escape(column)}\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var b in await _arangoService.GetBoardsAsync(companyId))
        {
            var used = (b.Sources ?? new()).Select(SourceId).Where(productIds.Contains).Distinct().ToList();
            if (used.Count == 0) continue;
            var widgets = (b.Widgets ?? new()).Where(w => w != null && word.IsMatch(JsonSerializer.Serialize<object>(w))).Select(w => w.Name ?? w.Type).Where(n => !string.IsNullOrEmpty(n)).Distinct().Take(8).ToList();
            result.Add(new { id = b.Key ?? b.Id, name = b.Name, products = used.Select(id => productNames.GetValueOrDefault(id)).Where(n => n != null).ToList(), widgets });
        }
        // boards that use the column first
        return result.OrderByDescending(r => ((dynamic)r).widgets.Count).Take(12).ToList();
    }

    /// <summary>
    /// Acts on a check's issue: assign it to someone, accept it as expected (with a reason, for N days), or reopen it.
    /// A failing check without an issue yet (e.g. never run since it failed) gets one.
    /// </summary>
    public async Task<(bool ok, string? error)> ActOnIssueAsync(string tableId, string ruleKey, string action, long? ownerId, string? reason, int? days)
    {
        var rule = await _arangoService.GetVertexByIdAsync<DQRuleVertex>("DQRule/" + ruleKey);
        if (rule == null) return (false, "Check not found.");
        var me = _serviceProvider.GetService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
        var myName = me == null ? null : await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(_context.Users.Where(u => u.Id == me.UserId).Select(u => u.Name));
        DQViolationVertex? v = null;
        if (!string.IsNullOrEmpty(rule.OpenViolationKey))
            try { v = await _arangoService.GetVertexByIdAsync<DQViolationVertex>("DQViolation/" + rule.OpenViolationKey); } catch { v = null; }
        if (v == null || v.Status is "Resolved")
        {
            v = new DQViolationVertex { Title = $"{rule.TargetName}: {rule.RuleDefinitionId} check fails", ViolationType = rule.RuleDefinitionId, DetectedAt = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow, Status = "Open", Severity = rule.Severity == "blocking" ? "Critical" : "Warning", TableId = tableId, Column = rule.TargetName, RuleKey = rule.Key };
            var id = await _arangoService.CreateVertexAsync("DQViolation", v);
            v.Key = id.Split('/').Last(); v.Id = id;
            rule.OpenViolationKey = v.Key;
            await _arangoService.UpdateVertexAsync("DQRule", rule.Key, rule);
        }
        v.TableId ??= tableId; v.Column ??= rule.TargetName; v.RuleKey ??= rule.Key;
        switch ((action ?? "").ToLowerInvariant())
        {
            case "assign":
                if (ownerId == null) return (false, "Choose who should look after it.");
                var owner = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(_context.Users.Where(u => u.Id == ownerId && (me == null || u.CompanyId == me.CompanyId)).Select(u => u.Name));
                if (owner == null) return (false, "That person is not in your company.");
                (v.OwnerId, v.OwnerName) = (ownerId, owner);
                break;
            case "accept":
                if (string.IsNullOrWhiteSpace(reason)) return (false, "Say why this is expected.");
                v.Status = "Accepted";
                v.AcceptReason = reason.Trim().Length > 300 ? reason.Trim()[..300] : reason.Trim();
                v.AcceptedUntil = DateTime.UtcNow.AddDays(Math.Clamp(days ?? 30, 1, 365));
                v.AcceptedBy = myName;
                break;
            case "reopen":
                v.Status = "Open";
                (v.AcceptedUntil, v.AcceptReason, v.AcceptedBy) = (null, null, null);
                break;
            default:
                return (false, "Unknown action.");
        }
        await _arangoService.UpdateVertexAsync("DQViolation", v.Key, v);
        return (true, null);
    }

    /// <summary>The people of the current company (to assign an issue to).</summary>
    public async Task<List<object>> PeopleAsync()
    {
        var me = _serviceProvider.GetService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
        if (me == null) return new();
        return (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            _context.Users.Where(u => u.CompanyId == me.CompanyId && u.Kind != "service").OrderBy(u => u.Name).Select(u => new { id = u.Id, name = u.Name, email = u.Email }).Take(200)))
            .Cast<object>().ToList();
    }

    /// <summary>The open quality issues assigned to the current user, newest first (their Inbox).</summary>
    public async Task<List<object>> MyIssuesAsync()
    {
        var me = _serviceProvider.GetService<ValuePulse.Backend.API.Services.Auth.ICurrentUserContext>();
        if (me == null) return new();
        var list = await _arangoService.GetOpenViolationsForOwnerAsync(me.UserId);
        var result = new List<object>();
        foreach (var v in list.OrderByDescending(v => v.LastSeenAt ?? v.DetectedAt).Take(50))
        {
            var table = string.IsNullOrEmpty(v.TableId) ? null : await _arangoService.GetTableByIdAsync(v.TableId);
            result.Add(new { key = v.Key, title = v.Title, severity = v.Severity, since = v.DetectedAt, lastSeen = v.LastSeenAt, column = v.Column, tableId = v.TableId?.Split('/').Last(), table = table?.Name, tablePath = table?.FullName });
        }
        // freshness and volume monitor incidents of the tables I watch: the open ones, and those closed in the last 7 days
        var since7 = DateTime.UtcNow.AddDays(-7);
        var incidents = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            from i in _context.DataMonitorIncidents join m in _context.DataMonitors on i.MonitorId equals m.Id
            where m.CompanyId == me.CompanyId && m.OwnerId == me.UserId && (i.Status == "Open" || i.ClosedAt >= since7)
            orderby i.OpenedAt descending select i);
        foreach (var i in incidents.Take(30))
        {
            var table = await _arangoService.GetTableByIdAsync("Table/" + i.TableKey);
            result.Add(new
            {
                key = "monitor-" + i.Id, title = (i.Kind == "freshness" ? "Data may be out of date" : "Row count out of range") + (string.IsNullOrEmpty(i.Detail) ? "" : ": " + i.Detail),
                severity = "Warning", since = i.OpenedAt, lastSeen = i.LastSeenAt, column = (string?)null, tableId = i.TableKey, table = table?.Name, tablePath = table?.FullName,
                kind = "monitor", status = i.Status, closedAt = i.ClosedAt, snoozedUntil = i.SnoozedUntil, breaches = i.Breaches,
            });
        }
        return result;
    }

    /// <summary>The table's report definition and its reports (newest first), with the next scheduled run.</summary>
    public async Task<object> ReportsAsync(string tableId, int limit = 60)
    {
        var def = (await _arangoService.GetActiveQualityProfilesAsync())
            .Where(p => p.TargetTableId == tableId).OrderByDescending(p => p.CreatedAt).FirstOrDefault();
        if (def == null) return new { definition = (object?)null, reports = new List<object>() };
        var reports = await _arangoService.GetQualityReportsAsync(def.Key, limit);
        return new
        {
            definition = new
            {
                key = def.Key, name = def.Name, purpose = def.Purpose, audience = def.Audience,
                schedule = ValuePulse.Backend.API.Service.ScheduleRules.Primary(ValuePulse.Backend.API.Service.ScheduleRules.ReadList(def.Schedule, def.Schedules)), schedules = ValuePulse.Backend.API.Service.ScheduleRules.ReadList(def.Schedule, def.Schedules),
                retention = def.Retention ?? new ReportRetention(), owner = def.OwnerName,
                nextRun = NextRun(def), lastScheduledRunAt = def.LastScheduledRunAt,
            },
            reports = reports.Select(r => new
            {
                key = r.Key, createdAt = r.CreatedAt, status = r.Status, error = r.Error,
                verdict = r.BottomLine.Verdict, text = r.BottomLine.Text,
                rows = r.Volume.Rows, previousRows = r.Volume.PreviousRows,
                checks = new { r.Checks.Passed, r.Checks.Failed, r.Checks.BlockingFailed, r.Checks.Accepted },
                drift = r.Drift.Count(d => d.Level is "drifted" or "shifting"),
            }).ToList(),
        };
    }

    /// <summary>
    /// The table across its reports, oldest first: rows, checks, freshness and drift per report, and per column the
    /// value shares (categories), percentiles (numbers) and blanks — the trend view. From stored reports only.
    /// </summary>
    public async Task<object> TrendAsync(string tableId, int days = 400)
    {
        var def = (await _arangoService.GetActiveQualityProfilesAsync())
            .Where(p => p.TargetTableId == tableId).OrderByDescending(p => p.CreatedAt).FirstOrDefault();
        if (def == null) return new { points = new List<object>() };
        var reports = (await _arangoService.GetQualityReportsAsync(def.Key, 400, DateTime.UtcNow.AddDays(-days)))
            .Where(r => r.Status == "completed").OrderBy(r => r.CreatedAt).ToList();
        var points = reports.Select(r => new
        {
            key = r.Key, at = r.CreatedAt, verdict = r.BottomLine.Verdict, rows = r.Volume.Rows,
            passed = r.Checks.Passed, failed = r.Checks.Failed, blocking = r.Checks.BlockingFailed, accepted = r.Checks.Accepted,
            freshnessHours = r.Freshness?.AgeHours,
            drift = r.Drift.Where(d => d.Level is "drifted" or "shifting").Select(d => new { d.Kind, d.Column, d.Level, d.Text }).ToList(),
        }).ToList();
        var names = reports.SelectMany(r => r.Columns).Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ReportColumn? Col(QualityReportVertex r, string n) => r.Columns.FirstOrDefault(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase));
        var categories = names
            .Where(n => reports.Any(r => Col(r, n)?.Values is { Count: > 0 } && Col(r, n)!.Kind != "datetime"))
            .Select(n =>
            {
                // the values that matter across the whole period (top 6 by average share), the rest as "(other)"
                var top = reports.SelectMany(r => Col(r, n)?.Values ?? new()).Where(v => v.Value != "(other)")
                    .GroupBy(v => v.Value).OrderByDescending(g => g.Sum(x => x.Pct)).Take(6).Select(g => g.Key).ToList();
                return new
                {
                    name = n,
                    values = top,
                    series = reports.Select(r =>
                    {
                        var vs = Col(r, n)?.Values ?? new();
                        var shares = top.Select(t => Math.Round(vs.FirstOrDefault(v => v.Value == t)?.Pct ?? 0, 2)).ToList();
                        return new { at = r.CreatedAt, shares, other = Math.Round(Math.Max(0, 100 - shares.Sum()), 2) };
                    }).ToList(),
                };
            }).ToList();
        var numbers = names
            .Where(n => reports.Any(r => Col(r, n)?.Quantiles != null))
            .Select(n => new
            {
                name = n,
                unit = reports.Select(r => Col(r, n)?.Unit).LastOrDefault(u => u != null),
                series = reports.Select(r => new { at = r.CreatedAt, q = Col(r, n)?.Quantiles, mean = Col(r, n)?.Mean }).ToList(),
            }).ToList();
        var blanks = names
            .Where(n => reports.Any(r => (Col(r, n)?.BlankPct ?? 0) > 0))
            .Select(n => new { name = n, series = reports.Select(r => new { at = r.CreatedAt, pct = Col(r, n)?.BlankPct ?? 0 }).ToList() }).ToList();
        return new { points, categories, numbers, blanks };
    }

    /// <summary>One report in full, with the previous report's columns for comparison.</summary>
    public async Task<object?> ReportAsync(string reportKey)
    {
        QualityReportVertex? r;
        try { r = await _arangoService.GetVertexByIdAsync<QualityReportVertex>("QualityReport/" + reportKey); } catch { return null; }
        if (r == null) return null;
        var previous = (await _arangoService.GetQualityReportsAsync(r.DefinitionKey, 60))
            .Where(x => x.CreatedAt < r.CreatedAt && x.Status == "completed").OrderByDescending(x => x.CreatedAt).FirstOrDefault();
        return new { report = r, previous = previous == null ? null : new { key = previous.Key, createdAt = previous.CreatedAt, rows = previous.Volume.Rows, columns = previous.Columns } };
    }

    /// <summary>When the scheduler will next run this definition: the soonest of its active schedules (each in its zone).</summary>
    private static DateTime? NextRun(QualityProfileRunVertex def)
    {
        // paused (or no cron): it runs only when someone starts it
        var from = new DateTimeOffset(DateTime.SpecifyKind(def.LastScheduledRunAt ?? DateTime.UtcNow, DateTimeKind.Utc));
        var next = ValuePulse.Backend.API.Service.ScheduleRules.NextOccurrence(ValuePulse.Backend.API.Service.ScheduleRules.ReadList(def.Schedule, def.Schedules), from);
        // the scheduler polls hourly: a run that is due now happens within the hour
        if (next != null && next < DateTimeOffset.UtcNow) next = DateTimeOffset.UtcNow.AddMinutes(60 - DateTime.UtcNow.Minute);
        return next?.UtcDateTime;
    }

    public async Task<IEnumerable<QualityProfileListItem>> GetQualityProfilesAsync(string entityId)
    {
        _logger.LogInformation("Fetching quality profile list for entity: {EntityId}", LogSafe.Clean(entityId));
        var tableId = "Table/" + entityId;

        var profileRuns = await _arangoService.GetProfileRunsForTableAsync(tableId);

        return profileRuns.Select(run => new QualityProfileListItem
        {
            Id = run.Key,
            Name = run.Name,
            Note = $"Run on {run.CreatedAt:yyyy-MM-dd} with {run.FailedCount} failures.",
            Created = run.CreatedAt
        }).ToList();
    }

    public async Task<QualityProfile?> GetQualityProfileDetailsAsync(string entityId, string qualityId)
    {
        var fullRunId = qualityId.Contains("/") ? qualityId : $"QualityProfileRun/{qualityId}";
        var profileRun = await _arangoService.GetVertexByIdAsync<QualityProfileRunVertex>(fullRunId);

        if (profileRun == null) return null;

        var tableWithColumns = await _arangoService.GetTableWithColumnsByIdAsync(profileRun.TargetTableId);
        if (tableWithColumns?.Table == null) return null;

        var table = tableWithColumns.Table;

        var profile = new QualityProfile
        {
            Id = profileRun.Key,
            Name = profileRun.Name,
            Note = "Automated quality execution run.",
            Created = profileRun.CreatedAt,
            Repository = new RepositoryInfo
            {
                Id = table.Id,
                Name = table.Name,
                Path = table.FullName,
                Note = table.Summary,
            },
            Aggregated = new AggregatedResult
            {
                Passed = profileRun.PassedCount,
                Failed = profileRun.FailedCount,
                Warning = profileRun.WarningCount,
                Suspicious = 0
            }
        };

        var qualityChecks = new List<QualityCheck>();

        var ruleDefinitions = _ruleSuggesterAgent._ruleDefinitions;

        foreach (var column in tableWithColumns.Columns)
        {
            var allSnapshots = await _arangoService.GetSnapshotsForColumnAsync(column.Id);
            var history = allSnapshots.OrderByDescending(s => s.ProfiledAt).Take(10).Reverse().ToList();

            var relevantSnapshot = ResolveSnapshotForProfileRun(allSnapshots, profileRun);

            var rulesFromProfile = await _arangoService.GetRulesForColumnForProfileAsync(column.Id, fullRunId);
            var rulesForColumn = rulesFromProfile.Count > 0
                ? rulesFromProfile
                : await _arangoService.GetRulesForColumnAsync(column.Id);

            var rulesList = new List<QualityRuleCheck>();
            var passCount = 0;

            foreach (var rule in rulesForColumn)
            {
                // Evaluate against the same snapshot shown in findings/charts (single source of truth as QualityJobService).
                // Graph DQExecution links are optional; relying on them caused Skipped + all-zero condition badges when edges/snapshot ids mismatched.
                var status = relevantSnapshot != null
                    ? DataQualityRuleEvaluator.Evaluate(rule, relevantSnapshot, relevantSnapshot.TotalCount).Status
                    : "Skipped";

                if (status == "Success") passCount++;

                var def = ruleDefinitions.FirstOrDefault(rd =>
                    rd.Id.Equals(rule.RuleDefinitionId, StringComparison.OrdinalIgnoreCase));

                rulesList.Add(new QualityRuleCheck
                {
                    Id = rule.RuleDefinitionId ?? rule.Key,
                    Label = def?.Label ?? rule.RuleDefinitionId ?? "Rule",
                    Color = GetStatusColor(status),
                    Note = rule.Description,
                    Conditions = MapConditions(rule.RuleDefinitionId, rule.ConfiguredConditionsJson, status),
                    Chart = BuildEChart(rule.RuleDefinitionId, rule.Key, rule.Id, history, relevantSnapshot)
                });
            }

            var check = new QualityCheck
            {
                Id = column.Id,
                Name = column.Name,
                Note = column.Description,
                Ordinal = column.OrdinalPosition,
                Tags = new List<string> { column.DataType, "attribute" },
                Rules = rulesList,
                Score = rulesForColumn.Any() ? (int)Math.Round((double)passCount / rulesForColumn.Count * 5) : 5,
                Findings = relevantSnapshot == null ? new List<Finding>() : new List<Finding>
                {
                    new() { Label = "Missing", Value = relevantSnapshot.NullCount ?? 0 },
                    new() { Label = "Distinct", Value = relevantSnapshot.DistinctCount ?? 0 },
                    new() { Label = "Min", Value = relevantSnapshot.MinValue ?? "N/A" },
                    new() { Label = "Max", Value = relevantSnapshot.MaxValue ?? "N/A" }
                }
            };
            qualityChecks.Add(check);
        }

        profile.Checks = qualityChecks.OrderBy(c => c.Ordinal).ToList();
        return profile;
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

    private static Definition MapColumnVertexToDefinition(ColumnVertex col) => new()
    {
        Id = col.Key,
        Name = col.Name,
        Note = col.Description ?? col.Comment,
        Type = MapDataTypeToColumnType(col.DataType),
        Ordinal = col.OrdinalPosition,
        Classification = col.Classification.ToClassification(),
        Tags = col.Tags,
        Stewardship = col.Stewardship,
        Values = col.Values,
        Facts = col.Facts
    };

    private static ColumnType MapDataTypeToColumnType(string dataType) => ColumnTypes.FromDataType(dataType);

    private string GetStatusColor(string status) => status switch
    {
        "Success" => "success",
        "Failed" => "danger",
        "Warning" => "warning",
        "Error" => "danger",
        _ => "tertiary"
    };

    private List<RuleConditionCompound> MapConditions(string? ruleDefinitionId, string? configuredJson, string status)
    {
        var result = new List<RuleConditionCompound>();
        var definitions = GetDefinitions();
        var definition = definitions.FirstOrDefault(d => d.Id.Equals(ruleDefinitionId, StringComparison.OrdinalIgnoreCase));

        if (definition == null) return result;

        var config = new Dictionary<string, JsonElement>();
        if (!string.IsNullOrEmpty(configuredJson))
        {
            try
            {
                config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(configuredJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            }
            catch { }
        }

        var p = status == "Success" ? 1 : 0;
        var f = status is "Failed" or "Error" ? 1 : 0;
        var w = status == "Warning" ? 1 : 0;

        foreach (var condDef in definition.Conditions)
        {
            config.TryGetValue(condDef.Id, out var val);

            var optionList = condDef.Options?.Select(o => new Option { Id = o.Id, Label = o.Label }).ToList() ?? new List<Option>();

            switch (condDef.Type.ToLower())
            {
                case "select":
                    result.Add(new RuleConditionSelect
                    {
                        Id = condDef.Id,
                        Label = condDef.Label,
                        Value = val.ValueKind != JsonValueKind.Undefined ? val.ToString() : "disabled",
                        Options = optionList,
                        Passed = p,
                        Failed = f,
                        Warning = w
                    });
                    break;
                case "radio":
                    result.Add(new RuleConditionRadio
                    {
                        Id = condDef.Id,
                        Label = condDef.Label,
                        Value = val.ValueKind != JsonValueKind.Undefined && val.ValueKind != JsonValueKind.Null ? val.ToString() : null,
                        Options = optionList,
                        Passed = p,
                        Failed = f,
                        Warning = w
                    });
                    break;
                case "number":
                    double? numVal = null;
                    if (val.ValueKind == JsonValueKind.Number) numVal = val.GetDouble();
                    else if (val.ValueKind == JsonValueKind.String && double.TryParse(val.GetString(), out var d)) numVal = d;

                    result.Add(new RuleConditionNumber
                    {
                        Id = condDef.Id,
                        Label = condDef.Label,
                        Value = numVal,
                        Passed = p,
                        Failed = f,
                        Warning = w
                    });
                    break;
                case "date":
                    result.Add(new RuleConditionDate
                    {
                        Id = condDef.Id,
                        Label = condDef.Label,
                        Value = val.ValueKind == JsonValueKind.String ? val.GetString() : null,
                        Passed = p,
                        Failed = f,
                        Warning = w
                    });
                    break;
                case "check":
                {
                    var checkCondition = new RuleConditionCheck
                    {
                        Id = condDef.Id,
                        Label = condDef.Label,
                        Value = new List<string>(),
                        Options = optionList,
                        Passed = p,
                        Failed = f,
                        Warning = w
                    };
                    if (val.ValueKind == JsonValueKind.Array)
                        checkCondition.Value = JsonSerializer.Deserialize<List<string>>(val.GetRawText()) ?? new List<string>();
                    else if (val.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(val.GetString()))
                        checkCondition.Value = new List<string> { val.GetString()! };
                    result.Add(checkCondition);
                    break;
                }
                default:
                    result.Add(new RuleConditionText
                    {
                        Id = condDef.Id,
                        Label = condDef.Label,
                        Value = val.ValueKind != JsonValueKind.Undefined ? val.ToString() : "",
                        Passed = p,
                        Failed = f,
                        Warning = w
                    });
                    break;
            }
        }
        return result;
    }

    private ChartComponent? BuildEChart(
        string? ruleType,
        string ruleKey,
        string? ruleVertexId,
        List<ColumnProfileSnapshotVertex> history,
        ColumnProfileSnapshotVertex? current)
    {
        if (history == null || !history.Any()) return null;

        var rt = ruleType?.ToLowerInvariant() ?? "";
        var dates = history.Select(h => h.ProfiledAt.ToString("MM-dd HH:mm")).ToList();
        var seriesData = new List<object>();
        string chartTitle;

        switch (rt)
        {
            case "conformity":
                chartTitle = "Regex failures";
                seriesData.Add(new
                {
                    type = "bar",
                    data = history.Select(h => (double)GetConformityFailureCount(h, ruleKey, ruleVertexId)).ToList(),
                    itemStyle = new { color = "#ff4d4f" },
                    name = "Fails"
                });
                break;

            case "completeness":
                chartTitle = "Completeness %";
                seriesData.Add(new
                {
                    type = "line",
                    data = history.Select(h => Math.Round((1.0 - (h.NullPercentage ?? 0)) * 100, 2)).ToList(),
                    smooth = true,
                    areaStyle = new { opacity = 0.2 },
                    name = "Match %"
                });
                break;

            case "uniqueness":
                chartTitle = "Duplicate row count";
                seriesData.Add(new
                {
                    type = "line",
                    data = history.Select(h =>
                    {
                        var total = h.TotalCount;
                        var distinct = h.DistinctCount ?? total;
                        var dup = total - distinct;
                        return dup < 0 ? 0.0 : (double)dup;
                    }).ToList(),
                    smooth = true,
                    name = "Duplicates"
                });
                break;

            case "timeliness":
                chartTitle = "Data age (days)";
                var ages = history.Select(h =>
                {
                    if (string.IsNullOrEmpty(h.MaxValue) || !DateTime.TryParse(h.MaxValue, null, DateTimeStyles.RoundtripKind, out var maxDt))
                        return (double?)null;
                    var age = (DateTime.UtcNow - maxDt.ToUniversalTime()).TotalDays;
                    return Math.Round(age < 0 ? 0 : age, 2);
                }).ToList();
                if (ages.All(a => a == null))
                {
                    _logger.LogDebug("Timeliness chart skipped: no parseable MaxValue in history for rule key {RuleKey}", ruleKey);
                    return null;
                }
                seriesData.Add(new
                {
                    type = "line",
                    data = ages.Select(a => a ?? 0d).ToList(),
                    smooth = true,
                    name = "Age (days)"
                });
                break;

            case "consistency":
            case "integrity":
            case "validity":
                _logger.LogDebug("No dedicated trend series for rule type {RuleType}", rt);
                return null;

            case "plausibility":
                chartTitle = "Min / max (numeric)";
                var minPl = history.Select(h => TryParseDoubleStat(h.MinValue)).ToList();
                var maxPl = history.Select(h => TryParseDoubleStat(h.MaxValue)).ToList();
                if (minPl.All(x => x == null) && maxPl.All(x => x == null) && history.Any(h => h.AverageValue.HasValue))
                {
                    chartTitle = "Value drift (avg)";
                    seriesData.Add(new { type = "line", data = history.Select(h => h.AverageValue ?? 0d).ToList(), smooth = true, name = "Average" });
                }
                else
                {
                    seriesData.Add(new { type = "line", data = minPl.Select(x => x ?? 0d).ToList(), smooth = true, name = "Min" });
                    seriesData.Add(new { type = "line", data = maxPl.Select(x => x ?? 0d).ToList(), smooth = true, name = "Max" });
                }
                break;

            case "accuracy":
                chartTitle = "Min / max";
                var minAcc = history.Select(h => TryParseDoubleStat(h.MinValue)).ToList();
                var maxAcc = history.Select(h => TryParseDoubleStat(h.MaxValue)).ToList();
                if (minAcc.All(x => x == null) && maxAcc.All(x => x == null))
                {
                    if (history.Any(h => h.AverageValue.HasValue))
                    {
                        chartTitle = "Value drift (avg)";
                        seriesData.Add(new { type = "line", data = history.Select(h => h.AverageValue ?? 0d).ToList(), smooth = true, name = "Average" });
                        break;
                    }
                    chartTitle = "Distinct values";
                    seriesData.Add(new { type = "line", data = history.Select(h => (double)(h.DistinctCount ?? 0)).ToList(), name = "Distinct" });
                    break;
                }
                seriesData.Add(new { type = "line", data = minAcc.Select(x => x ?? 0d).ToList(), smooth = true, name = "Min" });
                seriesData.Add(new { type = "line", data = maxAcc.Select(x => x ?? 0d).ToList(), smooth = true, name = "Max" });
                break;

            default:
                chartTitle = "Distinct values";
                seriesData.Add(new { type = "line", data = history.Select(h => (double)(h.DistinctCount ?? 0)).ToList(), name = "Distinct" });
                break;
        }

        var option = new Dictionary<string, object>
        {
            ["backgroundColor"] = "transparent",
            ["grid"] = new { left = "5%", right = "5%", top = "15%", bottom = "10%" },
            ["tooltip"] = new { trigger = "axis" },
            ["xAxis"] = new { type = "category", data = dates, show = true },
            ["yAxis"] = new { type = "value", show = true },
            ["series"] = seriesData
        };

        return new ChartComponent { Title = chartTitle, Option = option };
    }

    private static long GetConformityFailureCount(ColumnProfileSnapshotVertex h, string ruleKey, string? ruleVertexId)
    {
        if (h.RuleMetrics == null) return 0;
        if (!string.IsNullOrEmpty(ruleKey) && h.RuleMetrics.TryGetValue(ruleKey, out var byKey)) return byKey;
        if (!string.IsNullOrEmpty(ruleVertexId) && h.RuleMetrics.TryGetValue(ruleVertexId, out var byId)) return byId;
        return 0;
    }

    private static double? TryParseDoubleStat(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return double.TryParse(s, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
    }
}
