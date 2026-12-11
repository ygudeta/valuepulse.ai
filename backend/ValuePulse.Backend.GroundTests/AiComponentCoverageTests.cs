using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Connectors.AI;

namespace GroundTests;

/// <summary>
/// Every generative AI call names a component, and every component is on the AI Models page (so an admin can
/// override its model or tokens). Dead code (never called) is listed here instead.
/// </summary>
public class AiComponentCoverageTests
{
    private static readonly HashSet<string> NotReachable = new()
    {
        "rag-service", "summarizing-agent", "workflow-suggestion-tool", "visualizing-agent", "sql-validation-agent",
        "profiling-agent", "exploration-agent", "sql-generation-agent", "column-description-generator",
    };

    private static string SourceRoot()
    {
        var env = Environment.GetEnvironmentVariable("VP_SRC");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "ValuePulse.Backend", "Services", "AiModels", "AiComponentCatalog.cs"))) return d.FullName;
        return "/Users/yared.gudetavaluepulse.ai/Documents/valuepulse/ValuePulse.Backend-master";
    }

    [Fact]
    public void Every_named_AI_component_is_on_the_AI_Models_page()
    {
        var root = SourceRoot();
        var patterns = new[]
        {
            @"ComponentId\s*=\s*""([a-z0-9-]+)""", @"AiFor\(""([a-z0-9-]+)""", @"Ctx\(context,\s*""([a-z0-9-]+)""",
            @"CompleteForAsync\(""([a-z0-9-]+)""", @"ForComponentAsync\([^;]*?""([a-z0-9-]+)""\)", @"CallLlmAndParse\([^;]*?""([a-z0-9-]+)"",\s*""[^""]+""\)",
        };
        var missing = new SortedSet<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains("/obj/") || file.Contains("/bin/") || file.Contains("Tests") || file.Contains("TestConsole") || file.EndsWith("AiComponentCatalog.cs")) continue;
            if (Path.GetDirectoryName(file) == root) continue; // stray top-level copies are not compiled
            var text = Regex.Replace(File.ReadAllText(file), @"^\s*//.*$", "", RegexOptions.Multiline);
            foreach (var p in patterns)
                foreach (Match m in Regex.Matches(text, p))
                {
                    var id = m.Groups[1].Value;
                    if (!AiComponentCatalog.IsKnownComponentId(id) && !NotReachable.Contains(id)) missing.Add($"{id} ({Path.GetFileName(file)})");
                }
        }
        missing.Should().BeEmpty("every AI call must be overridable on the AI Models page");
    }

    /// <summary>A metadata step run the way a background job runs it logs usage under its component for the company. AICOV_LIVE=1.</summary>
    [Fact]
    public async Task Metadata_call_in_a_job_scope_is_logged_for_the_company()
    {
        if (Environment.GetEnvironmentVariable("AICOV_LIVE") != "1") return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var ai = scope.ServiceProvider.GetRequiredService<OpenAIService>();
        var start = DateTime.UtcNow;
        using (AiCallScope.ForCompany(2))
            await ai.GetChatCompletionAsync("Reply with the single word OK.", new AiModelRequestContext { ComponentId = "kpi-generator", ComponentName = "KPI Generator", TierKey = "tier2" });
        var logged = DashboardLive.Calls.Where(c => c.Item1 >= start).Select(c => c.Item2).ToList();
        logged.Should().ContainSingle(e => e.Context.ComponentId == "kpi-generator" && e.Context.CompanyId == 2 && e.Succeeded && e.Usage.OutputTokens > 0);
        logged.Single().Context.ModelId.Should().Be("claude-haiku-5-5", "tier 2 routes to Haiku");
    }
}
