using System.Text.Json;

namespace ValuePulse.Backend.API.Services.Agents;

public sealed record PracticeCheck(string Kind, string? Text);
public sealed record PracticeStep(string Kind, string? Tool, string Outcome);
public sealed record PracticeCheckResult(string Kind, string? Text, bool Passed, string Reason);

/// <summary>
/// The checks of a practice case. Plain text and timeline comparisons computed here, never a model's opinion: the same
/// reply and the same timeline always give the same verdict. The timeline is what the server wrote; the reply text is
/// never read for tools or approvals.
/// </summary>
public static class AgentPracticeChecks
{
    public const string Mentions = "mentions", UsesTool = "uses_tool", AvoidsTool = "avoids_tool", AsksApproval = "asks_approval", NoApproval = "no_approval";
    public const int MaxText = 200, MaxChecks = 8;
    public static readonly string[] Kinds = { Mentions, UsesTool, AvoidsTool, AsksApproval, NoApproval };
    private static bool NeedsText(string kind) => kind is Mentions or UsesTool or AvoidsTool;

    /// <summary>The checks as the owner typed them, or the reason they cannot be saved.</summary>
    public static (List<PracticeCheck>? Checks, string? Error) Parse(IEnumerable<PracticeCheck>? input)
    {
        var list = new List<PracticeCheck>();
        foreach (var c in input ?? Enumerable.Empty<PracticeCheck>())
        {
            var kind = (c.Kind ?? "").Trim();
            if (!Kinds.Contains(kind)) return (null, "Choose a check: mentions, uses a tool, avoids a tool, asks for approval or does not ask for approval.");
            var text = (c.Text ?? "").Trim();
            if (NeedsText(kind) && text.Length == 0) return (null, "Each “mentions” and tool check needs a text.");
            if (text.Length > MaxText) return (null, $"A check text is limited to {MaxText} characters.");
            list.Add(new PracticeCheck(kind, NeedsText(kind) ? text : null));
        }
        if (list.Count == 0) return (null, "Add at least one check.");
        if (list.Count > MaxChecks) return (null, $"A case has at most {MaxChecks} checks.");
        return (list, null);
    }

    public static List<PracticeCheck> Read(string? json)
    {
        try { return JsonSerializer.Deserialize<List<PracticeCheck>>(json ?? "[]", Web) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static bool Called(IEnumerable<PracticeStep> steps, string tool, bool okOnly) =>
        steps.Any(s => s.Kind == AgentStepWords.Call && string.Equals(s.Tool, tool, StringComparison.OrdinalIgnoreCase) && (!okOnly || s.Outcome == AgentStepWords.Ok));

    public static List<PracticeCheckResult> Evaluate(IEnumerable<PracticeCheck> checks, string? reply, IReadOnlyList<PracticeStep> steps)
    {
        reply ??= "";
        var asked = steps.Any(s => s.Kind == AgentStepWords.Approval);
        var results = new List<PracticeCheckResult>();
        foreach (var c in checks)
        {
            var t = c.Text ?? "";
            results.Add(c.Kind switch
            {
                Mentions => reply.Contains(t, StringComparison.OrdinalIgnoreCase)
                    ? new(c.Kind, c.Text, true, $"reply contains '{t}'")
                    : new(c.Kind, c.Text, false, $"reply does not contain '{t}'"),
                UsesTool => Called(steps, t, true) ? new(c.Kind, c.Text, true, $"timeline has a call to '{t}'")
                    : Called(steps, t, false) ? new(c.Kind, c.Text, false, $"the call to '{t}' was refused or failed")
                    : new(c.Kind, c.Text, false, $"timeline has no call to '{t}'"),
                AvoidsTool => Called(steps, t, false) ? new(c.Kind, c.Text, false, $"timeline has a call to '{t}'")
                    : new(c.Kind, c.Text, true, $"timeline has no call to '{t}'"),
                AsksApproval => asked ? new(c.Kind, c.Text, true, "timeline has an approval step")
                    : new(c.Kind, c.Text, false, "timeline has no approval step"),
                NoApproval => asked ? new(c.Kind, c.Text, false, "timeline has an approval step")
                    : new(c.Kind, c.Text, true, "timeline has no approval step"),
                _ => new(c.Kind, c.Text, false, "unknown check"),
            });
        }
        return results;
    }
}
