using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Services;
using ValuePulse.Backend.Services.DataQuality;

namespace ValuePulse.Backend.API.Service.Jobs;

/// <summary>
/// Ensures asset-product repositories have an hourly DQ profile when none exist. Seed-only; does not change RepositoryService.
/// </summary>
[Queue("default")]
public class DQProfileSeedService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly AppDbContext _context;
    private readonly DataQualityService _dataQualityService;
    private readonly ArangoGraphService _arangoService;
    private readonly ILogger<DQProfileSeedService> _logger;
    private readonly DQProfileSeedOptions _opts;

    public DQProfileSeedService(
        AppDbContext context,
        DataQualityService dataQualityService,
        ArangoGraphService arangoService,
        ILogger<DQProfileSeedService> logger,
        IOptions<DQProfileSeedOptions> options)
    {
        _context = context;
        _dataQualityService = dataQualityService;
        _arangoService = arangoService;
        _logger = logger;
        _opts = options.Value;
    }

    [JobDisplayName("DQ profile seed for asset products")]
    public async Task RunSeedAsync()
    {
        var template = DeserializeTemplate();
        if (template.Checks == null || template.Checks.Count == 0)
        {
            _logger.LogError("DQ profile template has no checks; aborting.");
            return;
        }

        var assetProducts = await _context.Products
            .AsNoTracking()
            .Where(p => p.Kit == "asset" && p.RepositoryId != null && p.RepositoryId != "" && p.CompanyId == _opts.DefaultCompanyId)
            .Select(p => p.RepositoryId!)
            .Distinct()
            .ToListAsync();

        var created = 0;
        var skipped = 0;

        foreach (var repositoryKey in assetProducts)
        {
            var tableId = "Table/" + repositoryKey;
            var runs = await _arangoService.GetProfileRunsForTableAsync(tableId);
            if (runs.Any())
            {
                skipped++;
                _logger.LogDebug("Skip {TableId}: already has profile run(s).", tableId);
                continue;
            }

            var columns = await _arangoService.GetColumnsForTable(tableId);
            if (columns == null || columns.Count == 0)
            {
                _logger.LogWarning("Skip {TableId}: no columns in graph.", tableId);
                skipped++;
                continue;
            }

            var ordered = columns
                .OrderBy(c => c.OrdinalPosition ?? int.MaxValue)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var payload = BuildPayloadForTable(template, ordered);
            SanitizePayload(payload, ordered, repositoryKey);

            if (payload.Checks == null || payload.Checks.Count == 0)
            {
                _logger.LogWarning("Skip {TableId}: no checks left after sanitization.", tableId);
                skipped++;
                continue;
            }

            try
            {
                await _dataQualityService.CreateQualityProfileAsync(tableId, payload);
                created++;
                _logger.LogInformation("Created hourly DQ profile for {TableId}.", tableId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create DQ profile for {TableId}.", tableId);
            }
        }

        _logger.LogInformation("DQ profile seed done: created={Created}, skipped={Skipped}, assetRepos={Repos}.", created, skipped, assetProducts.Count);
    }

    private static QualityProfileCreatePayload BuildPayloadForTable(QualityProfileCreatePayload template, List<ColumnVertex> orderedColumns)
    {
        var t = template.Checks!;
        var checks = new List<ProfileCheckPayload>();

        for (var i = 0; i < orderedColumns.Count; i++)
        {
            var col = orderedColumns[i];
            var slot = t[i % t.Count];
            var cloned = CloneCheck(slot, col);
            checks.Add(cloned);
        }

        return new QualityProfileCreatePayload
        {
            Name = template.Name ?? "Hourly Run",
            Note = template.Note ?? "",
            Schedule = CloneSchedule(template.Schedule),
            Schedules = template.Schedules?.Select(x => new Schedule { Id = x.Id, Cron = x.Cron, Timezone = x.Timezone ?? "", Mode = x.Mode ?? "simple", Paused = x.Paused }).ToList(),
            Checks = checks
        };
    }

    private static ProfileCheckPayload CloneCheck(ProfileCheckPayload slot, ColumnVertex column)
    {
        var rules = new List<ProfileRulePayload>();
        foreach (var r in slot.Rules ?? new List<ProfileRulePayload>())
        {
            var nr = CloneRule(r);
            if (string.Equals(nr.Id, "uniqueness", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var c in nr.Conditions ?? new List<ProfileConditionPayload>())
                {
                    if (string.Equals(c.Id, "uniqueFields", StringComparison.OrdinalIgnoreCase))
                        c.Value = column.Name ?? column.Key;
                }
            }

            rules.Add(nr);
        }

        return new ProfileCheckPayload
        {
            Id = column.Key,
            Rules = rules
        };
    }

    private static ProfileRulePayload CloneRule(ProfileRulePayload r)
    {
        var conditions = (r.Conditions ?? new List<ProfileConditionPayload>())
            .Select(c => new ProfileConditionPayload { Id = c.Id, Value = CloneConditionValue(c.Value) })
            .ToList();
        return new ProfileRulePayload { Id = r.Id, Conditions = conditions };
    }

    private static object? CloneConditionValue(object? v)
    {
        if (v == null) return null;
        if (v is JsonElement je)
        {
            return je.ValueKind switch
            {
                JsonValueKind.String => je.GetString(),
                JsonValueKind.Number => je.TryGetInt64(out var l) ? l : je.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => je.ToString()
            };
        }

        return v;
    }

    private static Schedule? CloneSchedule(Schedule? s)
    {
        if (s == null) return new Schedule { Cron = "@hourly", Timezone = "", Mode = "simple" };
        return new Schedule { Cron = s.Cron, Timezone = s.Timezone ?? "", Mode = s.Mode ?? "simple" };
    }

    /// <summary>
    /// Drops rules with missing required data; drops timeliness/plausibility when column type is a poor fit; ensures each check has at least completeness if possible.
    /// </summary>
    private void SanitizePayload(QualityProfileCreatePayload payload, List<ColumnVertex> orderedColumns, string repositoryKey)
    {
        var fallbackCompleteness = new ProfileRulePayload
        {
            Id = "completeness",
            Conditions = new List<ProfileConditionPayload>
            {
                new() { Id = "nullCheck", Value = "enabled" },
                new() { Id = "maxMissing", Value = 0 }
            }
        };

        for (var i = 0; i < payload.Checks.Count; i++)
        {
            var check = payload.Checks[i];
            var col = i < orderedColumns.Count ? orderedColumns[i] : null;
            var dt = col?.DataType ?? "";

            var kept = new List<ProfileRulePayload>();
            foreach (var rule in check.Rules ?? new List<ProfileRulePayload>())
            {
                if (!IsRuleAcceptable(rule, col, dt))
                {
                    _logger.LogDebug("Dropped rule {RuleId} for column {Col} ({Repo}).", rule.Id, col?.Key, repositoryKey);
                    continue;
                }

                kept.Add(rule);
            }

            if (kept.Count == 0)
            {
                kept.Add(CloneRule(fallbackCompleteness));
                _logger.LogInformation("Column {ColKey}: all rules dropped; applied fallback completeness ({Repo}).", check.Id, repositoryKey);
            }

            check.Rules = kept;
        }

        payload.Checks = payload.Checks.Where(c => c.Rules != null && c.Rules.Count > 0).ToList();
    }

    private static bool IsRuleAcceptable(ProfileRulePayload rule, ColumnVertex? col, string dataTypeLower)
    {
        var rid = rule.Id?.ToLowerInvariant() ?? "";
        var conds = rule.Conditions ?? new List<ProfileConditionPayload>();

        bool HasNonEmpty(params string[] condIds)
        {
            foreach (var id in condIds)
            {
                var c = conds.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
                if (c?.Value == null) return false;
                if (c.Value is string st && string.IsNullOrWhiteSpace(st)) return false;
                if (c.Value is JsonElement je && je.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(je.GetString()))
                    return false;
            }

            return true;
        }

        switch (rid)
        {
            case "conformity":
                if (!HasAnyPatternLike(conds))
                    return false;
                break;
            case "completeness":
                if (!HasNonEmpty("nullCheck")) return false;
                break;
            case "uniqueness":
                if (!HasNonEmpty("uniqueFields")) return false;
                break;
            case "timeliness":
                if (!LooksLikeDateColumn(dataTypeLower))
                    return false;
                if (!HasNumericCondition(conds, "maxAgeDays") || !HasNumericCondition(conds, "updateFrequencyHours"))
                    return false;
                break;
            case "plausibility":
                if (!LooksNumericType(dataTypeLower))
                    return false;
                break;
        }

        foreach (var c in conds)
        {
            if (c.Value is string s && string.IsNullOrWhiteSpace(s) && RequiresNonEmptyString(rid, c.Id))
                return false;
        }

        return true;
    }

    private static bool HasAnyPatternLike(List<ProfileConditionPayload> conds)
    {
        foreach (var c in conds)
        {
            var id = c.Id?.ToLowerInvariant() ?? "";
            if (id is not ("pattern" or "regex" or "allowedvalues" or "format")) continue;
            if (c.Value is string s && !string.IsNullOrWhiteSpace(s)) return true;
            if (c.Value is JsonElement je && je.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(je.GetString()))
                return true;
        }

        return false;
    }

    private static bool HasNumericCondition(List<ProfileConditionPayload> conds, string id)
    {
        var c = conds.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        if (c?.Value == null) return false;
        return c.Value switch
        {
            int or long or double or float or decimal => true,
            JsonElement je when je.ValueKind == JsonValueKind.Number => true,
            string s => int.TryParse(s, out _) || double.TryParse(s, out _),
            _ => false
        };
    }

    private static bool RequiresNonEmptyString(string ruleId, string conditionId)
    {
        var cid = conditionId?.ToLowerInvariant() ?? "";
        if (cid is "pattern" or "regex" or "allowedvalues" or "format")
            return true;
        return false;
    }

    private static bool LooksLikeDateColumn(string dt)
    {
        var d = dt.ToLowerInvariant();
        return d.Contains("date") || d.Contains("time") || d.Contains("timestamp");
    }

    private static bool LooksNumericType(string dt)
    {
        var d = dt.ToLowerInvariant();
        return d.Contains("int") || d.Contains("decimal") || d.Contains("float") || d.Contains("double") ||
               d.Contains("numeric") || d.Contains("number") || d.Contains("real") || d.Contains("money") ||
               d.Contains("bigint") || d.Contains("smallint");
    }

    private static QualityProfileCreatePayload DeserializeTemplate()
    {
        return JsonSerializer.Deserialize<QualityProfileCreatePayload>(HourlyTemplateJson, JsonOptions)
               ?? new QualityProfileCreatePayload { Name = "Hourly Run", Checks = new List<ProfileCheckPayload>() };
    }

    private const string HourlyTemplateJson = """
{
    "name": "Hourly Run",
    "note": "",
    "schedule": {
        "cron": "@hourly",
        "timezone": "",
        "mode": "simple"
    },
    "checks": [
        {
            "id": "templateSlot0",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot1",
            "rules": [
                {
                    "id": "timeliness",
                    "conditions": [
                        { "id": "maxAgeDays", "value": 7 },
                        { "id": "updateFrequencyHours", "value": 24 }
                    ]
                },
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot2",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot3",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                },
                {
                    "id": "plausibility",
                    "conditions": [
                        { "id": "minValue", "value": 0 },
                        { "id": "maxValue", "value": 10000000 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot4",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot5",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot6",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot7",
            "rules": [
                {
                    "id": "timeliness",
                    "conditions": [
                        { "id": "maxAgeDays", "value": 365 },
                        { "id": "updateFrequencyHours", "value": 8760 }
                    ]
                },
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot8",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot9",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                },
                {
                    "id": "plausibility",
                    "conditions": [
                        { "id": "minValue", "value": 0 },
                        { "id": "maxValue", "value": 1 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot10",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                },
                {
                    "id": "plausibility",
                    "conditions": [
                        { "id": "minValue", "value": 0 },
                        { "id": "maxValue", "value": 100 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot11",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot12",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                }
            ]
        },
        {
            "id": "templateSlot13",
            "rules": [
                {
                    "id": "completeness",
                    "conditions": [
                        { "id": "nullCheck", "value": "enabled" },
                        { "id": "maxMissing", "value": 0 }
                    ]
                },
                {
                    "id": "uniqueness",
                    "conditions": [
                        { "id": "uniqueFields", "value": "placeholder" }
                    ]
                }
            ]
        }
    ]
}
""";
}
