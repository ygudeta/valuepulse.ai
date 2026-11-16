using System.Text;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.AIModels;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// The WorkIQ assistant for writing tasks on the open file (summarize, outline, rewrite, draft, brainstorm). Research on
/// data products goes through PulseIQ deep research (SearchHub) from the page; this answers from the file itself.
/// Returns an HTML fragment the editor can paste (headings, paragraphs, lists, tables).
/// </summary>
public sealed class WorkIqAssistant
{
    private const int MaxDocChars = 40_000;
    private readonly OpenAIService _ai;
    public WorkIqAssistant(OpenAIService ai) { _ai = ai; }

    public async Task<string> AskAsync(long companyId, string kind, string fileName, string prompt, string? document, string? selection, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(prompt)) throw new WorkIqException(400, "Ask something.");
        var doc = document ?? "";
        if (doc.Length > MaxDocChars) doc = doc[..MaxDocChars] + "\n[…truncated]";
        var sb = new StringBuilder();
        sb.AppendLine($"You are PulseIQ, the assistant inside ValuePulse WorkIQ. The person is working on the {kind} \"{fileName}\".");
        sb.AppendLine("Do what they ask using the file's content below when it is relevant. Do not invent figures, names or facts that");
        sb.AppendLine("are not in the file or the request; when something is needed that you don't have, say so in one short line.");
        sb.AppendLine();
        sb.AppendLine("Reply ONLY with an HTML fragment ready to insert into the file: <h2>, <h3>, <p>, <ul>/<ol>/<li>, <table> with");
        sb.AppendLine("<thead>/<tbody>/<tr>/<th>/<td>, <strong>, <em>. No <html>, <body>, <style>, scripts, images, markdown or code fences.");
        sb.AppendLine("Keep it concise and well structured.");
        if (!string.IsNullOrWhiteSpace(selection))
        {
            sb.AppendLine();
            sb.AppendLine("Selected text (the request is about this):");
            sb.AppendLine(selection.Length > 8000 ? selection[..8000] : selection);
        }
        sb.AppendLine();
        sb.AppendLine("File content:");
        sb.AppendLine(string.IsNullOrWhiteSpace(doc) ? "(empty)" : doc);
        sb.AppendLine();
        sb.AppendLine("Request: " + prompt.Trim());
        var raw = await _ai.GetChatCompletionAsync(sb.ToString(), new AiModelRequestContext
        {
            CompanyId = companyId > 0 ? companyId : null, ComponentId = "workiq-assistant", ComponentName = "WorkIQ Assistant", TierKey = "tier2",
        }, ct);
        var html = (raw ?? "").Trim();
        if (html.StartsWith("```")) html = html.Trim('`').Replace("html\n", "", StringComparison.OrdinalIgnoreCase).Trim();
        return html;
    }
}
