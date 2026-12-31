using System.Text.RegularExpressions;

namespace ValuePulse.Backend.IntegrationTests.Tests.Hubs;

/// <summary>
/// S12311: running a KPI card must not write the answer (text, warehouse rows, chart data) to the server console.
/// The hub needs a signed-in user, a warehouse and the SQL checker to run end to end, so this guard reads the
/// source of the live ExecuteKpiQuery and fails if it prints anything (a serialised Conversation in particular).
/// The end-to-end console check is done on the app slot and noted in build.json.
/// </summary>
public class AgentHubKpiConsoleTests
{
    private static string AgentHubSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "ValuePulse.Backend", "Hubs", "AgentHub.cs");
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
            candidate = Path.Combine(dir.FullName, "backend", "ValuePulse.Backend", "Hubs", "AgentHub.cs");
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
            dir = dir.Parent;
        }
        throw new FileNotFoundException("AgentHub.cs not found above " + AppContext.BaseDirectory);
    }

    /// <summary>Body of the live (not commented-out) ExecuteKpiQuery.</summary>
    private static string LiveExecuteKpiQueryBody()
    {
        var src = AgentHubSource();
        var start = Regex.Match(src, @"^\s*public async Task<Conversation> ExecuteKpiQuery\(", RegexOptions.Multiline);
        start.Success.Should().BeTrue("the live ExecuteKpiQuery must exist");
        var open = src.IndexOf('{', start.Index);
        var depth = 0;
        for (var i = open; i < src.Length; i++)
        {
            if (src[i] == '{') depth++;
            else if (src[i] == '}' && --depth == 0) return src.Substring(open, i - open + 1);
        }
        throw new InvalidOperationException("ExecuteKpiQuery body not closed");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExecuteKpiQuery_DoesNotWriteAnythingToTheConsole()
    {
        var body = LiveExecuteKpiQueryBody();
        body.Should().NotMatchRegex(@"Console\s*\.\s*(Write|WriteLine|Error)", "the answer holds warehouse data and must not reach process logs");
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExecuteKpiQuery_StillReturnsTheFinalConversationAndFinalisesTheSession()
    {
        var body = LiveExecuteKpiQueryBody();
        body.Should().Contain("return finalResult.Output as Conversation;");
        body.Should().Contain("FinalizeRequestAsync(context, finalResult, request)");
        body.Should().Contain("return CertifiedKpiRefusal(context);");
        body.Should().Contain("return Refusal(notReadOnly);");
    }
}
