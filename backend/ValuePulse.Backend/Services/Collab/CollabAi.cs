using System.Text.Json;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.Collab;

/// <summary>
/// PulseIQ briefs across CollabIQ (inbox catch-up, reply ideas, channel catch-up, meeting prep): one prompt in,
/// JSON out. Uses the "collab-brief" AI component (its model can be changed on the AI Models page).
/// </summary>
public static class CollabAi
{
    public static async Task<JsonElement> JsonAsync(IServiceProvider services, long companyId, long userId, string prompt, int maxTokens, CancellationToken ct)
    {
        var ai = services.GetRequiredService<ValuePulse.Backend.Connectors.AI.OpenAIService>();
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("CollabIQ.Briefs");
        // one more try if the answer isn't valid JSON (cut off, or prose around it)
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var text = await ai.GetChatCompletionAsync(prompt + "\n\nReturn one compact JSON object only (no prose, no code fences). Keep every string short.", new ValuePulse.Backend.Connectors.AI.AiModelRequestContext
            {
                CompanyId = companyId, UserId = userId, ComponentId = "collab-brief", ComponentName = "CollabIQ Briefs", TierKey = "tier3", MaxTokens = maxTokens * (attempt + 1),
            }, ct);
            text = Regex.Replace(text.Trim(), @"^```\w*\s*|\s*```$", "");
            var start = text.IndexOf('{');
            var end = text.LastIndexOf('}');
            if (start >= 0 && end > start)
                try { return JsonSerializer.Deserialize<JsonElement>(Regex.Replace(text[start..(end + 1)], @",\s*([}\]])", "$1")); }
                catch (JsonException ex) { log.LogWarning("Brief JSON invalid ({Message}): {Text}", ex.Message, Clip(text, 400)); }
            else log.LogWarning("Brief without JSON ({Length} chars): {Text}", text.Length, Clip(text, 400));
        }
        throw new CollabException(502, "PulseIQ couldn't write that brief. Try again.");
    }

    public static string Clip(string? s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max] + "…";

    public const string Voice =
        "You are PulseIQ inside CollabIQ (mail, calendar, chat, meetings). Be specific and brief: names, numbers, dates. " +
        "Only state what the material says; never invent people, dates or commitments. Plain business English.";
}
