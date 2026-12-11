using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class ChecksEditLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CE_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var dq = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Services.DataQuality.DataQualityService>();
        var tableId = "Table/***REMOVED***";
        JsonElement Get() => JsonDocument.Parse(JsonSerializer.Serialize(dq.GetEditableChecksAsync(tableId).Result)).RootElement;
        global::QualityProfileCreatePayload Payload(JsonElement s, Func<JsonElement, Dictionary<string, object?>> cond) => new()
        {
            Name = s.GetProperty("name").GetString()!, Note = "",
            Schedule = JsonSerializer.Deserialize<global::Schedule>(s.GetProperty("schedule").GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }),
            Checks = s.GetProperty("checks").EnumerateArray().GroupBy(c => c.GetProperty("columnId").GetString()).Select(g => new global::ProfileCheckPayload
            {
                Id = g.Key!,
                Rules = g.Select(c => new global::ProfileRulePayload { Id = c.GetProperty("type").GetString()!, RuleId = c.GetProperty("ruleId").GetString(), Severity = c.GetProperty("severity").GetString(), Conditions = cond(c).Select(kv => new global::ProfileConditionPayload { Id = kv.Key, Value = kv.Value! }).ToList() }).ToList()
            }).ToList()
        };
        Dictionary<string, object?> Same(JsonElement c) => c.GetProperty("conditions").EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
        var before = Get();
        var pid = before.GetProperty("profileId").GetString()!;
        string Ids(JsonElement s) => string.Join(",", s.GetProperty("checks").EnumerateArray().Select(c => c.GetProperty("ruleId").GetString()).OrderBy(x => x));
        var lines = new List<string> { $"before: {before.GetProperty("checks").GetArrayLength()} checks" };
        // add an upper limit of 40 years to age_years
        var ok = await dq.UpdateQualityProfileAsync(tableId, pid, Payload(before, c =>
        {
            var d = Same(c);
            if (c.GetProperty("column").GetString() == "age_years" && c.GetProperty("type").GetString() == "plausibility") d["maxValue"] = 40;
            return d;
        }));
        var mid = Get();
        var age = mid.GetProperty("checks").EnumerateArray().First(c => c.GetProperty("column").GetString() == "age_years" && c.GetProperty("type").GetString() == "plausibility");
        lines.Add($"update ok={ok}: {mid.GetProperty("checks").GetArrayLength()} checks, same ids={Ids(before) == Ids(mid)}, age_years now {age.GetProperty("conditions").GetRawText()}");
        // put it back
        await dq.UpdateQualityProfileAsync(tableId, pid, Payload(before, Same));
        var after = Get();
        var age2 = after.GetProperty("checks").EnumerateArray().First(c => c.GetProperty("column").GetString() == "age_years" && c.GetProperty("type").GetString() == "plausibility");
        lines.Add($"restored: {after.GetProperty("checks").GetArrayLength()} checks, same ids={Ids(before) == Ids(after)}, age_years {age2.GetProperty("conditions").GetRawText()}");
        // add a new check, then save without it (removal)
        var plus = Payload(before, Same);
        plus.Checks.First().Rules.Add(new global::ProfileRulePayload { Id = "completeness", Severity = "warning", Conditions = new() { new global::ProfileConditionPayload { Id = "nullCheck", Value = "enabled" } } });
        await dq.UpdateQualityProfileAsync(tableId, pid, plus);
        var added = Get();
        lines.Add($"after add: {added.GetProperty("checks").GetArrayLength()} checks");
        await dq.UpdateQualityProfileAsync(tableId, pid, Payload(before, Same));
        var removed = Get();
        lines.Add($"after remove: {removed.GetProperty("checks").GetArrayLength()} checks, original ids={Ids(before) == Ids(removed)}");
        File.WriteAllLines(outPath, lines);
    }
}
